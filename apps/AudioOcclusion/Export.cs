using CodeWalker.GameFiles;
using System.Xml;
using System.Xml.Linq;
using System.Text;

namespace BLRP.AudioOcclusion;

static class Export
{
    static XElement Value(string name, object value) => new(name, new XAttribute("value", value));
    static XElement ListOf(string name, params object[] items) =>
        new(name + "List", new XAttribute("itemType", $"naOcclusion{name}Metadata"), items);

    // Path keys and room-relative portal indices follow pedr0fontoura/gtav-audio-occlusion.
    public static XElement Metadata(Interior scene, uint proxy)
    {
        var info = ListOf("PortalInfo");
        var paths = ListOf("PathNode");
        var keys = scene.Rooms.Select((r, i) => i == 0 ? JenkHash.GenHash("outside") :
            proxy ^ JenkHash.GenHash(r.RoomName.ToLowerInvariant())).ToArray();
        var active = scene.Edges.Where(scene.Allows).ToArray();
        foreach (var edge in active)
        {
            XElement objects = ListOf("PortalEntity");
            foreach (var o in scene.Mix.Links[edge.Id].Objects)
                objects.Add(new XElement("Item", Value("LinkType", 1), Value("MaxOcclusion", o.Loss / 100f),
                    Value("EntityModelHashkey", (int)o.Model), Value("IsDoor", o.Door), Value("IsGlass", o.Glass)));
            info.Add(new XElement("Item", Value("InteriorProxyHash", (int)proxy), Value("PortalIdx", edge.Local),
                Value("RoomIdx", edge.From), Value("DestInteriorHash", (int)proxy), Value("DestRoomIdx", edge.To), objects));
        }

        var previous = new Dictionary<(int, int), int>();
        var shortPaths = new HashSet<(int, int)>();
        var used = new HashSet<int>();
        for (int depth = 1; depth <= 5; depth++)
        {
            var next = new Dictionary<(int, int), int>();
            foreach (var group in active.Select((edge, index) => (edge, index)).GroupBy(x => x.edge.From))
                for (int target = 0; target < keys.Length; target++)
                {
                    int from = group.Key;
                    var pair = (from, target);
                    if (from == target || (depth > 3 && shortPaths.Contains(pair))) continue;
                    XElement children = ListOf("PathNodeChild");
                    bool direct = group.Any(x => x.edge.To == target);
                    foreach (var (edge, index) in group)
                    {
                        int child = 0;
                        if (direct && edge.To != target) continue;
                        if (!direct && ((edge.To == 0 && target != 0) || !previous.TryGetValue((edge.To, target), out child))) continue;
                        children.Add(new XElement("Item", Value("PathNodeKey", child), Value("PortalInfoIdx", index)));
                    }
                    if (!children.HasElements) continue;
                    int key = unchecked((int)(keys[from] - keys[target]) + depth);
                    if (key == 0 || !used.Add(key)) throw new InvalidDataException("Duplicate audio path key. Check room names and placement.");
                    paths.Add(new XElement("Item", Value("Key", key), children));
                    next.Add(pair, key);
                    if (depth == 3) shortPaths.Add(pair);
                }
            previous = next;
        }
        return new XElement("naOcclusionInteriorMetadata", info, paths);
    }

    static RelFile GameData(Interior scene)
    {
        var rel = new RelFile { RelType = RelDatFileType.Dat151, DataUnkVal = 35636732 };
        var rooms = scene.Rooms.Select(r => (MetaHash)JenkHash.GenHash($"blrp_{scene.Hash:x8}_{r.RoomName}".ToLowerInvariant())).ToArray();
        if (rooms.Distinct().Count() != rooms.Length) throw new InvalidDataException("Room names must be unique.");
        rel.AddRelData(new Dat151InteriorSettings(rel)
        {
            NameHash = scene.Hash,
            Flags = 0xaaaaa044,
            InteriorWallaSoundSet = 0xd4855127,
            Rooms = rooms,
            RoomsCount = (uint)rooms.Length
        });
        for (int i = 0; i < rooms.Length; i++)
        {
            var mix = scene.Mix.Rooms[i];
            rel.AddRelData(new Dat151InteriorRoom(rel)
            {
                NameHash = rooms[i],
                RoomName = JenkHash.GenHash(scene.Rooms[i].RoomName.ToLowerInvariant()),
                Flags = 0xaaaaaaaa,
                ReverbSmall = .35f,
                RoomToneSound = JenkHash.GenHash("null_sound"),
                RoomOcclusionDamping = mix.Damping / 100f,
                NonMarkedPortalOcclusion = (scene.SharedLoss(i) ?? mix.Unmarked) / 100f,
                DistanceFromPortalForOcclusion = mix.Distance,
                DistanceFromPortalFadeDistance = mix.Fade,
                InteriorWallaSoundSet = 0xd4855127
            });
        }
        return rel;
    }

