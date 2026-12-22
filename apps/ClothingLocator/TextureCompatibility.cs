using System.Numerics;
using CodeWalker.GameFiles;

namespace BLRP.ClothingLocator;

internal sealed record DiffuseBindings(IReadOnlyList<string> External, IReadOnlyList<string> Embedded, string? Problem)
{
    public string? SingleExternal => Problem == null && Embedded.Count == 0 && External.Count == 1 ? External[0] : null;
    public string Description =>
        $"Model's internal texture name: {(External.Count > 0 ? string.Join(", ", External) : "none")}" +
        (Embedded.Count > 0 ? $"\nBuilt-in texture names: {string.Join(", ", Embedded)}" : "") +
        (Problem != null ? $"\n{Problem}" : "");
}

internal enum TextureUvStatus { Match, Changed, Unverified, NotChecked }
internal sealed record TextureUvCheck(TextureUvStatus Status, string Summary, string Details, string? SourceModelPath)
{
    public bool RequiresReview => Status is TextureUvStatus.Changed or TextureUvStatus.Unverified;
}
internal sealed record TextureCompatibilityCheck(DiffuseBindings Installed, DiffuseBindings? Source, TextureUvCheck Uv);
internal sealed record TextureNameCheck(string InstalledName, string IncomingName, string PreparedName, bool Repaired,
    bool Uncertain, bool SamePixels, string Details)
{
    public string Summary => Uncertain ? "Check the texture name in Details." : Repaired ? "Texture name handled automatically." : "Texture name matches.";
}

internal static class TextureCompatibility
{
    private const float PositionTolerance = 0.0001f;
    private const float UvTolerance = 0.0005f;
    private const float CellSize = 0.00025f;
    private static readonly uint DiffuseSampler = JenkHash.GenHash("diffusesampler");
    private static readonly int[][] CornerOrders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
    private static readonly string[] LodNames = ["High", "Medium", "Low", "Very low"];
    private sealed record UvTriangle(LodVertex[] Corners)
    {
        public Vector3 Center => (Corners[0].Position + Corners[1].Position + Corners[2].Position) / 3f;
    }
    private sealed record UvComparison(int Matched, int ChangedCorners, int SplitGroups = 0);
    private readonly record struct UvTriangleKey((int U, int V) A, (int U, int V) B, (int U, int V) C);
    private sealed record UvMesh(UvTriangle[] Triangles, bool MissingUv);

