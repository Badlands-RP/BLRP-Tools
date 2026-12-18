using System.Text.Json;

namespace BLRP.ClothingLocator;

internal sealed record OutfitPreviewItem(string ModelPath, bool IsProp, int Slot, IReadOnlyList<string> TexturePaths);

internal sealed record OutfitPreviewRequest(string GenderName, IReadOnlyList<OutfitPreviewItem> Items)
{
    public string Serialize() => JsonSerializer.Serialize(this);

    public static OutfitPreviewRequest Create(ClothingCatalog catalog, IReadOnlyList<ClothingEntry> selected)
    {
        if (selected.Count is 0 or > 20)
            throw new InvalidOperationException("Add between one and twenty custom models to the outfit.");
        Gender gender = selected[0].Gender;
        var slots = new HashSet<(bool IsProp, int Slot)>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<OutfitPreviewItem>();
        foreach (var entry in selected)
        {
            if (entry.Gender != gender || !slots.Add((entry.Component.IsProp, entry.Component.Slot)))
                throw new InvalidDataException("An outfit needs one gender and at most one model for each component or prop slot.");
            string model = Path.GetFullPath(entry.FilePath);
            string relative = Path.GetRelativePath(catalog.RootPath, model);
            if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                !Path.GetExtension(model).Equals(".ydd", StringComparison.OrdinalIgnoreCase) || !paths.Add(model))
                throw new InvalidDataException($"The outfit model is not a unique YDD in the indexed workspace: {model}");
            if (!File.Exists(model))
                throw new FileNotFoundException($"The outfit model disappeared: {Path.GetFileName(model)}. Locate it again or remove it from the outfit. No partial outfit was sent.", model);
            IReadOnlyList<string> textures = catalog.FindTextures(entry);
            if (textures.Count < entry.TextureCount)
                throw new FileNotFoundException($"A texture for {Path.GetFileName(model)} disappeared. Scan the folder again before previewing. No partial outfit was sent.");
            items.Add(new OutfitPreviewItem(model, entry.Component.IsProp, entry.Component.Slot, textures));
        }
        return new OutfitPreviewRequest(gender.ToString().ToLowerInvariant(), items);
    }

    internal static bool SelfTest()
    {
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("blrp-outfit-request-test-");
        try
        {
            string stream = Path.Combine(fixture.FullName, "clothing_addon_1", "stream");
            Directory.CreateDirectory(stream);
            const string componentPrefix = "mp_m_freemode_01_mp_m_c_addons_i";
            const string propPrefix = "mp_m_freemode_01_p_mp_m_c_addons_i";
            string oldTop = Path.Combine(stream, componentPrefix + "^jbib_000_u.ydd");
            string newTop = Path.Combine(stream, componentPrefix + "^jbib_001_u.ydd");
            string prop = Path.Combine(stream, propPrefix + "^p_eyes_001.ydd");
            string oldTexture = Path.Combine(stream, componentPrefix + "^jbib_diff_000_a_uni.ytd");
            string newTextureA = Path.Combine(stream, componentPrefix + "^jbib_diff_001_a_uni.ytd");
            string newTextureB = Path.Combine(stream, componentPrefix + "^jbib_diff_001_b_uni.ytd");
            string propTexture = Path.Combine(stream, propPrefix + "^p_eyes_diff_001_a.ytd");
            foreach (string path in new[] { oldTop, newTop, prop, oldTexture, newTextureA, newTextureB, propTexture })
                File.WriteAllBytes(path, [1]);
            var catalog = Task.Run(() => ClothingCatalog.LoadAsync(fixture.FullName)).GetAwaiter().GetResult();
            ClothingEntry Item(string path) => catalog.Entries.Single(item => item.FilePath == path);
            var firstRequest = Create(catalog, [Item(oldTop), Item(prop)]);
            var nextRequest = Create(catalog, [Item(newTop), Item(prop)]);
            if (firstRequest.Items[0].ModelPath != oldTop || !firstRequest.Items[0].TexturePaths.SequenceEqual([oldTexture]))
                return false;
            using var json = JsonDocument.Parse(nextRequest.Serialize());
            var items = json.RootElement.GetProperty("Items");
            if (items.GetArrayLength() != 2 || json.RootElement.GetProperty("GenderName").GetString() != "male" ||
                items[0].GetProperty("ModelPath").GetString() != newTop || items[0].GetProperty("Slot").GetInt32() != 11 ||
                !items[0].GetProperty("TexturePaths").EnumerateArray().Select(p => p.GetString()).SequenceEqual([newTextureA, newTextureB]) ||
                !items[1].GetProperty("IsProp").GetBoolean() || items[1].GetProperty("Slot").GetInt32() != 1 ||
                !items[1].GetProperty("TexturePaths").EnumerateArray().Select(p => p.GetString()).SequenceEqual([propTexture]))
                return false;

            File.Delete(newTop);
            try { Create(catalog, [Item(newTop), Item(prop)]); return false; }
            catch (FileNotFoundException) { return true; }
        }
        finally { fixture.Delete(recursive: true); }
    }
}
