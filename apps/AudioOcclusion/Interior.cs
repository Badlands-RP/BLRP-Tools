using CodeWalker.GameFiles;
using SharpDX;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BLRP.AudioOcclusion;

sealed class RoomMix
{
    public int Damping { get; set; }
    public int Unmarked { get; set; } = 70;
    public int Distance { get; set; }
    public int Fade { get; set; } = 50;
}

sealed class Attachment
{
    public uint Model { get; set; }
    public bool Door { get; set; }
    public bool Glass { get; set; }
    public int Loss { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<SoundDirection>))]
enum SoundDirection { Both, FromTo, ToFrom }

sealed class Link
{
    public const int MaxRange = 50;
    public bool Enabled { get; set; } = true;
    public SoundDirection Direction { get; set; }
    public float? RangeMetres { get; set; }
    public bool Glass { get; set; }
    public Attachment[] Objects { get; set; } = [];

    // Native portal entities have MaxOcclusion, not a distance field. Keep
    // the distance in the mix, and map half-metre steps onto 0..100% loss.
    public void SetRange(int halfMetres)
    {
        RangeMetres = Math.Clamp(halfMetres, 0, 2 * MaxRange) / 2f;
        Enabled = RangeMetres > 0;
        foreach (var item in Objects) item.Loss = RangeLoss;
    }

    [JsonIgnore] public int RangeLoss => 100 - (int)MathF.Round((RangeMetres ?? MaxRange) * 100 / MaxRange);

    public void SetGlass(bool value)
    {
        Glass = value;
        foreach (var item in Objects) item.Glass = value;
    }
}

record Mix(string Fingerprint, uint Hash, RoomMix[] Rooms, Link[] Links, string? Layout = null)
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public string Json() => JsonSerializer.Serialize(this, Options);
}

record Edge(int Id, int From, int To, int Local, Vector3 Center);
record Arrival(Vector3 Origin, float Distance, float Gain, int Steps);
record Placement(Vector3 Position, uint Proxy, string Map)
{
    public override string ToString() => $"{Position.X:F2}, {Position.Y:F2}, {Position.Z:F2}  •  {Path.GetFileName(Map)}";
}

sealed class Interior
{
    public readonly MloArchetype Mlo;
    public readonly Edge[] Edges;
    public float[] Levels { get; private set; } = [];
    public record Footprint(float Z, Vector3[][] Faces, Vector3 Center);
    public Dictionary<int, Footprint> Shapes { get; } = [];
    readonly Dictionary<int, List<Footprint>> planes = [];
    public Footprint? ShapeAt(int room, int floor) =>
        planes.TryGetValue(room, out var all) ? all.FirstOrDefault(p => p.Z >= Levels[floor] && p.Z - Levels[floor] < .65f) : null;
    public float Base(int room) => Shapes.TryGetValue(room, out var shape) ? shape.Z : Rooms[room].BBMin.Z;
    public Vector3 Anchor(int room) => Shapes.TryGetValue(room, out var shape) ? shape.Center : Rooms[room].BBCenter;
    public int FloorOf(int room) => Math.Max(0, Array.FindLastIndex(Levels, z => z <= Base(room)));