    public static string? FindCompanionModel(IReadOnlyList<string> texturePaths)
    {
        string[] folders = texturePaths.Select(path => Path.GetDirectoryName(Path.GetFullPath(path))!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (folders.Length != 1) return null;
        try
        {
            string[] models = Directory.GetFiles(folders[0], "*.ydd", SearchOption.TopDirectoryOnly);
            return models.Length == 1 ? models[0] : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public static TextureCompatibilityCheck Inspect(byte[] installedModel, string? sourceModelPath)
    {
        YddFile installed;
        DiffuseBindings bindings;
        try
        {
            installed = LoadModel(installedModel);
            bindings = ReadBindings(installed);
        }
        catch (Exception error)
        {
            return new(new([], [], "Could not inspect the installed model: " + error.Message), null,
                new(TextureUvStatus.Unverified, "Could not check the installed model’s texture layout.", error.Message, sourceModelPath));
        }
        if (string.IsNullOrWhiteSpace(sourceModelPath))
            return new(bindings, null, new(TextureUvStatus.NotChecked, "Optional layout check skipped.",
                "If the artist supplied a model (YDD), you can choose it to check the layout.", null));
        try
        {
            YddFile source = LoadModel(File.ReadAllBytes(sourceModelPath));
            return new(bindings, ReadBindings(source), CompareModels(installed, source, sourceModelPath));
        }
        catch (Exception error)
        {
            return new(bindings, null, new(TextureUvStatus.Unverified, "Could not check the supplied model’s texture layout.", error.Message, sourceModelPath));
        }
    }

    private static YddFile LoadModel(byte[] bytes)
    {
        var file = new YddFile();
        file.Load(bytes);
        if (file.DrawableDict?.Drawables?.data_items is not { Length: > 0 }) throw new InvalidDataException("No readable drawable dictionary.");
        return file;
    }

    private static IEnumerable<(Drawable Drawable, DrawableModel Model, DrawableGeometry Geometry)> Geometries(YddFile file, int lod)
    {
        foreach (Drawable drawable in file.DrawableDict.Drawables.data_items)
        {
            DrawableModel[] models = lod switch
            {
                0 => drawable.DrawableModels?.High ?? [],
                1 => drawable.DrawableModels?.Med ?? [],
                2 => drawable.DrawableModels?.Low ?? [],
                _ => drawable.DrawableModels?.VLow ?? []
            };
            foreach (DrawableModel model in models)
                foreach (DrawableGeometry geometry in model.Geometries ?? [])
                    yield return (drawable, model, geometry);
        }
    }

    private static DiffuseBindings ReadBindings(YddFile file)
    {
        var external = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var embedded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool unresolved = false;
        foreach (var (drawable, _, geometry) in Enumerable.Range(0, LodNames.Length).SelectMany(lod => Geometries(file, lod)))
        {
            ShaderParametersBlock? parameters = geometry.Shader?.ParametersList;
            int index = Array.FindIndex(parameters?.Hashes ?? [], hash => (uint)hash == DiffuseSampler);
            if (index < 0 || parameters?.Parameters.ElementAtOrDefault(index)?.Data is not TextureBase reference ||
                string.IsNullOrWhiteSpace(reference.Name) || reference.NameHash != JenkHash.GenHash(reference.Name.ToLowerInvariant()))
            {
                unresolved = true;
                continue;
            }
            if (reference is Texture || drawable.ShaderGroup?.TextureDictionary?.Lookup(reference.NameHash) != null)
                embedded.Add(reference.Name);
            else external.Add(reference.Name);
        }
        return new(external.Order(StringComparer.OrdinalIgnoreCase).ToArray(), embedded.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            unresolved ? "Some parts of the model have an unclear texture name. Check the name manually." : null);
    }

    public static TextureNameCheck CheckName(TextureCompatibilityCheck check, TextureDictionary original, TextureDictionary incoming)
    {
        Texture oldTexture = original.Textures.data_items.Single();
        Texture source = incoming.Textures.data_items.Single();
        string installed = oldTexture.Name;
        string supplied = source.Name ?? "";
        string? expected = check.Installed.SingleExternal;
        string prepared = expected ?? installed;
        bool repaired = !string.Equals(prepared, installed, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(prepared, supplied, StringComparison.OrdinalIgnoreCase) ||
            original.Lookup(JenkHash.GenHash(prepared.ToLowerInvariant())) == null || incoming.Lookup(JenkHash.GenHash(prepared.ToLowerInvariant())) == null;
        bool uncertain = expected == null;
        bool unchanged = oldTexture.Width == source.Width && oldTexture.Height == source.Height && oldTexture.Format == source.Format &&
            oldTexture.Levels == source.Levels && (oldTexture.Data?.FullData ?? []).AsSpan().SequenceEqual(source.Data?.FullData ?? []);
        var messages = new List<string>();
        if (expected == null)
            messages.Add("The model has multiple, embedded or unknown texture references. Check the names below before replacing the texture.\n" + check.Installed.Description);
        else
        {
            uint expectedHash = JenkHash.GenHash(expected.ToLowerInvariant());
            bool currentDiffers = original.Lookup(expectedHash) == null || !installed.Equals(expected, StringComparison.OrdinalIgnoreCase);
            bool incomingDiffers = incoming.Lookup(expectedHash) == null || !supplied.Equals(expected, StringComparison.OrdinalIgnoreCase);
            if (currentDiffers || incomingDiffers)
            {
                messages.Add("Texture name handled automatically. No action needed.");
                messages.Add($"Internal name used: '{expected}'. Your YTD filename keeps its variant letter.");
            }
            else messages.Add("Texture name matches. No action needed.");
        }
        if (check.Source?.SingleExternal is { } sourceName && !sourceName.Equals(supplied, StringComparison.OrdinalIgnoreCase))
            messages.Add($"The supplied model uses a different internal name ('{sourceName}').");
        if (unchanged) messages.Add("The new texture has exactly the same artwork as the current one.");
        return new(installed, supplied, prepared, repaired, uncertain, unchanged, string.Join("\n", messages));
    }

    private static UvMesh ReadUvMesh(YddFile file, int lod)
    {
        var triangles = new List<UvTriangle>();
        bool missingUv = false;
        foreach (var (drawable, model, geometry) in Geometries(file, lod))
        {
            VertexData vertices = geometry.VertexData;
            ushort[] indices = geometry.IndexBuffer?.Indices ?? [];
            if (vertices?.Info == null || (vertices.Info.Flags & (1 << 6)) == 0 || indices.Length % 3 != 0)
            {
                missingUv = true;
                continue;
            }
            Matrix4x4 transform = model.HasSkin == 0 ? LodPreviewScene.ModelTransform(drawable.Skeleton, model.BoneIndex) : Matrix4x4.Identity;
            LodVertex[] corners = Enumerable.Range(0, vertices.VertexCount)
                .Select(index => LodPreviewScene.ReadVertex(vertices, index, transform)).ToArray();
            for (int index = 0; index < indices.Length; index += 3)
                triangles.Add(new([corners[indices[index]], corners[indices[index + 1]], corners[indices[index + 2]]]));
        }
        return new(triangles.ToArray(), missingUv);
    }

    private static TextureUvCheck CompareModels(YddFile installed, YddFile source, string path)
    {
        var details = new List<string>();
        int totalChanged = 0, comparedCorners = 0, splitGroups = 0;
        bool complete = true;
        for (int lod = 0; lod < LodNames.Length; lod++)
        {
            UvMesh target = ReadUvMesh(installed, lod);
            UvMesh candidate = ReadUvMesh(source, lod);
            if (target.Triangles.Length == 0 && !target.MissingUv) continue;
            if (candidate.Triangles.Length == 0)
            {
                details.Add($"{LodNames[lod]}: source has no comparable UV mesh.");
                complete = false;
                continue;
            }
            UvComparison comparison = CompareTriangles(target.Triangles, candidate.Triangles);
            totalChanged += comparison.ChangedCorners;
            splitGroups += comparison.SplitGroups;
            comparedCorners += comparison.Matched * 3;
            details.Add($"{LodNames[lod]}: {comparison.Matched:N0}/{target.Triangles.Length:N0} installed triangles matched ({candidate.Triangles.Length:N0} source triangles); {comparison.ChangedCorners:N0} UV corners changed." +
                (target.MissingUv || candidate.MissingUv ? " Some geometry lacks readable UVs." : ""));
            complete &= !target.MissingUv && !candidate.MissingUv && comparison.Matched == target.Triangles.Length && comparison.Matched == candidate.Triangles.Length;
        }
        if (totalChanged > 0)
        {
            string overlap = splitGroups > 0
                ? "\nSome parts of the old model share one area of the texture. The new model gives those parts separate areas. Different designs in those areas may need a separate model."
                : "";
            return new(TextureUvStatus.Changed, "Texture layout differs — the design may look wrong.",
                "The new model puts the texture in different places. Ask the artist to use the old model’s layout, or import the new model as its own item." + overlap +
                $"\n\nUV check: {totalChanged:N0} of {comparedCorners:N0} matched corners changed." +
                (splitGroups > 0 ? $" {splitGroups:N0} shared UV triangle groups use different areas in the new model." : "") +
                "\n" + string.Join("\n", details), path);
        }
        if (complete && comparedCorners > 0)
            return new(TextureUvStatus.Match, "Texture layout matches the installed model.", string.Join("\n", details), path);
        return new(TextureUvStatus.Unverified, "Could only check part of the texture layout.",
            "The models have different shapes or levels of detail. Check the preview to make sure the design looks right.\n\n" + string.Join("\n", details), path);
    }

    private static (int X, int Y, int Z) Cell(Vector3 p) => ((int)MathF.Floor(p.X / CellSize), (int)MathF.Floor(p.Y / CellSize), (int)MathF.Floor(p.Z / CellSize));

    private static UvComparison CompareTriangles(UvTriangle[] installed, UvTriangle[] source)
    {
        var sourceBuckets = source.Select((triangle, index) => (triangle, index)).ToLookup(pair => Cell(pair.triangle.Center));
        var used = new HashSet<int>();
        var sourceUvByTargetUv = new Dictionary<UvTriangleKey, UvTriangle>();
        var split = new HashSet<UvTriangleKey>();
        int matched = 0, changed = 0;
        foreach (UvTriangle triangle in installed)
        {
            var cell = Cell(triangle.Center);
            int bestIndex = -1, bestChanges = 4;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                    {
                        foreach (var pair in sourceBuckets[(cell.X + x, cell.Y + y, cell.Z + z)])
                        {
                            if (used.Contains(pair.index)) continue;
                            int? differences = CompareCorners(triangle, pair.triangle);
                            if (differences is int count && count < bestChanges)
                            {
                                bestIndex = pair.index;
                                bestChanges = count;
                            }
                        }
                    }
            if (bestIndex < 0) continue;
            used.Add(bestIndex);
            matched++;
            changed += bestChanges;
            UvTriangleKey oldUv = UvKey(triangle);
            UvTriangle newUv = source[bestIndex];
            if (!sourceUvByTargetUv.TryAdd(oldUv, newUv) && !SameUvArea(sourceUvByTargetUv[oldUv], newUv))
                split.Add(oldUv);
        }
        return new(matched, changed, split.Count);
    }

    private static bool SameUvArea(UvTriangle a, UvTriangle b) => CornerOrders.Any(order =>
        Enumerable.Range(0, 3).All(index => Vector2.Distance(a.Corners[index].UV, b.Corners[order[index]].UV) <= UvTolerance));

    private static UvTriangleKey UvKey(UvTriangle triangle)
    {
        var points = triangle.Corners.Select(corner => (U: (int)MathF.Round(corner.UV.X * 10000), V: (int)MathF.Round(corner.UV.Y * 10000)))
            .OrderBy(point => point.U).ThenBy(point => point.V).ToArray();
        return new(points[0], points[1], points[2]);
    }

    private static int? CompareCorners(UvTriangle a, UvTriangle b)
    {
        int? best = null;
        foreach (int[] order in CornerOrders)
        {
            if (Enumerable.Range(0, 3).Any(index => Vector3.Distance(a.Corners[index].Position, b.Corners[order[index]].Position) > PositionTolerance)) continue;
            int changed = Enumerable.Range(0, 3).Count(index => Vector2.Distance(a.Corners[index].UV, b.Corners[order[index]].UV) > UvTolerance);
            best = best == null ? changed : Math.Min(best.Value, changed);
        }
        return best;
    }

    internal static bool SelfTest()
    {
        LodVertex a = new(new Vector3(-.001f, 0, 0), new Vector2(.1f, .1f));
        LodVertex b = new(new Vector3(1, 0, 0), new Vector2(.8f, .1f));
        LodVertex c = new(new Vector3(0, 1, 0), new Vector2(.1f, .8f));
        UvTriangle triangle = new([a, b, c]);
        UvTriangle reordered = new([c, b with { Position = b.Position + new Vector3(.00002f, 0, 0) }, a]);
        UvTriangle changed = new([a, b with { UV = new Vector2(.2f, .9f) }, c]);
        UvTriangle different = new([a with { Position = new Vector3(3, 3, 3) }, b, c]);
        UvTriangle other = new(triangle.Corners.Select(corner => corner with { Position = corner.Position + Vector3.UnitZ }).ToArray());
        UvTriangle split = new(other.Corners.Select(corner => corner with { UV = corner.UV + new Vector2(.1f, .1f) }).ToArray());
        static TextureDictionary DictionaryWith(string name)
        {
            var dictionary = new TextureDictionary();
            dictionary.BuildFromTextureList([new Texture { Name = name, NameHash = JenkHash.GenHash(name) }]);
            return dictionary;
        }
        var installed = DictionaryWith("old_name");
        var incoming = DictionaryWith("new_name");
        var uvResult = new TextureUvCheck(TextureUvStatus.NotChecked, "", "", null);
        TextureNameCheck fixedName = CheckName(new(new(["target_name"], [], null), null, uvResult), installed, incoming);
        TextureNameCheck unclearName = CheckName(new(new(["one", "two"], [], null), null, uvResult), installed, incoming);
        TextureNameCheck differentSourceName = CheckName(new(new(["target_name"], [], null), new(["source_name"], [], null), uvResult), installed, incoming);
        if (uvResult.RequiresReview || !new TextureUvCheck(TextureUvStatus.Changed, "", "", null).RequiresReview ||
            !new TextureUvCheck(TextureUvStatus.Unverified, "", "", null).RequiresReview) return false;
        if (fixedName.PreparedName != "target_name" || !fixedName.Repaired || fixedName.Uncertain ||
            unclearName.PreparedName != "old_name" || !unclearName.Uncertain || differentSourceName.Uncertain) return false;
        return CompareTriangles([triangle, other], [triangle, split]) == new UvComparison(2, 3, 1) &&
            CompareTriangles([triangle], [reordered]) == new UvComparison(1, 0) &&
            CompareTriangles([triangle], [changed]) == new UvComparison(1, 1) &&
            CompareTriangles([triangle], [different]) == new UvComparison(0, 0);
    }
}
