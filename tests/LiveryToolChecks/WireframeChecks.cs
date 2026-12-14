using Badlands.LiveryTool;
using CodeWalker.GameFiles;

internal static class WireframeChecks
{
    public static void Run(Action<bool, string> check, Action<Action, string> reject)
    {
        WireframeSurface Surface(PointF[] points, bool half = false)
        {
            var info = new VertexDeclaration { Flags = 1u << 7, Types = (VertexDeclarationTypes)((ulong)(half ? 1 : 5) << 28) };
            info.UpdateCountAndStride();
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            foreach (var point in points)
            {
                if (half) { writer.Write(BitConverter.HalfToUInt16Bits((Half)point.X)); writer.Write(BitConverter.HalfToUInt16Bits((Half)point.Y)); }
                else { writer.Write(point.X); writer.Write(point.Y); }
            }
            return new("Test paint", true, [1], [new DrawableGeometry
            {
                VertexData = new VertexData { Info = info, VertexStride = info.Stride, VertexCount = points.Length, VertexBytes = stream.ToArray() },
                IndexBuffer = new IndexBuffer { Indices = [0, 1, 2, 0, 1, 2] }
            }]);
        }
        var triangle = Surface([new(.1f, .1f), new(.8f, .1f), new(.1f, .4f)]);
        var shader = new ShaderFX { Name = new MetaHash(JenkHash.GenHash("vehicle_paint4")), ParametersList = new ShaderParametersBlock { Hashes = [(MetaName)ShaderParamNames.DiffuseSampler2] } };
        JenkIndex.Ensure("vehicle_paint4");
        check(LiveryWireframe.IsLivery(shader), "native sampler hashes identify livery paint without case-sensitive name rehashing");
        shader.ParametersList.Hashes = [(MetaName)ShaderParamNames.DiffuseSampler];
        check(!LiveryWireframe.IsLivery(shader), "ordinary paint without a livery sampler is excluded from automatic livery surfaces");
        var edges = LiveryWireframe.Edges([triangle], 1);
        check(edges.Length == 3, "wireframe deduplicates shared triangle edges");
        using (var image = LiveryWireframe.Render(edges, LiveryWireframe.DefaultSize, Color.Black))
        {
            check(image.Size == new Size(2048, 2048), "wireframe default export is 2048 by 2048");
            check(image.GetPixel(1024, 1024).A == 0, "wireframe background remains transparent");
            check(image.GetPixel(800, 205).A > 0 && image.GetPixel(800, 1842).A == 0, "wireframe uses texture-space V orientation without vertical mirroring");
            using var memory = new MemoryStream(); image.Save(memory, System.Drawing.Imaging.ImageFormat.Png); memory.Position = 0;
            using var reloaded = new Bitmap(memory);
            check(reloaded.Size == image.Size && reloaded.GetPixel(1024, 1024).A == 0, "wireframe PNG preserves size and alpha after reload");
        }
        var half = LiveryWireframe.Edges([Surface([new(.25f, .25f), new(.75f, .25f), new(.25f, .75f)], true)], 1);
        check(half.Length == 3 && half.All(edge => edge.A.X >= .25f && edge.B.Y <= .75f), "native half-float UV coordinates decode correctly");
        var tiled = LiveryWireframe.Edges([Surface([new(.9f, .2f), new(1.1f, .2f), new(.9f, .4f)])], 1);
        check(tiled.All(edge => Math.Abs(edge.A.X - edge.B.X) < .11f) && tiled.Any(edge => edge.A.X < .11f), "tiled UV triangles wrap and clip without long seam-crossing edges");
        reject(() => LiveryWireframe.Edges([Surface([new(float.NaN, 0), new(1, 0), new(0, 1)])], 1), "non-finite UVs report an actionable failure");
        reject(() => LiveryWireframe.Edges([Surface([new(0, 0), new(100, 0), new(0, 100)])], 1), "excessive UV repeats cannot stall template generation");
        triangle.Geometry[0].IndexBuffer.Indices = [0, 1, 99];
        reject(() => LiveryWireframe.Edges([triangle], 1), "invalid native UV indices are rejected");
        reject(() => LiveryWireframe.Edges([triangle], 0), "an absent UV channel cannot export an empty template");
    }
}