    public void SetFloors(Collision? mesh)
    {
        Shapes.Clear();
        planes.Clear();
        // Some MLOs store room bounds relative to a shell. Use material IDs and local
        // portals to identify distinct walkable planes even outside those bounds.
        foreach (var group in (mesh?.Floors ?? []).Where(f => f.Room < Rooms.Length).GroupBy(f => f.Room))
        {
            var room = Rooms[group.Key];
            var openings = Edges.Where(e => e.From == group.Key).Select(e => e.Center.Z).ToArray();
            var candidates = group.GroupBy(f => MathF.Round(f.Face[0].Z * 4) / 4)
                .Where(g => g.Sum(f => f.Area) >= .6f)
                .Where(g => openings.Any(z => z - g.Key is > .3f and < 3.5f) ||
                    Math.Abs(g.Key - room.BBMin.Z) < .65f)
                .OrderByDescending(g => g.Sum(f => f.Area));
            var list = new List<Footprint>();
            foreach (var plane in candidates)
            {
                if (list.Any(f => Math.Abs(f.Z - plane.Key) < 2.1f)) continue;
                var faces = plane.Select(f => f.Face).ToArray();
                var centroid = plane.Aggregate(Vector3.Zero, (sum, f) => sum + (f.Face[0] + f.Face[1] + f.Face[2]) * f.Area)
                    / (3 * plane.Sum(f => f.Area));
                var near = faces.Select(f => (f[0] + f[1] + f[2]) / 3).MinBy(v => Vector3.DistanceSquared(v, centroid));
                list.Add(new(plane.Key, faces, near + Vector3.UnitZ * 1.35f));
            }
            if (list.Count == 0) continue;
            planes[group.Key] = list;
            Shapes[group.Key] = list[0];
        }
        var levels = new List<float>();
        foreach (float z in Enumerable.Range(1, Rooms.Length - 1).Select(Base)
                     .Concat(planes.Values.SelectMany(list => list).Select(p => p.Z)).Order())
            if (levels.Count == 0 || z - levels[^1] >= .65f) levels.Add(z);
        Levels = levels.ToArray();
    }
    public Mix Mix { get; private set; }
    public MCMloRoomDef[] Rooms { get; }
    public MCMloPortalDef[] Portals => Mlo.portals ?? [];
    public uint Hash => Mlo.Hash;

    public static (string Fingerprint, MloArchetype[] Items) Read(string path, bool allowEmpty = false, HashSet<uint>? doors = null)
    {
        var bytes = File.ReadAllBytes(path);
        var file = new YtypFile();
        file.Load(bytes);
        if (doors != null)
            foreach (var archetype in file.AllArchetypes ?? [])
                if (archetype.Extensions?.OfType<MCExtensionDefDoor>().Any() == true)
                    doors.Add(archetype.Hash);
        var items = (file.AllArchetypes ?? []).OfType<MloArchetype>().Where(m => m.rooms?.Length > 1).ToArray();
        if (items.Length == 0 && !allowEmpty) throw new InvalidDataException("No MLO with playable rooms in this YTYP.");
        return (Convert.ToHexString(SHA256.HashData(bytes)), items);
    }

    public static bool NeedsSingleRoomBounds(MloArchetype mlo) =>
        mlo.rooms.Length == 2 && mlo.rooms[1].BBSize.IsZero;

