using CodeWalker.GameFiles;

namespace BLRP.AudioOcclusion;

sealed record InteriorFiles(string Name, string Fingerprint, MloArchetype Mlo, Placement[] Placements,
    string[] Bounds, string[] Warnings, string? Definition = null)
{
    public override string ToString() => $"{Name}  ·  {Mlo.rooms.Length - 1} rooms";

    // Only load triangles for the chosen interior. Large stream folders can contain
    // hundreds of exterior bounds and unrelated interiors.
    public LoadedInterior Load()
    {
        var warnings = Warnings.ToList();
        var meshes = new List<Collision>();
        foreach (var path in Bounds)
        {
            try { meshes.Add(Collision.Read(path)); }
            catch (Exception ex) { warnings.Add($"{Path.GetFileName(path)} — {ex.Message}"); }
        }
        var mesh = Collision.Combine(meshes);
        var scene = new Interior(Fingerprint, Mlo, mesh);
        if (Interior.NeedsSingleRoomBounds(Mlo)) warnings.Add("Empty room bounds. Using the local YBN for display.");
        if (mesh != null) warnings.AddRange(mesh.Issues);
        return new(scene, mesh, warnings.ToArray());
    }
}

sealed record LoadedInterior(Interior Scene, Collision? Mesh, string[] Warnings, MixLoad MixStatus = MixLoad.Missing);

sealed record StreamFolder(string Root, InteriorFiles[] Items, string[] Warnings, MapResource? Map = null)
{
    public IReadOnlyDictionary<uint, string> ModelNames { get; init; } = new Dictionary<uint, string>();
    public HashSet<uint> DoorModels { get; init; } = [];
    public HashSet<uint> GlassModels { get; init; } = [];

    public static StreamFolder Open(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var stream = Path.Combine(root, "stream");
        var resource = new MapResource(root);
        if (!Directory.Exists(stream))
        {
            if (File.Exists(resource.Manifest)) throw new InvalidDataException("This map has no stream folder.");
            return Scan(root);
        }
        if (!File.Exists(resource.Manifest))
            throw new InvalidDataException("Choose a map with fxmanifest.lua and stream, or open stream directly for standalone export.");
        return Scan(stream) with { Root = root, Map = resource };
    }