    public static void Write(Interior scene, Placement placement, string folder)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new IOException("Choose an empty output folder to keep earlier exports intact.");
        foreach (var (path, bytes) in Files(scene, placement, folder, Path.Combine(folder, "source")))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        var name = GameName(scene.Hash);
        File.WriteAllText(Path.Combine(folder, "fxmanifest.lua"),
            $"fx_version 'cerulean'\ngame 'gta5'\nfiles {{ '{name}.dat151.rel' }}\ndata_file 'AUDIO_GAMEDATA' '{name}.dat'\n");
    }

    public static string GameName(uint hash) => $"blrp_{hash:x8}_game";

    public static Dictionary<string, byte[]> Files(Interior scene, Placement placement, string folder, string editable)
    {
        var (source, pso, reload, data) = Compile(scene, placement);
        string rel = GameName(scene.Hash) + ".dat151.rel";
        string ymt = $"{placement.Proxy}.ymt";
        using var xml = new MemoryStream();
        source.Save(xml);
        var files = new Dictionary<string, byte[]>
        {
            [Path.Combine(folder, "stream", ymt)] = pso,
            [Path.Combine(folder, rel)] = data,
            [Path.Combine(editable, "mix.json")] = Encoding.UTF8.GetBytes(scene.Mix.Json()),
            [Path.Combine(editable, ymt + ".pso.xml")] = xml.ToArray(),
            [Path.Combine(editable, rel + ".xml")] = Encoding.UTF8.GetBytes(RelXml.GetXml(reload))
        };
        var notes = scene.ExportNotes();
        if (notes.Length > 0) files[Path.Combine(editable, "audio-notes.txt")] = Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, notes));
        return files;
    }

    public static (XElement, byte[], RelFile, byte[]) Compile(Interior scene, Placement placement)
    {
        var source = Metadata(scene, placement.Proxy);
        var doc = new XmlDocument();
        doc.LoadXml(source.ToString());
        var pso = XmlPso.GetPso(doc).Save();
        var rel = GameData(scene);
        var data = rel.Save();

        var check = new PsoFile();
        check.Load(pso);
        var result = XElement.Parse(PsoXml.GetXml(check));
        // CodeWalker can omit itemType on empty lists. Compare every field and nesting level.
        static IEnumerable<string> Fields(XElement root) => root.DescendantsAndSelf()
            .Select(e => $"{e.Name}/{e.Elements().Count()}/{e.Attribute("value")?.Value}");
        if (!Fields(source).SequenceEqual(Fields(result)))
            throw new InvalidDataException("Audio path verification failed after native YMT reload.");
        var reload = new RelFile();
        reload.Load(data, null);
        var settings = reload.RelDatas.OfType<Dat151InteriorSettings>().Single();
        var original = rel.RelDatas.OfType<Dat151InteriorSettings>().Single();
        if (settings.NameHash != scene.Hash || !settings.Rooms.SequenceEqual(original.Rooms))
            throw new InvalidDataException("Interior settings failed verification.");
        foreach (var expected in rel.RelDatas.OfType<Dat151InteriorRoom>())
        {
            var room = reload.RelDatas.OfType<Dat151InteriorRoom>().Single(x => x.NameHash == expected.NameHash);
            if (room.RoomName != expected.RoomName || room.RoomOcclusionDamping != expected.RoomOcclusionDamping ||
                room.NonMarkedPortalOcclusion != expected.NonMarkedPortalOcclusion ||
                room.DistanceFromPortalForOcclusion != expected.DistanceFromPortalForOcclusion ||
                room.DistanceFromPortalFadeDistance != expected.DistanceFromPortalFadeDistance)
                throw new InvalidDataException("Room audio failed verification.");
        }

        return (source, pso, reload, data);
    }
}