    public Interior(string fingerprint, MloArchetype mlo, Collision? mesh = null)
    {
        Mlo = mlo;
        Rooms = mlo.rooms;
        if (NeedsSingleRoomBounds(mlo) && mesh != null && mesh.Floors.Any(f => f.Room == 1))
        {
            // A few single-room shells have an empty room box. Recover a
            // display-only extent from the matched local YBN, leaving YTYP intact.
            var room = Rooms[1].Data;
            room.bbMin = mesh.Min;
            room.bbMax = mesh.Max;
            Rooms = [Rooms[0], new MCMloRoomDef { _Data = room, RoomName = Rooms[1].RoomName, Index = 1 }];
        }
        foreach (var r in Rooms.Skip(1))
        {
            if (!float.IsFinite(r.BBSize.Length()) || r.BBSize.X <= 0 || r.BBSize.Y <= 0 || r.BBSize.Z <= 0)
                throw new InvalidDataException($"Invalid bounds for {r.RoomName}");
        }
        List<Edge> edges = [];
        var counts = new int[Rooms.Length];
        var links = new List<Link>();
        foreach (var p in Portals)
        {
            int a = (int)p.Data.roomFrom, b = (int)p.Data.roomTo;
            if ((uint)a >= Rooms.Length || (uint)b >= Rooms.Length || p.Corners?.Length is not >= 3 ||
                !float.IsFinite(p.Center.Length())) throw new InvalidDataException($"Invalid portal {links.Count}");
            if ((p.Data.flags & 4) == 0 && a != b)
            {
                edges.Add(new(links.Count, a, b, counts[a]++, p.Center));
                edges.Add(new(links.Count, b, a, counts[b]++, p.Center));
            }
            links.Add(new()
            {
                Objects = (p.AttachedObjects ?? []).Select(i =>
                new Attachment { Model = mlo.entities[i].Data.archetypeName }).ToArray()
            });
        }
        Edges = edges.OrderBy(e => e.From).ToArray();
        SetFloors(mesh);
        // A YTYP can contain multiple interiors. Identify the ordered audio
        // layout independently of changes to other archetypes in that file.
        var layout = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Rooms = Rooms.Select(r => r.RoomName),
            Portals = Portals.Select(p => new
            {
                p.Data.roomFrom, p.Data.roomTo, Mirror = p.Data.flags & 4,
                Corners = p.Corners.Select(c => new { c.X, c.Y, c.Z })
            })
        });
        Mix = new(fingerprint, Hash, Rooms.Select(_ => new RoomMix()).ToArray(), links.ToArray(),
            Convert.ToHexString(SHA256.HashData(layout)));
    }

    public void Restore(string json)
    {
        var x = JsonSerializer.Deserialize<Mix>(json) ?? throw new InvalidDataException("Empty mix.");
        if (x.Fingerprint != Mix.Fingerprint || !TryRestore(x))
            throw new InvalidDataException("Invalid mix or different YTYP / MLO.");
    }

    public bool TryRestore(Mix x)
    {
        if ((x.Layout != null && x.Layout != Mix.Layout) || x.Hash != Hash || x.Rooms.Length != Rooms.Length ||
            x.Links.Length != Portals.Length || x.Rooms.Any(r => r.Damping is < 0 or > 100 ||
                r.Unmarked is < 0 or > 100 || r.Distance is < 0 or > 500 || r.Fade is < 0 or > 500) ||
            x.Links.Where((l, i) => !Enum.IsDefined(l.Direction) || l.RangeMetres is < 0 or > Link.MaxRange
                || !l.Objects.Select(o => o.Model).SequenceEqual(Mix.Links[i].Objects.Select(o => o.Model))
                || l.Objects.Any(o => o.Loss is < 0 or > 100)).Any())
            return false;
        foreach (var link in x.Links)
            if (link.RangeMetres is float metres) link.SetRange(link.Enabled ? (int)MathF.Round(metres * 2) : 0);
        Mix = x with { Fingerprint = Mix.Fingerprint, Layout = Mix.Layout };
        return true;
    }

    public SoundDirection Direction(Edge edge) => Portals[edge.Id].Data.roomFrom == edge.From ?
        SoundDirection.FromTo : SoundDirection.ToFrom;

    public bool Allows(Edge edge)
    {
        var link = Mix.Links[edge.Id];
        return link.Enabled && link.RangeMetres != 0 &&
            (link.Direction == SoundDirection.Both || link.Direction == Direction(edge));
    }

    public int Loss(Edge edge)
    {
        var link = Mix.Links[edge.Id];
        if (link.RangeMetres.HasValue) return link.RangeLoss;
        return link.Objects.Length == 0 ? Mix.Rooms[edge.From].Unmarked : link.Objects.Max(o => o.Loss);
    }

    public float Reach(Edge edge) => Allows(edge) ? Link.MaxRange * (100 - Loss(edge)) / 100f : 0;

    // GTA stores one unmarked loss for all outgoing empty openings of a room.
    // Never apply a single portal edit to an unrelated opening.
    public int? SharedLoss(int room)
    {
        var losses = Edges.Where(e => e.From == room && Allows(e) && Mix.Links[e.Id].Objects.Length == 0)
            .Select(Loss).Distinct().Take(2).ToArray();
        return losses.Length > 1 ? null : losses.FirstOrDefault(Mix.Rooms[room].Unmarked);
    }

    public string[] ExportNotes()
    {
        var notes = new List<string>();
        for (int i = 0; i < Rooms.Length; i++)
            if (SharedLoss(i) == null)
                notes.Add($"R{i} {Rooms[i].RoomName} has different empty opening ranges. FiveM shares the room loss of {Mix.Rooms[i].Unmarked}% across them.");
        for (int i = 0; i < Mix.Links.Length; i++)
            if (Mix.Links[i].Glass && Mix.Links[i].Objects.Length == 0)
                notes.Add($"P{i} has no attached model for a native glass flag. The glass label is saved in the mix.");
        return notes.ToArray();
    }

    public static (uint Hash, Placement Placement)[] MapInstances(string path)
    {
        var map = new YmapFile();
        map.Load(File.ReadAllBytes(path));
        return (map.MloEntities ?? []).Select(e =>
        {
            uint hash = e._CEntityDef.archetypeName;
            var p = e.Position;
            return (hash, new Placement(p, hash ^ (uint)(int)(p.X * 100) ^ (uint)(int)(p.Y * 100) ^ (uint)(int)(p.Z * 100), path));
        }).ToArray();
    }

    public Placement[] Placements(string path)
    {
        var result = MapInstances(path).Where(m => m.Hash == Hash).Select(m => m.Placement).ToArray();
        if (result.Length == 0) throw new InvalidDataException("No matching MLO placement in this YMAP.");
        return result;
    }

    public bool Visible(int room, int floor) => room > 0 && (Shapes.ContainsKey(room) ? ShapeAt(room, floor) != null :
        Rooms[room].BBMin.Z < Levels[floor] + .65f && Rooms[room].BBMax.Z > Levels[floor] + .01f);

    // A tall exterior opening can span several floors. Route speech through
    // the nearest point on its polygon so a listener can hear it at head height.
    Vector3 Crossing(Edge edge, Vector3 origin)
    {
        if (edge.From != 0 && edge.To != 0) return edge.Center;
        var corners = Portals[edge.Id].Corners;
        var a = (Vector3)corners[0];
        var best = edge.Center;
        float distance = float.PositiveInfinity;
        for (int i = 2; i < corners.Length; i++)
        {
            var b = (Vector3)corners[i - 1];
            var c = (Vector3)corners[i];
            if (Vector3.Cross(b - a, c - a).LengthSquared() < 1e-10f) continue;
            SharpDX.Collision.ClosestPointPointTriangle(ref origin, ref a, ref b, ref c, out var point);
            float d = Vector3.DistanceSquared(origin, point);
            if (d < distance) (distance, best) = (d, point);
        }
        return best;
    }

    // The slider's metre scale sizes the yellow guide only. MaxOcclusion changes
    // the gain estimate, while the preview source supplies the distance budget.
    public List<Arrival>[] Trace(int source, Vector3 point, float range)
    {
        var hits = Rooms.Select(_ => new List<Arrival>()).ToArray();
        var queue = new Queue<(int Room, Arrival Hit)>();
        void Add(int room, Arrival hit)
        {
            if (hits[room].Any(h => h.Origin == hit.Origin && h.Distance <= hit.Distance &&
                h.Gain >= hit.Gain && h.Steps <= hit.Steps)) return;
            hits[room].Add(hit);
            if ((room != 0 || hit.Steps == 0) && hit.Steps < 5) queue.Enqueue((room, hit));
        }
        Add(source, new(point, 0, 1 - Mix.Rooms[source].Damping / 100f, 0));
        while (queue.TryDequeue(out var state))
            foreach (var edge in Edges.Where(e => e.From == state.Room && Allows(e)))
            {
                var h = state.Hit;
                var crossing = Crossing(edge, h.Origin);
                float distance = h.Distance + Vector3.Distance(h.Origin, crossing);
                if (distance >= range) continue;
                float loss = Loss(edge);
                float gain = h.Gain * (1 - loss / 100) * (1 - Mix.Rooms[edge.To].Damping / 100f);
                if (gain > .001f) Add(edge.To, new(crossing, distance, gain, h.Steps + 1));
            }
        return hits;
    }
}
