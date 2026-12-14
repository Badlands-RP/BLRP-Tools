using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using CodeWalker.GameFiles;

namespace Badlands.LiveryTool;

internal sealed record WireframeSurface(string Name, bool Livery, int[] Channels, DrawableGeometry[] Geometry)
{
    public override string ToString() => Name;
}
internal readonly record struct UvEdge(PointF A, PointF B);

/// <summary>Exports existing texture coordinates; never unwraps or changes a model.</summary>
internal static class LiveryWireframe
{
    public const int DefaultSize = 2048;

    public static WireframeSurface[] Surfaces(YftFile model)
    {
        var fragment = model.Fragment ?? throw new InvalidDataException("The model has no vehicle fragment.");
        var drawables = new List<DrawableBase?> { fragment.Drawable, fragment.DrawableCloth };
        drawables.AddRange(fragment.DrawableArray?.data_items ?? []);
        foreach (var child in fragment.PhysicsLODGroup?.PhysicsLOD1?.Children?.data_items ?? [])
            drawables.Add(child.Drawable1 ?? child.Drawable2);
        var groups = new Dictionary<string, List<DrawableGeometry>>();
        var shaders = new Dictionary<string, ShaderFX?>();
        foreach (var drawable in drawables.OfType<DrawableBase>().Distinct())
        {
            var lod = drawable.DrawableModels;
            var models = new[] { lod?.High, lod?.Med, lod?.Low, lod?.VLow, lod?.Extra }.FirstOrDefault(items => items?.Length > 0) ?? [];
            foreach (var geometry in models.SelectMany(item => item.Geometries ?? []).Distinct())
            {
                var shader = geometry.Shader;
                if (shader == null && drawable.ShaderGroup?.Shaders?.data_items is { } all && geometry.ShaderID < all.Length) shader = all[geometry.ShaderID];
                string key = (shader?.Name.ToCleanString() ?? "Unnamed material") + " | " + Samplers(shader);
                if (!groups.TryGetValue(key, out var group)) { groups[key] = group = []; shaders[key] = shader; }
                if (!group.Contains(geometry)) group.Add(geometry);
            }
        }
        return groups.Select(group =>
        {
            int[] channels = Enumerable.Range(0, 8).Where(channel => group.Value.Any(geometry => HasChannel(Data(geometry), channel))).ToArray();
            bool livery = IsLivery(shaders[group.Key]) && channels.Contains(1);
            return new WireframeSurface(group.Key, livery, channels, group.Value.ToArray());
        }).Where(surface => surface.Channels.Length > 0).OrderByDescending(surface => surface.Livery).ThenBy(surface => surface.Name).ToArray();
    }

    internal static bool IsLivery(ShaderFX? shader) => shader != null && shader.Name.ToCleanString().StartsWith("vehicle_paint", StringComparison.OrdinalIgnoreCase)
        && (shader.ParametersList?.Hashes ?? []).Any(hash => (uint)hash == (uint)ShaderParamNames.DiffuseSampler2);

    private static string Samplers(ShaderFX? shader)
    {
        var values = shader?.ParametersList?.Parameters ?? [];
        return string.Join(", ", values.Where(value => value.DataType == 0).Select(value => (value.Data as TextureBase)?.Name).Where(name => !string.IsNullOrEmpty(name)).Distinct());
    }
    private static VertexData? Data(DrawableGeometry geometry) => geometry.VertexData ?? geometry.VertexBuffer?.Data1 ?? geometry.VertexBuffer?.Data2;
    private static bool HasChannel(VertexData? data, int channel) => data?.Info != null && (data.Info.Flags & (1u << (6 + channel))) != 0;

