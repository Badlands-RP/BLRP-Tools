using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BLRP.AudioOcclusion;

enum MixLoad { Missing, Current, Recovered, Incompatible }

sealed record MapResource(string Root)
{
    public string Manifest => Path.Combine(Root, "fxmanifest.lua");
    string StreamPath => Path.Combine(Root, "stream");
    string AudioRoot => Path.Combine(Root, "source", "audio");

    public static string FriendlyName(Interior scene)
    {
        string room = scene.Rooms[1].RoomName ?? "";
        string name = Regex.Replace(room.Trim(), @"[^\p{L}\p{Nd}_-]+", "_").Trim('_', '-');
        if (name.Length > 64) name = name[..64];
        if (name.Length == 0) return "interior";
        // Reserve old eight-digit directory names and Windows device names.
        return Regex.IsMatch(name, @"^(?:[0-9a-f]{8}|con|prn|aux|nul|com\d|lpt\d)$", RegexOptions.IgnoreCase)
            ? "room_" + name : name;
    }

    static bool OwnedBy(string directory, uint hash)
    {
        string path = Path.Combine(directory, "mix.json");
        if (!File.Exists(path)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.GetProperty("Hash").GetUInt32() == hash;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return false;
        }
    }

    string NamedSource(Interior scene)
    {
        var primary = Path.Combine(AudioRoot, FriendlyName(scene));
        var distinct = $"{primary}_{scene.Hash:x8}";
        if (OwnedBy(primary, scene.Hash)) return primary;
        if (OwnedBy(distinct, scene.Hash)) return distinct;
        if (!Directory.Exists(primary) && !File.Exists(primary)) return primary;
        if (Directory.Exists(distinct) || File.Exists(distinct))
            throw new IOException($"Cannot safely identify the audio mix in {distinct}.");
        return distinct;
    }

    public string Source(Interior scene)
    {
        string named = NamedSource(scene);
        var legacy = Path.Combine(AudioRoot, $"{scene.Hash:x8}");
        return !Directory.Exists(named) && OwnedBy(legacy, scene.Hash) ? legacy : named;
    }

    public bool HasMix(Interior scene) => File.Exists(Path.Combine(Source(scene), "mix.json"));