    public LoadedInterior Load(int index)
    {
        var loaded = Items[index].Load();
        var source = Map;
        if (source == null && Path.GetFileName(Root).Equals("stream", StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(Root) is string parent && File.Exists(Path.Combine(parent, "fxmanifest.lua")))
            source = new MapResource(parent);
        var status = source?.RestoreMix(loaded.Scene) ?? MixLoad.Missing;
        string? note = status switch
        {
            MixLoad.Recovered => "YTYP changed. Saved mix restored. Review portal assignments before export.",
            MixLoad.Incompatible => "YTYP layout or mix incompatible. Opened with defaults. Export will back up the previous mix.",
            _ => null
        };
        return loaded with { MixStatus = status, Warnings = note == null ? loaded.Warnings : [note, .. loaded.Warnings] };
    }

    public static StreamFolder Single(string path)
    {
        var doors = new HashSet<uint>();
        var file = Interior.Read(path, doors: doors);
        return new(path, file.Items.Select(m => new InteriorFiles(m.Name, file.Fingerprint, m, [], [], [])).ToArray(), []) { DoorModels = doors };
    }

    static uint AssetHash(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return name.StartsWith("hash_") && uint.TryParse(name.AsSpan(5), System.Globalization.NumberStyles.HexNumber,
            null, out var hash) ? hash : JenkHash.GenHash(name);
    }

    public static StreamFolder Scan(string root)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var paths = Directory.EnumerateFiles(root, "*", options)
            .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".ymap" or ".ytyp" or ".ymf" or ".ybn" or ".ydr" or ".yft")
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        IEnumerable<string> Files(string ext) => paths.Where(p => p.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
        var errors = new List<string>();
        void ScanFiles(string extension, Action<string> read)
        {
            foreach (var path in Files(extension))
            {
                try { read(path); }
                catch (Exception ex) { errors.Add($"{Path.GetRelativePath(root, path)} — {ex.Message}"); }
            }
        }

        var types = new List<(string Path, string Fingerprint, MloArchetype Mlo)>();
        var doors = new HashSet<uint>();
        ScanFiles(".ytyp", path =>
        {
            var file = Interior.Read(path, allowEmpty: true, doors: doors);
            foreach (var mlo in file.Items)
            {
                try
                {
                    // A malformed MLO should not prevent opening its neighbours.
                    if (!Interior.NeedsSingleRoomBounds(mlo)) _ = new Interior(file.Fingerprint, mlo);
                    types.Add((path, file.Fingerprint, mlo));
                }
                catch (Exception ex) { errors.Add($"{Path.GetFileName(path)} / {mlo.Name} — {ex.Message}"); }
            }
        });
        if (types.Count == 0) throw new InvalidDataException("No readable MLO with playable rooms in this folder.\n" + string.Join("\n", errors.Take(3)));

        var placements = new List<(uint Hash, Placement Placement)>();
        ScanFiles(".ymap", path => placements.AddRange(Interior.MapInstances(path)));
        var byHash = placements.ToLookup(p => p.Hash, p => p.Placement);
        var manifest = new List<(uint Name, uint Bound)>();
        ScanFiles(".ymf", path =>
        {
            var file = new YmfFile();
            file.Load(File.ReadAllBytes(path), null);
            foreach (var item in file.Interiors ?? [])
                foreach (var bound in item.Bounds ?? []) manifest.Add((item.Interior.Name, bound));
        });
        var bounds = Files(".ybn").ToLookup(AssetHash);
        var items = new List<InteriorFiles>();
        foreach (var (path, fingerprint, mlo) in types)
        {
            uint hash = mlo.Hash, physics = mlo.BaseArchetypeDef.physicsDictionary;
            var warnings = new List<string>();
            var registered = manifest.Where(x => x.Name == hash).Select(x => x.Bound).Distinct().ToArray();
            // An explicit manifest can reference several local collision files.
            // Some dictionaries are shared (e.g. "models") and have no local
            // YBN. In that case the exact MLO hash still identifies its bounds.
            uint[] expected = registered.Length > 0 ? registered :
                [physics != 0 && bounds.Contains(physics) ? physics : hash];
            var matches = new List<string>();
            foreach (uint key in expected)
            {
                var candidates = bounds[key].ToArray();
                if (candidates.Length == 1) matches.Add(candidates[0]);
                else if (candidates.Length > 1) warnings.Add($"Duplicate YBN 0x{key:X8}. Use Add YBN to choose one.");
                else warnings.Add($"Missing YBN 0x{key:X8}.");
            }
            var maps = byHash[hash].ToArray();
            if (maps.Length == 0) warnings.Add("No matching placement. Add its YMAP to export.");
            if (maps.GroupBy(m => m.Proxy).Any(g => g.Count() > 1)) warnings.Add("Multiple placements have the same audio filename. Check for duplicate maps.");
            if (types.Count(t => (uint)t.Mlo.Hash == hash) > 1) warnings.Add("Duplicate MLO archetype. Check which YTYP is streamed.");
            string name = Path.GetRelativePath(root, path);
            if (types.Count(t => t.Path == path) > 1) name = $"{mlo.rooms[1].RoomName}  /  {name}  /  {mlo.Name}";
            items.Add(new(name, fingerprint, mlo, maps, matches.ToArray(), warnings.ToArray(), path));
        }
        // Only label an attachment if its hash matches one local model filename.
        var names = Files(".ydr").Concat(Files(".yft")).GroupBy(AssetHash)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => Path.GetFileName(g.Single()));
        var glass = new HashSet<uint>();
        var attached = items.SelectMany(i => i.Mlo.portals ?? [], (i, p) =>
            (p.AttachedObjects ?? []).Select(index => (uint)i.Mlo.entities[index].Data.archetypeName))
            .SelectMany(models => models).ToHashSet();
        ScanFiles(".yft", path =>
        {
            var hash = AssetHash(path);
            if (!attached.Contains(hash) || !names.ContainsKey(hash)) return;
            var file = new YftFile();
            file.Load(File.ReadAllBytes(path));
            if (file.Fragment?.GlassWindowsCount > 0) glass.Add(hash);
        });
        return new(root, items.OrderByDescending(i => !Interior.NeedsSingleRoomBounds(i.Mlo) || i.Bounds.Length > 0)
            .ThenByDescending(i => i.Placements.Length > 0).ThenByDescending(i => i.Bounds.Length > 0)
            .ThenByDescending(i => i.Mlo.portals?.Length > 0).ToArray(), errors.ToArray())
            { ModelNames = names, DoorModels = doors, GlassModels = glass };
    }
}