    public static UvEdge[] Edges(IEnumerable<WireframeSurface> surfaces, int channel, CancellationToken cancellation = default)
    {
        var edges = new Dictionary<(long, long, long, long), UvEdge>();
        foreach (var geometry in surfaces.SelectMany(surface => surface.Geometry).Distinct())
        {
            cancellation.ThrowIfCancellationRequested();
            var data = Data(geometry);
            if (!HasChannel(data, channel)) continue;
            var indices = geometry.IndexBuffer?.Indices ?? [];
            if (indices.Length % 3 != 0) throw new InvalidDataException("The model contains an incomplete triangle index buffer.");
            var uv = ReadUvs(data!, channel);
            for (int i = 0; i < indices.Length; i += 3)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                if (indices[i] >= uv.Length || indices[i + 1] >= uv.Length || indices[i + 2] >= uv.Length) throw new InvalidDataException("The model contains an invalid vertex index.");
                var a = uv[indices[i]]; var b = uv[indices[i + 1]]; var c = uv[indices[i + 2]];
                if (Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) < 1e-12) continue;
                float minX = Math.Min(a.X, Math.Min(b.X, c.X)), maxX = Math.Max(a.X, Math.Max(b.X, c.X));
                float minY = Math.Min(a.Y, Math.Min(b.Y, c.Y)), maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
                // Translate the entire triangle when UVs tile. Modulo on individual vertices distorts seams.
                double startX = Math.Ceiling(-maxX), endX = Math.Floor(1 - minX), startY = Math.Ceiling(-maxY), endY = Math.Floor(1 - minY);
                if ((endX - startX + 1) * (endY - startY + 1) > 64 || Math.Abs(startX) > 1e6 || Math.Abs(startY) > 1e6)
                    throw new InvalidDataException("This UV channel repeats too widely for a useful livery template. Choose a different surface or UV channel.");
                for (double x = startX; x <= endX; x++) for (double y = startY; y <= endY; y++)
                {
                    Add(a, b, (float)x, (float)y); Add(b, c, (float)x, (float)y); Add(c, a, (float)x, (float)y);
                }
            }
        }
        if (edges.Count == 0) throw new InvalidDataException("No usable UV triangles were found. Choose another surface or UV channel.");
        return edges.Values.ToArray();

        void Add(PointF first, PointF second, float x, float y)
        {
            var a = new PointF(first.X + x, first.Y + y); var b = new PointF(second.X + x, second.Y + y);
            if (!Clip(ref a, ref b)) return;
            long ax = (long)Math.Round(a.X * 1e6), ay = (long)Math.Round(a.Y * 1e6), bx = (long)Math.Round(b.X * 1e6), by = (long)Math.Round(b.Y * 1e6);
            if (ax == bx && ay == by) return;
            if (ax > bx || (ax == bx && ay > by)) (ax, ay, bx, by) = (bx, by, ax, ay);
            edges.TryAdd((ax, ay, bx, by), new(a, b));
        }
    }

    private static PointF[] ReadUvs(VertexData data, int channel)
    {
        int component = 6 + channel;
        var type = data.Info.GetComponentType(component);
        int width = VertexComponentTypes.GetSizeInBytes(type), offset = data.Info.GetComponentOffset(component);
        if (offset + width > data.VertexStride || (long)data.VertexCount * data.VertexStride > data.VertexBytes.LongLength)
            throw new InvalidDataException("The model contains a truncated UV vertex buffer.");
        var points = new PointF[data.VertexCount];
        for (int i = 0; i < points.Length; i++)
        {
            if (type is VertexComponentType.Half2 or VertexComponentType.Half4)
            { var uv = data.GetHalf2(i, component); points[i] = new((float)uv.X, (float)uv.Y); }
            else if (type is VertexComponentType.Float2 or VertexComponentType.Float3 or VertexComponentType.Float4)
            { var uv = data.GetVector2(i, component); points[i] = new(uv.X, uv.Y); }
            else throw new InvalidDataException("This model uses an unsupported UV encoding: " + type);
            if (!float.IsFinite(points[i].X) || !float.IsFinite(points[i].Y)) throw new InvalidDataException("The model contains non-finite UV coordinates.");
        }
        return points;
    }

    private static bool Clip(ref PointF a, ref PointF b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, from = 0, to = 1;
        bool Bound(double p, double q)
        {
            if (p == 0) return q >= 0;
            double r = q / p;
            if (p < 0) { if (r > to) return false; from = Math.Max(from, r); }
            else { if (r < from) return false; to = Math.Min(to, r); }
            return true;
        }
        if (!Bound(-dx, a.X) || !Bound(dx, 1 - a.X) || !Bound(-dy, a.Y) || !Bound(dy, 1 - a.Y)) return false;
        b = new((float)(a.X + to * dx), (float)(a.Y + to * dy));
        a = new((float)(a.X + from * dx), (float)(a.Y + from * dy)); return true;
    }

    public static Bitmap Render(UvEdge[] edges, int size, Color line, Image? reference = null)
    {
        if (size is < 128 or > 8192) throw new ArgumentOutOfRangeException(nameof(size));
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        if (reference != null) graphics.DrawImage(reference, new Rectangle(0, 0, size, size));
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(line, Math.Max(0.65f, size / 2048f));
        foreach (var edge in edges) graphics.DrawLine(pen, edge.A.X * (size - 1), edge.A.Y * (size - 1), edge.B.X * (size - 1), edge.B.Y * (size - 1));
        return bitmap;
    }
}