    static bool DifferentRevision(string json, Interior scene)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("Fingerprint").GetString() != scene.Mix.Fingerprint;
    }

    public MixLoad RestoreMix(Interior scene)
    {
        var path = Path.Combine(Source(scene), "mix.json");
        if (!File.Exists(path)) return MixLoad.Missing;
        var mix = JsonSerializer.Deserialize<Mix>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty mix.");
        bool changed = mix.Fingerprint != scene.Mix.Fingerprint;
        if (scene.TryRestore(mix)) return changed ? MixLoad.Recovered : MixLoad.Current;
        if (!changed) throw new InvalidDataException($"Invalid mix for this interior in {path}.");
        return MixLoad.Incompatible;
    }

    // Only insert ASCII. A one-byte view keeps indices aligned with the original
    // file even when comments contain non-ASCII characters or a BOM is present.
    internal static byte[] Register(byte[] original, uint hash)
    {
        string name = Export.GameName(hash);
        string text = Encoding.Latin1.GetString(original);
        if (string.IsNullOrWhiteSpace(text) || text.Contains('\0'))
            throw new InvalidDataException("Expected a non-empty text fxmanifest.lua.");
        string lua = Regex.Replace(text, """'[^'\r\n]*'|"[^"\r\n]*"|--\[(=*)\[[\s\S]*?\]\1\]|--[^\r\n]*""",
            m => m.Value.StartsWith("--") ? new string(' ', m.Length) : m.Value);
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var additions = new List<string>();
        const string quoted = """['"](?<path>[^'"]+)['"]""";
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        bool listed = Regex.Matches(lua, """\bfiles?\s*\(?\s*(?:\{[^}]*\}|['"][^'"]+['"])""", options)
            .SelectMany(m => Regex.Matches(m.Value, quoted))
            .Any(m => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(
                m.Groups["path"].Value.Replace("./", ""), name + ".dat151.rel", true));
        if (!listed)
        {
            string entry = $"'{name}.dat151.rel'";
            // Extend a literal files table without rewriting comments or Lua expressions.
            var table = Regex.Match(lua, """\bfiles\s*\(?\s*\{(?<body>(?:\s|[,;]|'[^']*'|"[^"]*")*)\}""", options);
            if (!table.Success) additions.Add($"files {{ {entry} }}");
            else
            {
                var body = table.Groups["body"];
                var values = Regex.Matches(body.Value, quoted);
                if (values.Count == 0)
                    text = text.Insert(body.Index, $" {entry} ");
                else
                {
                    int first = body.Index + values[0].Index;
                    int line = text.LastIndexOf('\n', first) + 1;
                    string indent = text[line..first];
                    if (line > body.Index && string.IsNullOrWhiteSpace(indent))
                        text = text.Insert(first, entry + "," + nl + indent);
                    else
                        text = text.Insert(body.Index + values[^1].Index + values[^1].Length, ", " + entry);
                }
            }
        }
        bool registered = Regex.Matches(lua, """\bdata_file\s*\(?\s*['"]AUDIO_GAMEDATA['"]\s*,?\s*""" + quoted, options)
            .Any(m => m.Groups["path"].Value.Replace("./", "").Equals(name + ".dat", StringComparison.OrdinalIgnoreCase));
        if (!registered) additions.Add($"data_file 'AUDIO_GAMEDATA' '{name}.dat'");
        if (additions.Count > 0)
            text += (text.EndsWith('\n') ? "" : nl) + nl + string.Join(nl, additions) + nl;
        return Encoding.Latin1.GetBytes(text);
    }

    public void Install(Interior scene, Placement placement)
    {
        if (!Directory.Exists(StreamPath) || !File.Exists(Manifest))
            throw new IOException("The map folder changed. Reopen the resource.");
        if (!scene.Placements(placement.Map).Contains(placement))
            throw new IOException("The YMAP placement changed. Reopen the resource.");
        string editable = Source(scene);
        string destination = NamedSource(scene);
        foreach (var dir in new[] { StreamPath, Path.Combine(Root, "source"), Path.Combine(Root, "source", "audio"), editable })
            if (Directory.Exists(dir) && File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Cannot install through linked folder {dir}.");

        string ymt = $"{placement.Proxy}.ymt";
        var streamFiles = Directory.EnumerateFiles(StreamPath, ymt, new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        });
        if (streamFiles.Any(p => !string.Equals(Path.GetDirectoryName(p), StreamPath, StringComparison.OrdinalIgnoreCase)))
            throw new IOException($"A nested stream folder already contains {ymt}. Resolve the duplicate before exporting.");

        bool managed = HasMix(scene);
        var files = Export.Files(scene, placement, Root, editable);
        string notePath = Path.Combine(editable, "audio-notes.txt");
        if (!files.ContainsKey(notePath) && managed && File.Exists(notePath))
            files[notePath] = Encoding.UTF8.GetBytes("No audio export warnings." + Environment.NewLine);
        var manifest = File.ReadAllBytes(Manifest);
        files[Manifest] = Register(manifest, scene.Hash);
        var changes = new List<(string Path, byte[]? Before, byte[] After)>();
        foreach (var (path, bytes) in files)
        {
            if (Directory.Exists(path)) throw new IOException($"A directory occupies {path}.");
            var before = File.Exists(path) ? File.ReadAllBytes(path) : null;
            if (before != null)
            {
                if (before.AsSpan().SequenceEqual(bytes)) continue;
                if (path == Manifest && !before.AsSpan().SequenceEqual(manifest))
                    throw new IOException("The manifest changed during export. Retry the export.");
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
                    throw new IOException($"Cannot replace read-only or linked file {path}.");
                if (path != Manifest && (!managed ||
                    (path.EndsWith(".ymt") && !File.Exists(Path.Combine(editable, ymt + ".pso.xml"))) ||
                    (path.EndsWith(".rel") && !File.Exists(Path.Combine(editable, Path.GetFileName(path) + ".xml")))))
                    throw new IOException($"Another export owns {path}. Resolve that conflict before writing to this map.");
            }
            changes.Add((path, before, bytes));
        }

        Directory.CreateDirectory(editable);
        // Keep the previous revision recoverable even after an intentional export.
        string mixPath = Path.Combine(editable, "mix.json");
        if (managed && DifferentRevision(File.ReadAllText(mixPath), scene))
            File.Copy(mixPath, Path.Combine(editable, $"mix.previous-{Guid.NewGuid():N}.json"));
        int applied = 0;
        try
        {
            foreach (var change in changes)
            {
                Replace(change.Path, change.After, change.Before != null);
                applied++;
            }
            foreach (var (path, bytes) in files)
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                    throw new IOException($"Failed to verify {path}.");
            // Old projects remain read-only on open. Migrate the entire folder
            // only once every output of a successful export has been verified.
            if (editable != destination) Directory.Move(editable, destination);
        }
        catch
        {
            foreach (var change in changes.Take(applied).Reverse())
            {
                if (change.Before == null) File.Delete(change.Path);
                else Replace(change.Path, change.Before, true);
            }
            throw;
        }
    }

    static void Replace(string path, byte[] bytes, bool overwrite)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite);
        }
        finally { File.Delete(temp); }
    }
}
