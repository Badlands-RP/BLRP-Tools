using System.IO.Compression;
using System.Text.Json;

namespace BLRP.ClothingLocator;

internal static class SelectedItemExport
{
    public static int Custom(ClothingCatalog catalog, ClothingEntry entry, string output, bool overwrite)
    {
        if (!File.Exists(entry.FilePath)) throw new FileNotFoundException("The selected model is missing. Scan the folder again.", entry.FilePath);
        IReadOnlyList<string> textures = catalog.FindTextures(entry);
        if (textures.Count < entry.TextureCount)
            throw new FileNotFoundException("One or more indexed textures are missing. Restore them or scan the folder again before exporting.");
        string[] files = [entry.FilePath, ..textures];
        var assets = files.Select(path => (Path: path, Name: RelativeAssetPath(catalog.RootPath, path))).ToArray();
        WriteZip(output, overwrite, assets,
            new BlacklistBundleManifest(1, "Selected item", DateTime.UtcNow, assets.Select(asset => asset.Name).ToArray()));
        return files.Length - 1;
    }

    public static int Rockstar(BaseGameCatalog catalog, BaseGameClothingEntry entry, string output, bool overwrite)
    {
        string relativeOutput = Path.GetRelativePath(catalog.Installation.RootPath, Path.GetFullPath(output)).Replace('\\', '/');
        if (!Path.IsPathRooted(relativeOutput) && relativeOutput != ".." && !relativeOutput.StartsWith("../", StringComparison.Ordinal))
            throw new IOException("Choose an export destination outside the GTA V installation.");
        string[] expected = entry.TextureEntries.Select(texture => texture.Name).Prepend(entry.ModelEntry.Name).ToArray();
        if (expected.Any(name => string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || !IsAsset(name)) ||
            expected.Distinct(StringComparer.OrdinalIgnoreCase).Count() != expected.Length)
            throw new InvalidDataException("The selected Rockstar archive has invalid or duplicate asset names.");

        DirectoryInfo staging = Directory.CreateTempSubdirectory("blrp-selected-item-");
        try
        {
            var assets = catalog.Extract(entry, staging.FullName)
                .Select(path => (Path: path, Name: RelativeAssetPath(staging.FullName, path))).ToArray();
            WriteZip(output, overwrite, assets, null);
            return assets.Length - 1;
        }
        finally
        {
            // Delete only the private temporary directory created in this method.
            try { staging.Delete(recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsAsset(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ydd" or ".ytd";

    private static string RelativeAssetPath(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        if (!IsAsset(relative) || Path.IsPathRooted(relative) ||
            relative.Split('/').Any(segment => segment is "" or "." or ".."))
            throw new InvalidDataException("An asset is outside its expected clothing folder.");
        return relative;
    }

    private static void WriteZip(string output, bool overwrite, IReadOnlyList<(string Path, string Name)> assets, BlacklistBundleManifest? manifest)
    {
        string destination = Path.GetFullPath(output);
        if (!Path.GetExtension(destination).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a destination ending in .zip.");
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".blrp-item-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var asset in assets)
                    zip.CreateEntryFromFile(asset.Path, asset.Name, CompressionLevel.Optimal);
                if (manifest != null)
                {
                    using Stream manifestStream = zip.CreateEntry(BlacklistBundle.ManifestFileName).Open();
                    JsonSerializer.Serialize(manifestStream, manifest);
                }
            }
            File.Move(temporary, destination, overwrite);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static bool SelfTest()
    {
        DirectoryInfo scratch = Directory.CreateTempSubdirectory("blrp-one-item-test-");
        try
        {
            string root = scratch.FullName;
            string stream = Path.Combine(root, "clothing_addon_1", "stream");
            Directory.CreateDirectory(stream);
            const string collection = "mp_m_freemode_01_mp_m_c_addons_i";
            string model = Path.Combine(stream, collection + "^jbib_000_u.ydd");
            string first = Path.Combine(stream, collection + "^jbib_diff_000_a_uni.ytd");
            string second = Path.Combine(stream, collection + "^jbib_diff_000_b_uni.ytd");
            string unrelated = Path.Combine(stream, collection + "^jbib_diff_001_a_uni.ytd");
            File.WriteAllBytes(model, [1]);
            File.WriteAllBytes(first, [2]);
            File.WriteAllBytes(second, [3]);
            File.WriteAllBytes(unrelated, [4]);
            var catalog = Task.Run(() => ClothingCatalog.LoadAsync(root)).GetAwaiter().GetResult();
            var component = ClothingComponents.ByCode["jbib"];
            var entry = catalog.FindByGlobalIndex(Gender.Male, component, component.DefaultOffset(Gender.Male), component.DefaultOffset(Gender.Male));
            if (entry == null) return false;

            string output = Path.Combine(root, "selected.zip");
            if (Custom(catalog, entry, output, false) != 2) return false;
            string[] expected = new[] { model, first, second }.Select(path => RelativeAssetPath(root, path)).ToArray();
            using (ZipArchive zip = ZipFile.OpenRead(output))
            {
                if (!zip.Entries.Select(item => item.FullName).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(expected.Append(BlacklistBundle.ManifestFileName))) return false;
                for (int i = 0; i < expected.Length; i++)
                {
                    using Stream payload = zip.GetEntry(expected[i])!.Open();
                    if (payload.ReadByte() != i + 1 || payload.ReadByte() != -1) return false;
                }
            }

            if (!BlacklistBundle.ReviewReimport(root, output).Select(path => path.Replace('\\','/'))
                .ToHashSet(StringComparer.Ordinal).SetEquals(expected)) return false;

            byte[] initialZip = File.ReadAllBytes(output);
            try { Custom(catalog, entry, output, false); return false; }
            catch (IOException) { }
            if (!initialZip.SequenceEqual(File.ReadAllBytes(output))) return false;

            File.Delete(first);
            File.Delete(second);
            try { Custom(catalog, entry, output, true); return false; }
            catch (FileNotFoundException) { }
            if (!initialZip.SequenceEqual(File.ReadAllBytes(output))) return false;
            var rescanned = Task.Run(() => ClothingCatalog.LoadAsync(root)).GetAwaiter().GetResult();
            var modelOnly = rescanned.FindByGlobalIndex(Gender.Male, component, component.DefaultOffset(Gender.Male), component.DefaultOffset(Gender.Male));
            if (modelOnly == null || Custom(rescanned, modelOnly, output, true) != 0) return false;
            File.Delete(model);
            try { Custom(catalog, entry, output, true); return false; }
            catch (FileNotFoundException) { }
            using ZipArchive remaining = ZipFile.OpenRead(output);
            return remaining.Entries.Count == 2 && remaining.GetEntry(expected[0]) != null;
        }
        finally { scratch.Delete(recursive: true); }
    }
}
