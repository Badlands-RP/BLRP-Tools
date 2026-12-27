using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using BCnEncoder.Decoder;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using BCnEncoder.Shared.ImageFiles;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
using SkiaSharp;

namespace BLRP.ClothingLocator;

internal sealed record ClothingImportPlan(
    string RootPath,
    Gender Gender,
    ComponentDefinition Component,
    string ModelPath,
    IReadOnlyList<string> TexturePaths,
    bool HasSkin,
    int Pack,
    int PackDrawableIndex,
    int GlobalIndex,
    int ExistingCount,
    string CollectionName,
    string YmtPath,
    string TargetDirectory,
    string ModelFileName,
    IReadOnlyList<string> TextureFileNames,
    PedFile PedFile,
    MCPVDrawblData? DrawableTemplate = null,
    MCComponentInfo? ComponentInfoTemplate = null,
    CPedPropMetaData? PropTemplate = null,
    bool CopyRawAssets = false,
    bool OptimizeTextures = false)
{
    public bool ReusesSlot => PackDrawableIndex < ExistingCount;
    public int CountAfterImport => ExistingCount + (ReusesSlot ? 0 : 1);
    public int SlotLimit => ClothingImporter.GetDrawableLimit(Pack, Component);
    public int RemainingSlots => Math.Max(0, SlotLimit - CountAfterImport);
    public bool NearCapacity => RemainingSlots <= 8;
    public bool UsesExpandedSlot => !Component.IsProp && PackDrawableIndex >= ClothingImporter.LegacyDrawableLimit;
}

internal sealed record TextureReplacement(string SourcePath, string TargetPath, byte[] Original, byte[] Replacement, TextureNameCheck NameCheck, bool MissingMipmaps);
internal sealed record TextureReplacementPlan(ClothingEntry Item, byte[] Model, IReadOnlyList<TextureReplacement> Textures, TextureCompatibilityCheck Compatibility);

internal sealed record RegisteredClothingTexture(int Index, string Path);
internal sealed record ClothingTextureImportResult(string TexturePath, int TextureCount, string Compression);
internal sealed class ClothingTextureBatchException(
    IReadOnlyList<ClothingTextureImportResult> completed, string failedPath, int total, Exception inner)
    : InvalidOperationException(
        $"Imported {completed.Count} of {total} selected textures before {Path.GetFileName(failedPath)} failed: {inner.Message}", inner)
{
    public IReadOnlyList<ClothingTextureImportResult> Completed { get; } = completed.ToArray();
}

internal sealed record ClothingMetadataUpdateResult(string? BackupDirectory, string CreatureMetadataPath);
internal sealed record ShoeSettings(float HeelHeight, string ShoeSound);
internal sealed record YmtSettings(string Audio, uint Flags, string RenderFlag, float HeelHeight, float HairScale);
internal sealed record YmtSettingsUpdateResult(string? BackupDirectory, string? CreatureMetadataPath);
internal sealed record YmtFlagOption(uint Value, string Name)
{
    public override string ToString() => Name;
}
internal sealed record ClothingModelQuality(
    string Summary,
    string Details,
    long? HighPolygons = null,
    long? MediumPolygons = null,
    long? LowPolygons = null,
    IReadOnlyList<string>? TextureWarnings = null);

internal static class ClothingImporter
{
    public const int LegacyDrawableLimit = 128;
    private const int ExpandedDrawableLimit = 255;

    // The expanded component sync range requires updated FiveM clients and server.
    // A collection count of 256 would overflow the game's byte-sized count.
    public static int GetDrawableLimit(int pack, ComponentDefinition component) =>
        pack == 5 && !component.IsProp ? ExpandedDrawableLimit : LegacyDrawableLimit;
    private const int MaxTextureDimension = 2048;
    public static IReadOnlyList<string> ShoeSounds { get; } = Array.AsReadOnly(new[]
    {
        "none",
        "footsteps_generic",
        "shoe_barefoot",
        "shoe_heels",
        "shoe_normal_heels",
        "shoe_high_heels",
        "shoe_heavy_boots",
        "shoe_rubber_boots",
        "shoe_rubber",
        "shoe_flip_flops",
        "shoe_dress_shoes",
        "shoe_golf_shoes",
        "shoe_trainers",
        "shoe_scuba_flippers",
        "shoe_cowboy_boots",
        "shoe_clown_shoes",
        "shoe_gold_shoes",
        "shoe_silent"
    });
    public static IReadOnlyList<string> PropRenderFlags { get; } = ["PRF_ALPHA", "PRF_DECAL", "PRF_CUTOUT"];
    public static IReadOnlyList<YmtFlagOption> DrawableFlags { get; } =
    [
        new(1, "BULKY"), new(2, "JOB"), new(4, "SUNNY"), new(8, "WET"), new(16, "COLD"),
        new(32, "NOT IN CAR"), new(64, "BIKE ONLY"), new(128, "NOT INDOORS"),
        new(256, "FIRE RETARDANT"), new(512, "ARMOURED"), new(1024, "LIGHTLY ARMOURED"),
        new(2048, "HIGH DETAIL"), new(4096, "DEFAULT HELMET"), new(8192, "RANDOM HELMET"),
        new(16384, "SCRIPT HELMET"), new(32768, "FLIGHT HELMET"), new(65536, "HIDE IN FIRST PERSON"),
        new(131072, "USE PHYSICS HAT 2"), new(262144, "PILOT HELMET"),
        new(524288, "WET MORE"), new(1048576, "WET LESS")
    ];

    internal static string DumpYmtXml(string path) => MetaXml.GetXml(LoadPedFile(path).Meta);

    internal static bool OwnsCloth(string rootPath, ClothingEntry entry)
    {
        if (entry.Component.IsProp) return false;
        PedFile ped = LoadPedFile(GetYmtPath(rootPath, entry));
        return GetDrawables(ped, entry.Component.Slot)?.ElementAtOrDefault(entry.RelativeIndex)?.Data.clothData.ownsCloth != 0;
    }

    private static readonly string[] RomanPacks = ["i", "ii", "iii", "iv", "v"];
    private static readonly Regex TextureNamePattern = new(
        @"_(?<variant>[a-z])_(?<suffix>uni|whi|bla|chi|lat|ara|kor|pak)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private sealed record TextureLayout(string Path, char Variant, string Suffix);
    private static readonly uint PedHairSpiked = JenkHash.GenHash("ped_hair_spiked");
    private static readonly uint PedHairSpikedFile = JenkHash.GenHash("ped_hair_spiked.sps");
    private static readonly uint PedHairCutoutAlpha = JenkHash.GenHash("ped_hair_cutout_alpha");
    private static readonly uint PedHairCutoutAlphaFile = JenkHash.GenHash("ped_hair_cutout_alpha.sps");
    private static readonly uint HairOrderNumber = JenkHash.GenHash("ordernumber");
    private static readonly uint DiffuseSampler = JenkHash.GenHash("diffusesampler");

    public static ClothingImportPlan CreatePlan(
        string rootPath,
        Gender gender,
        ComponentDefinition component,
        string modelPath,
        IReadOnlyList<string> texturePaths,
        bool hasSkin) => CreatePlans(rootPath, gender, component, modelPath, texturePaths, hasSkin)[0];

    public static IReadOnlyList<ClothingImportPlan> CreatePlans(
        string rootPath,
        Gender gender,
        ComponentDefinition component,
        string modelPath,
        IReadOnlyList<string> texturePaths,
        bool hasSkin)
    {
        if (!File.Exists(modelPath) || !new[] { ".ydd", ".ydr" }.Contains(Path.GetExtension(modelPath), StringComparer.OrdinalIgnoreCase))
        {
            throw new FileNotFoundException("Select a valid .ydd or .ydr model.", modelPath);
        }
        if (texturePaths.Count < 1 || texturePaths.Any(path => !File.Exists(path) || !Path.GetExtension(path).Equals(".ytd", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Select one or more valid .ytd texture files.");
        }
        if (component.IsProp)
        {
            return CreatePropPlans(rootPath, gender, component, modelPath, texturePaths);
        }
        IReadOnlyList<TextureLayout> textureLayout = CreateTextureLayout(texturePaths, hasSkin);

        string fullRoot = Path.GetFullPath(rootPath);
        var packData = new List<(int Pack, string Collection, string YmtPath, PedFile Ped, int Count)>();
        for (int pack = 1; pack <= RomanPacks.Length; pack++)
        {
            string collection = GetCollectionName(gender, pack);
            string ymtPath = Path.Combine(fullRoot, $"clothing_addon_{pack}", "stream", collection + ".ymt");
            if (!File.Exists(ymtPath))
            {
                continue;
            }

            PedFile ped = LoadPedFile(ymtPath);
            int count = GetDrawables(ped, component.Slot)?.Length ?? 0;
            packData.Add((pack, collection, ymtPath, ped, count));
        }

        if (packData.Count == 0)
        {
            throw new InvalidOperationException($"No {gender.ToString().ToLowerInvariant()} clothing addon YMT files were found.");
        }

        int lastUsedPack = packData.Where(item => item.Count > 0).Select(item => item.Pack).DefaultIfEmpty(packData[0].Pack).Max();
        var targets = packData
            .Select(item => (Pack: item, Vacant: FindVacantSlot(item.YmtPath, item.Ped, component)))
            .Where(item => item.Vacant >= 0 || (item.Pack.Pack >= lastUsedPack &&
                item.Pack.Count < GetDrawableLimit(item.Pack.Pack, component)))
            .OrderBy(item => item.Vacant < 0)
            .ToArray();
        if (targets.Length == 0)
        {
            throw new InvalidOperationException(
                $"{gender} {component.Code.ToUpperInvariant()} has no available slots in the addon packs. " +
                "A new clothing_addon pack/YMT is required; it was not created automatically because it consumes another game YMT slot.");
        }

        var plans = new List<ClothingImportPlan>();
        foreach (var (target, vacant) in targets)
        {
            int relativeIndex = vacant >= 0 ? vacant : target.Count;
            string drawableSuffix = hasSkin ? "r" : "u";
            string modelBaseName = $"{component.Code}_{relativeIndex:000}_{drawableSuffix}";
            string modelFileName = $"{target.Collection}^{modelBaseName}.ydd";
            var textureFileNames = new List<string>();
            foreach (TextureLayout texture in textureLayout)
            {
                string textureName = $"{component.Code}_diff_{relativeIndex:000}_{texture.Variant}_{texture.Suffix}";
                textureFileNames.Add($"{target.Collection}^{textureName}.ytd");
            }

            string targetDirectory = Path.Combine(
                fullRoot,
                $"clothing_addon_{target.Pack}",
                "stream",
                target.Collection,
                component.Code);
            int priorCount = packData.Where(item => item.Pack < target.Pack).Sum(item => item.Count);
            int globalIndex = component.DefaultOffset(gender) + priorCount + relativeIndex;

            plans.Add(new ClothingImportPlan(
                fullRoot,
                gender,
                component,
                Path.GetFullPath(modelPath),
                textureLayout.Select(texture => texture.Path).ToArray(),
                hasSkin,
                target.Pack,
                relativeIndex,
                globalIndex,
                target.Count,
                target.Collection,
                target.YmtPath,
                targetDirectory,
                modelFileName,
                textureFileNames,
                target.Ped));
        }
        return plans;
    }

    private static IReadOnlyList<ClothingImportPlan> CreatePropPlans(
        string rootPath,
        Gender gender,
        ComponentDefinition component,
        string modelPath,
        IReadOnlyList<string> texturePaths)
    {
        string fullRoot = Path.GetFullPath(rootPath);
        if (texturePaths.Count > 26)
        {
            throw new InvalidOperationException("A prop can have at most 26 textures.");
        }
        var packData = new List<(int Pack, string Collection, string YmtPath, PedFile Ped, int Count, int Total)>();
        for (int pack = 1; pack <= RomanPacks.Length; pack++)
        {
            string collection = GetCollectionName(gender, pack);
            string ymtPath = Path.Combine(fullRoot, $"clothing_addon_{pack}", "stream", collection + ".ymt");
            if (!File.Exists(ymtPath)) continue;
            PedFile ped = LoadPedFile(ymtPath);
            MCPedPropMetaData[] props = ped.VariationInfo?.PropInfo?.PropMetaData ?? [];
            packData.Add((pack, collection, ymtPath, ped,
                props.Count(item => item.Data.anchorId == component.Slot), props.Length));
        }
        if (packData.Count == 0)
        {
            throw new InvalidOperationException($"No {gender.ToString().ToLowerInvariant()} clothing addon YMT files were found.");
        }

        int lastUsedPack = packData.Where(item => item.Count > 0).Select(item => item.Pack).DefaultIfEmpty(packData[0].Pack).Max();
        var targets = packData
            .Select(item => (Pack: item, Vacant: FindVacantSlot(item.YmtPath, item.Ped, component)))
            .Where(item => item.Vacant >= 0 ||
                (item.Pack.Pack >= lastUsedPack && item.Pack.Count < GetDrawableLimit(item.Pack.Pack, component) && item.Pack.Total < byte.MaxValue))
            .OrderBy(item => item.Vacant < 0).ToArray();
        if (targets.Length == 0)
        {
            throw new InvalidOperationException($"{gender} {component.Code.ToUpperInvariant()} has no available prop slots in the addon YMT files.");
        }

        CPedPropMetaData template = packData.SelectMany(item => item.Ped.VariationInfo?.PropInfo?.PropMetaData ?? [])
            .Where(item => item.Data.anchorId == component.Slot)
            .Select(item => item.Data)
            .LastOrDefault();
        if (template.audioId.Hash == 0) template.audioId = JenkHash.GenHash("none");
        string[] sourceTextures = texturePaths.Select(Path.GetFullPath).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        var plans = new List<ClothingImportPlan>();
        foreach (var (target, vacant) in targets)
        {
            int relativeIndex = vacant >= 0 ? vacant : target.Count;
            string propCollection = target.Collection.Replace("_01_mp_", "_01_p_mp_", StringComparison.Ordinal);
            string modelFileName = $"{propCollection}^{component.Code}_{relativeIndex:000}.ydd";
            string[] textureFileNames = sourceTextures.Select((_, index) =>
                $"{propCollection}^{component.Code}_diff_{relativeIndex:000}_{(char)('a' + index)}.ytd").ToArray();
            string targetDirectory = Path.Combine(fullRoot, $"clothing_addon_{target.Pack}", "stream", propCollection, component.Code);
            int priorCount = packData.Where(item => item.Pack < target.Pack).Sum(item => item.Count);
            plans.Add(new ClothingImportPlan(
                fullRoot, gender, component, Path.GetFullPath(modelPath), sourceTextures, false,
                target.Pack, relativeIndex, component.DefaultOffset(gender) + priorCount + relativeIndex,
                target.Count, target.Collection, target.YmtPath, targetDirectory, modelFileName,
                textureFileNames, target.Ped, PropTemplate: template));
        }
        return plans;
    }

    public static IReadOnlyList<ClothingImportPlan> CreateDuplicatePlans(
        string rootPath,
        ClothingEntry source,
        ComponentDefinition targetComponent)
    {
        if (source.Component.IsProp || targetComponent.IsProp)
        {
            throw new NotSupportedException("Only clothing components can be duplicated.");
        }
        if (source.Component.Code.Equals(targetComponent.Code, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Choose a different destination category.");
        }

        string sourceYmt = Path.Combine(
            Path.GetFullPath(rootPath),
            $"clothing_addon_{source.Pack}",
            "stream",
            GetCollectionName(source.Gender, source.Pack) + ".ymt");
        PedFile sourcePed = LoadPedFile(sourceYmt);
        MCPVDrawblData sourceDrawable = GetDrawables(sourcePed, source.Component.Slot)?
            .ElementAtOrDefault(source.RelativeIndex)
            ?? throw new InvalidDataException("The source model has no matching YMT drawable entry.");
        if (sourceDrawable.NumAlternatives != 0)
        {
            throw new NotSupportedException("Models with alternate drawables cannot be duplicated automatically.");
        }
        if (sourceDrawable.Data.clothData.ownsCloth != 0)
        {
            throw new NotSupportedException("Cloth-simulated models require their companion cloth assets and cannot be duplicated automatically.");
        }

        string collection = GetCollectionName(source.Gender, source.Pack);
        string texturePrefix = $"{collection}^{source.Component.Code}_diff_{source.RelativeIndex:000}_";
        string sourceDirectory = Path.GetDirectoryName(source.FilePath)!;
        string[] texturePaths = Directory.EnumerateFiles(sourceDirectory, "*.ytd")
            .Where(path => Path.GetFileName(path).StartsWith(texturePrefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (texturePaths.Length == 0 || texturePaths.Length != (sourceDrawable.TexData?.Length ?? 0))
        {
            throw new InvalidDataException(
                $"The source YMT expects {sourceDrawable.TexData?.Length ?? 0} texture(s), but {texturePaths.Length} matching YTD file(s) were found.");
        }

        bool hasSkin = ((sourceDrawable.Data.propMask >> 4) & 3) == 1 ||
            Path.GetFileNameWithoutExtension(source.FilePath).EndsWith("_r", StringComparison.OrdinalIgnoreCase);
        MCComponentInfo? componentInfo = sourcePed.VariationInfo?.CompInfos?.FirstOrDefault(info =>
            info.Data.pedXml_compIdx == source.Component.Slot &&
            info.Data.pedXml_drawblIdx == source.RelativeIndex);

        return CreatePlans(rootPath, source.Gender, targetComponent, source.FilePath, texturePaths, hasSkin)
            .Select(plan => plan with
            {
                DrawableTemplate = sourceDrawable,
                ComponentInfoTemplate = componentInfo,
                CopyRawAssets = true
            })
            .ToArray();
    }

    public static IReadOnlyList<string> Import(ClothingImportPlan plan)
    {
        string modelAssetName = GetAssetName(plan.ModelFileName);
        string[] textureAssetNames = plan.TextureFileNames.Select(GetAssetName).ToArray();
        byte[] modelBytes = plan.CopyRawAssets || plan.Component.IsProp
            ? BuildDuplicateModel(plan.ModelPath, plan.Component, modelAssetName, textureAssetNames[0])
            : BuildModel(plan);
        byte[][] textureBytes = plan.TexturePaths
            .Select((path, index) => plan.CopyRawAssets || plan.Component.IsProp
                ? BuildDuplicateTexture(path, textureAssetNames[index], plan.OptimizeTextures, out _)
                : plan.OptimizeTextures ? BuildDuplicateTexture(path, null, true, out _) : BuildTexture(path))
            .ToArray();
        string collectionDirectory = Path.Combine(Path.GetDirectoryName(plan.YmtPath)!, plan.CollectionName);
        byte[] ymtBytes = plan.ReusesSlot
            ? (plan.Component.IsProp
                ? UpdatePropSlot(plan.PedFile, plan.Component.Slot, plan.PackDrawableIndex, plan.TexturePaths.Count)
                : ReplaceComponentDrawable(plan.PedFile, plan.CollectionName, collectionDirectory, plan.Component.Slot,
                    plan.PackDrawableIndex, plan.HasSkin, plan.TexturePaths, plan.DrawableTemplate, plan.ComponentInfoTemplate))
            : plan.Component.IsProp
            ? AppendPropDrawable(plan.PedFile, plan.CollectionName, Path.Combine(Path.GetDirectoryName(plan.YmtPath)!, plan.CollectionName),
                plan.Component.Slot, plan.PackDrawableIndex, plan.TexturePaths.Count, plan.PropTemplate ?? new CPedPropMetaData())
            : AppendComponentDrawable(
                plan.PedFile,
                plan.CollectionName,
                Path.Combine(Path.GetDirectoryName(plan.YmtPath)!, plan.CollectionName),
                plan.Component.Slot,
                plan.HasSkin,
                plan.TexturePaths,
                plan.DrawableTemplate,
                plan.ComponentInfoTemplate);
        if (plan.ReusesSlot)
            ValidateSlotUpdate(plan.PedFile, ymtBytes, plan.Component, plan.PackDrawableIndex, plan.TexturePaths.Count);
        else
            ValidateAppendPreservesExisting(plan.PedFile, ymtBytes, plan);
        (string Path, byte[] Bytes)? creatureMetadata = plan.Component.Code.Equals("feet", StringComparison.OrdinalIgnoreCase)
            ? BuildCreatureMetadata(plan.RootPath, plan.Gender, plan.Pack, plan.YmtPath, replacementYmt: ymtBytes)
            : null;

        string modelTarget = Path.Combine(plan.TargetDirectory, plan.ModelFileName);
        string[] textureTargets = plan.TextureFileNames.Select(name => Path.Combine(plan.TargetDirectory, name)).ToArray();
        string[] allTargets = [modelTarget, .. textureTargets];
        if (MetaXml.GetXml(LoadPedFile(plan.YmtPath).Meta) != MetaXml.GetXml(plan.PedFile.Meta))
            throw new IOException("The YMT changed after choosing an import slot. Select the import target again.");
        string? collision = FindSlotFiles(plan.YmtPath, plan.Component, plan.PackDrawableIndex).FirstOrDefault()
            ?? allTargets.FirstOrDefault(File.Exists);
        if (collision != null)
        {
            throw new IOException("Import target already exists: " + collision);
        }

        Directory.CreateDirectory(plan.TargetDirectory);
        using var backup = new ClothingBackup(plan.RootPath, needsRollback: true);
        backup.Save(plan.YmtPath);
        if (creatureMetadata is { } originalCreature) backup.Save(originalCreature.Path);

        var written = new List<string>();
        string temporaryYmt = plan.YmtPath + ".blrp-importing";
        string? temporaryCreature = creatureMetadata?.Path + ".blrp-importing";
        try
        {
            File.WriteAllBytes(modelTarget, modelBytes);
            written.Add(modelTarget);
            for (int index = 0; index < textureTargets.Length; index++)
            {
                File.WriteAllBytes(textureTargets[index], textureBytes[index]);
                written.Add(textureTargets[index]);
            }

            File.WriteAllBytes(temporaryYmt, ymtBytes);
            if (creatureMetadata is { } creature)
            {
                File.WriteAllBytes(temporaryCreature!, creature.Bytes);
            }
            File.Move(temporaryYmt, plan.YmtPath, true);
            written.Add(plan.YmtPath);
            if (creatureMetadata is { } updatedCreature)
            {
                File.Move(temporaryCreature!, updatedCreature.Path, true);
                written.Add(updatedCreature.Path);
            }
            return written;
        }
        catch
        {
            if (File.Exists(temporaryYmt)) File.Delete(temporaryYmt);
            if (temporaryCreature != null && File.Exists(temporaryCreature)) File.Delete(temporaryCreature);
            foreach (string path in written.Where(path =>
                         !path.Equals(plan.YmtPath, StringComparison.OrdinalIgnoreCase) &&
                         (creatureMetadata == null || !path.Equals(creatureMetadata.Value.Path, StringComparison.OrdinalIgnoreCase))))
            {
                if (File.Exists(path)) File.Delete(path);
            }
            if (written.Contains(plan.YmtPath, StringComparer.OrdinalIgnoreCase))
            {
                backup.Restore(plan.YmtPath);
            }
            if (creatureMetadata is { } failedCreature && written.Contains(failedCreature.Path, StringComparer.OrdinalIgnoreCase))
            {
                backup.Restore(failedCreature.Path);
            }
            throw;
        }
    }

    private static int FindVacantSlot(string ymtPath, PedFile ped, ComponentDefinition component)
    {
        IEnumerable<int> vacant = component.IsProp
            ? (ped.VariationInfo?.PropInfo?.PropMetaData ?? [])
                .Where(item => item.Data.anchorId == component.Slot && (item.TexData?.Length ?? 0) == 0)
                .Select(item => (int)item.Data.propId).Order()
            : (GetDrawables(ped, component.Slot) ?? [])
                .Select((item, index) => (item, index))
                .Where(item => (item.item.TexData?.Length ?? 0) == 0)
                .Select(item => item.index);
        return vacant.FirstOrDefault(index => !FindSlotFiles(ymtPath, component, index).Any(), -1);
    }

    private static IEnumerable<string> FindSlotFiles(string ymtPath, ComponentDefinition component, int index)
    {
        string collection = Path.GetFileNameWithoutExtension(ymtPath);
        if (component.IsProp) collection = collection.Replace("_01_mp_", "_01_p_mp_", StringComparison.Ordinal);
        string prefix = $"{collection}^{component.Code}";
        string model = $"{prefix}_{index:000}";
        string texture = $"{prefix}_diff_{index:000}_";
        string stream = Path.GetDirectoryName(ymtPath)!;
        return ClothingCatalog.EnumerateStreamFiles(stream, $"{prefix}_*").Where(path =>
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".ydd" or ".yld" => stem.Equals(model, StringComparison.OrdinalIgnoreCase) ||
                    stem.Equals(model + "_u", StringComparison.OrdinalIgnoreCase) ||
                    stem.Equals(model + "_r", StringComparison.OrdinalIgnoreCase),
                ".ytd" => stem.StartsWith(texture, StringComparison.OrdinalIgnoreCase),
                _ => false
            };
        });
    }

    public static string? DeleteClothing(string rootPath, ClothingEntry target)
    {
        string ymtPath = GetYmtPath(rootPath, target);
        string[] assets = FindSlotFiles(ymtPath, target.Component, target.RelativeIndex).ToArray();
        string[] models = assets.Where(path => Path.GetExtension(path).Equals(".ydd", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (models.Length > 1 || (models.Length == 1 && !models[0].Equals(target.FilePath, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The streamed model for this slot is ambiguous or has moved. Rescan the EUP folder before deleting.");

        PedFile before = LoadPedFile(ymtPath);
        string collection = Path.GetFileNameWithoutExtension(ymtPath);
        byte[] bytes = target.Component.IsProp
            ? UpdatePropSlot(before, target.Component.Slot, target.RelativeIndex, 0)
            : ReplaceComponentDrawable(before, collection, Path.Combine(Path.GetDirectoryName(ymtPath)!, collection),
                target.Component.Slot, target.RelativeIndex, false, []);
        ValidateSlotUpdate(before, bytes, target.Component, target.RelativeIndex, 0);

        var updates = new Dictionary<string, byte[]> { [ymtPath] = bytes };
        if (target.Component.Code == "feet" || GetYmtSettings(rootPath, target).HairScale != 0)
        {
            var creature = BuildCreatureMetadata(rootPath, target.Gender, target.Pack, ymtPath, replacementYmt: bytes);
            updates.Add(creature.Path, creature.Bytes);
        }

        using var backup = new ClothingBackup(rootPath, needsRollback: true);
        foreach (string path in assets.Concat(updates.Keys))
            backup.Save(path, Path.GetRelativePath(rootPath, path));

        var changed = new List<string>();
        string temporary = "." + Guid.NewGuid().ToString("N") + ".blrp-deleting";
        try
        {
            foreach (var update in updates) File.WriteAllBytes(update.Key + temporary, update.Value);
            foreach (string path in assets)
            {
                File.Delete(path);
                changed.Add(path);
            }
            foreach (string path in updates.Keys)
            {
                File.Move(path + temporary, path, true);
                changed.Add(path);
            }
        }
        catch
        {
            foreach (string path in changed) backup.Restore(path);
            throw;
        }
        finally
        {
            foreach (string path in updates.Keys) File.Delete(path + temporary);
        }
        return backup.RetainedDirectory;
    }

    private static byte[] UpdatePropSlot(PedFile ped, int anchorId, int propId, int textureCount)
    {
        XmlDocument document = new();
        document.LoadXml(MetaXml.GetXml(ped.Meta));
        XmlNode prop = FindPropXml(document, anchorId, propId)
            ?? throw new InvalidDataException("The selected prop has no matching YMT entry.");
        if (textureCount == 0)
        {
            prop.SelectSingleNode("audioId")!.InnerText = "none";
            prop.SelectSingleNode("expressionMods")!.InnerText = "0 0 0 0 0";
            prop.SelectSingleNode("renderFlags")!.InnerText = "";
            foreach (string name in new[] { "propFlags", "flags", "stickyness" })
                ((XmlElement)prop.SelectSingleNode(name)!).SetAttribute("value", "0");
        }

        var textures = (XmlElement)prop.SelectSingleNode("texData")!;
        textures.RemoveAll();
        textures.SetAttribute("itemType", "CPedPropTexData");
        for (int index = 0; index < textureCount; index++)
        {
            XmlElement item = document.CreateElement("Item");
            item.InnerXml = $"<inclusions>0</inclusions><exclusions>0</exclusions><texId value=\"{index}\" /><distribution value=\"255\" />";
            textures.AppendChild(item);
        }

        string anchorName = ((eAnchorPoints)anchorId).ToString();
        XmlNode counts = document.SelectSingleNode($"/CPedVariationInfo/propInfo/aAnchors/Item[anchor='{anchorName}']/props")
            ?? throw new InvalidDataException("The selected prop has no matching YMT anchor.");
        string[] values = counts.InnerText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (propId >= values.Length) throw new InvalidDataException("The prop's YMT anchor is missing the selected index.");
        values[propId] = textureCount.ToString();
        counts.InnerText = string.Join(' ', values);
        return XmlMeta.GetRSCData(document);
    }

    private static void ValidateSlotUpdate(PedFile before, byte[] bytes, ComponentDefinition component, int index, int textureCount)
    {
        PedFile after = RpfFile.GetResourceFile<PedFile>(bytes)
            ?? throw new InvalidDataException("The updated YMT could not be read back.");
        if (component.IsProp)
        {
            MCPedPropMetaData[] props = after.VariationInfo?.PropInfo?.PropMetaData ?? [];
            MCPedPropMetaData? prop = props.SingleOrDefault(item => item.Data.anchorId == component.Slot && item.Data.propId == index);
            byte[]? anchor = after.VariationInfo?.PropInfo?.Anchors?
                .SingleOrDefault(item => (int)item.Data.anchor == component.Slot)?.Props;
            if (prop != null && (prop.TexData?.Length ?? 0) == textureCount &&
                anchor != null && index < anchor.Length && anchor[index] == textureCount &&
                ComponentMetadataXml(before) == ComponentMetadataXml(after) &&
                PropMetadataXml(before, component.Slot, index, includeAnchors: false) ==
                PropMetadataXml(after, component.Slot, index, includeAnchors: false)) return;
        }
        else
        {
            MCPVDrawblData[]? drawables = GetDrawables(after, component.Slot);
            if (drawables != null && drawables.Length == GetDrawables(before, component.Slot)?.Length &&
                index < drawables.Length && (drawables[index].TexData?.Length ?? 0) == textureCount) return;
        }
        throw new InvalidDataException("The updated YMT did not preserve the expected clothing slot layout.");
    }

    public static string? ReplaceClothing(
        string rootPath,
        ClothingEntry target,
        string sourceModelPath,
        IReadOnlyList<string> sourceTexturePaths,
        bool hasSkin,
        bool optimizeTextures = false)
    {
        if (target.Component.IsProp)
        {
            throw new NotSupportedException("Component models are supported; prop replacement is not available yet.");
        }
        string fullRoot = Path.GetFullPath(rootPath);
        string targetPath = Path.GetFullPath(target.FilePath);
        string sourcePath = Path.GetFullPath(sourceModelPath);
        string relativeTarget = Path.GetRelativePath(fullRoot, targetPath);
        if (Path.IsPathRooted(relativeTarget) || relativeTarget == ".." || relativeTarget.StartsWith(".." + Path.DirectorySeparatorChar))
        {
            throw new InvalidOperationException("The selected target is outside the EUP directory.");
        }
        if (!File.Exists(targetPath))
        {
            throw new FileNotFoundException("The drawable being replaced was not found.", targetPath);
        }
        if (!File.Exists(sourcePath) || !new[] { ".ydd", ".ydr" }.Contains(Path.GetExtension(sourcePath), StringComparer.OrdinalIgnoreCase))
        {
            throw new FileNotFoundException("Select a valid replacement .ydd or .ydr model.", sourcePath);
        }
        if (targetPath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The replacement model is already the selected drawable.");
        }
        if (sourceTexturePaths.Count < 1 || sourceTexturePaths.Any(path =>
                !File.Exists(path) || !Path.GetExtension(path).Equals(".ytd", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Select one or more valid replacement .ytd texture files.");
        }

        IReadOnlyList<TextureLayout> textureLayout = CreateTextureLayout(sourceTexturePaths, hasSkin);
        string collection = GetCollectionName(target.Gender, target.Pack);
        string ymtPath = Path.Combine(fullRoot, $"clothing_addon_{target.Pack}", "stream", collection + ".ymt");
        if (!File.Exists(ymtPath))
        {
            throw new FileNotFoundException("The YMT for the selected drawable was not found.", ymtPath);
        }
        PedFile ped = LoadPedFile(ymtPath);
        _ = GetDrawables(ped, target.Component.Slot)?.ElementAtOrDefault(target.RelativeIndex)
            ?? throw new InvalidDataException("The selected model has no matching YMT drawable entry.");

        string targetDirectory = Path.GetDirectoryName(targetPath)!;
        string texturePrefix = $"{target.Component.Code}_diff_{target.RelativeIndex:000}_";
        string[] oldTexturePaths = Directory.EnumerateFiles(targetDirectory, "*.ytd")
            .Where(path => GetAssetName(path).StartsWith(texturePrefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string[] textureAssetNames = textureLayout
            .Select(texture => $"{target.Component.Code}_diff_{target.RelativeIndex:000}_{texture.Variant}_{texture.Suffix}")
            .ToArray();
        string[] textureTargets = textureAssetNames
            .Select(name => Path.Combine(targetDirectory, $"{collection}^{name}.ytd"))
            .ToArray();
        byte[] modelBytes = BuildDuplicateModel(sourcePath, target.Component, GetAssetName(targetPath), textureAssetNames[0]);
        byte[][] textureBytes = textureLayout
            .Select((texture, index) => BuildDuplicateTexture(texture.Path, textureAssetNames[index], optimizeTextures, out _))
            .ToArray();
        byte[] ymtBytes = ReplaceComponentDrawable(
            ped,
            collection,
            Path.Combine(Path.GetDirectoryName(ymtPath)!, collection),
            target.Component.Slot,
            target.RelativeIndex,
            hasSkin,
            textureLayout.Select(texture => texture.Path).ToArray());

        using var backup = new ClothingBackup(fullRoot, needsRollback: true);
        string[] oldPaths = [targetPath, ymtPath, .. oldTexturePaths];
        foreach (string oldPath in oldPaths) backup.Save(oldPath);

        string temporaryModel = targetPath + ".blrp-replacing";
        string temporaryYmt = ymtPath + ".blrp-replacing";
        string[] temporaryTextures = textureTargets.Select(path => path + ".blrp-replacing").ToArray();
        try
        {
            File.WriteAllBytes(temporaryModel, modelBytes);
            File.WriteAllBytes(temporaryYmt, ymtBytes);
            for (int index = 0; index < temporaryTextures.Length; index++)
            {
                File.WriteAllBytes(temporaryTextures[index], textureBytes[index]);
            }

            File.Move(temporaryModel, targetPath, true);
            for (int index = 0; index < temporaryTextures.Length; index++)
            {
                File.Move(temporaryTextures[index], textureTargets[index], true);
            }
            File.Move(temporaryYmt, ymtPath, true);
            foreach (string obsoleteTexture in oldTexturePaths.Except(textureTargets, StringComparer.OrdinalIgnoreCase))
            {
                File.Delete(obsoleteTexture);
            }
            return backup.RetainedDirectory;
        }
        catch
        {
            foreach (string temporaryPath in new[] { temporaryModel, temporaryYmt }.Concat(temporaryTextures))
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            foreach (string oldPath in oldPaths) backup.Restore(oldPath);
            foreach (string newTexture in textureTargets.Except(oldTexturePaths, StringComparer.OrdinalIgnoreCase))
            {
                if (File.Exists(newTexture)) File.Delete(newTexture);
            }
            throw;
        }
    }

    public static ShoeSettings GetShoeSettings(string rootPath, ClothingEntry target)
    {
        if (!target.Component.Code.Equals("feet", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Heel height is only available for the FEET component.");
        }
        YmtSettings settings = GetYmtSettings(rootPath, target);
        return new ShoeSettings(settings.HeelHeight, settings.Audio);
    }

    public static IReadOnlyList<string> GetAudioOptions(ComponentDefinition component) => component.IsProp
        ? ["none"]
        : component.Code switch
        {
            "berd" => ["none", "cloth_scuba"],
            "uppr" =>
            [
                "none", "cloth_default", "cloth_upper_bare", "cloth_upper_sweater", "cloth_upper_shirt_tee",
                "cloth_upper_shirt_cotton_lite", "cloth_upper_shirt_cotton_heavy", "cloth_upper_jacket_cotton",
                "cloth_upper_jacket_puffy", "cloth_upper_jacket_leather", "cloth_upper_jacket_suit",
                "cloth_upper_bikini_top", "cloth_upper_spacesuit", "cloth_upper_alien",
                "cloth_upper_coat_scientist", "cloth_upper_cop_vest_helmet"
            ],
            "lowr" =>
            [
                "none", "cloth_default", "cloth_lower_cotton", "cloth_lower_leather", "cloth_lower_shorts",
                "cloth_lower_pants_leather", "cloth_lower_pants_denim", "cloth_lower_pants_suit",
                "cloth_lower_pants_tight", "cloth_lower_skirt_short", "cloth_lower_skirt_long",
                "cloth_lower_waterproof", "cloth_lower_bare", "cloth_lower_ballistic_armour",
                "cloth_lower_extreme", "cloth_lower_swat", "cloth_lower_fireman", "cloth_lower_fireman_lower"
            ],
            "hand" => ["none", "cloth_rappel_parachute", "cloth_heavy_bag"],
            "feet" => ShoeSounds,
            "accs" =>
            [
                "none", "cloth_default", "cloth_upper_shirt_tee", "cloth_upper_cotton",
                "cloth_upper_shirt_cotton_lite", "cloth_upper_jacket_puffy", "cloth_upper_jacket_suit",
                "cloth_upper_ballistic_armour", "cloth_upper_bikini_top", "cloth_upper_cop_vest",
                "cloth_scuba", "cloth_cop_belt", "cloth_gas_mask"
            ],
            "task" => ["none", "cloth_ballistic", "cloth_backpack", "cloth_tool_belt"],
            "jbib" =>
            [
                "none", "cloth_default", "cloth_upper_bare", "cloth_upper_leather", "cloth_upper_sweater",
                "cloth_upper_cotton", "cloth_upper_shirt_tee", "cloth_upper_shirt_cotton_lite",
                "cloth_upper_shirt_cotton_heavy", "cloth_upper_shirt_leather", "cloth_upper_jacket_cotton",
                "cloth_upper_jacket_puffy", "cloth_upper_jacket_leather", "cloth_upper_jacket_suit",
                "cloth_upper_bikini_top", "cloth_upper_waterproof", "cloth_upper_ballistic_armour",
                "cloth_upper_spacesuit", "cloth_upper_swat", "cloth_upper_fireman", "cloth_upper_kifflom",
                "cloth_upper_alien"
            ],
            _ => ["none"]
        };

    public static IReadOnlyList<RegisteredClothingTexture> GetRegisteredTextures(string rootPath, ClothingEntry entry) =>
        GetRegisteredTextures(LoadPedFile(GetYmtPath(rootPath, entry)), entry);

    internal static IReadOnlyList<RegisteredClothingTexture> GetRegisteredTextures(PedFile ped, ClothingEntry entry)
    {
        string prefix = Path.GetFileName(entry.FilePath).Split('^')[0];
        string directory = Path.GetDirectoryName(entry.FilePath)!;
        RegisteredClothingTexture Variant(int index, string name) =>
            new(index, Path.Combine(directory, prefix + "^" + name + ".ytd"));
        if (entry.Component.IsProp)
        {
            MCPedPropMetaData prop = ped.VariationInfo?.PropInfo?.PropMetaData?.FirstOrDefault(item =>
                item.Data.anchorId == entry.Component.Slot && item.Data.propId == entry.RelativeIndex)
                ?? throw new InvalidDataException("The selected prop has no matching YMT entry.");
            return Enumerable.Range(0, prop.TexData?.Length ?? 0).Select(index =>
                Variant(index, $"{entry.Component.Code}_diff_{entry.RelativeIndex:000}_{(char)('a' + index)}")).ToArray();
        }
        MCPVDrawblData drawable = GetDrawables(ped, entry.Component.Slot)?.ElementAtOrDefault(entry.RelativeIndex)
            ?? throw new InvalidDataException("The selected component has no matching YMT drawable entry.");
        drawable.ComponentType = entry.Component.Slot;
        drawable.DrawableIndex = entry.RelativeIndex;
        return Enumerable.Range(0, drawable.TexData?.Length ?? 0)
            .Select(index => Variant(index, drawable.GetTextureName(index))).ToArray();
    }

    public static YmtSettings GetYmtSettings(string rootPath, ClothingEntry target)
    {
        PedFile ped = LoadPedFile(GetYmtPath(rootPath, target));
        if (target.Component.IsProp)
        {
            MCPedPropMetaData prop = ped.VariationInfo?.PropInfo?.PropMetaData?.FirstOrDefault(item =>
                item.Data.anchorId == target.Component.Slot && item.Data.propId == target.RelativeIndex)
                ?? throw new InvalidDataException("The selected prop has no matching YMT entry.");
            uint audioHash = prop.Data.audioId;
            return new YmtSettings(
                ResolveAudio(audioHash, target.Component),
                prop.Data.propFlags,
                GetPropRenderFlag(ped, target.Component.Slot, target.RelativeIndex),
                0,
                target.Component.Code == "p_head" ? GetPropHairScale(ped, target.Component.Slot, target.RelativeIndex) : 0);
        }

        _ = GetDrawables(ped, target.Component.Slot)?.ElementAtOrDefault(target.RelativeIndex)
            ?? throw new InvalidDataException("The selected component has no matching YMT drawable entry.");
        MCComponentInfo? info = ped.VariationInfo?.CompInfos?.FirstOrDefault(item =>
            item.Data.pedXml_compIdx == target.Component.Slot && item.Data.pedXml_drawblIdx == target.RelativeIndex);
        uint componentAudio = info?.Data.pedXml_audioID ?? 0;
        return new YmtSettings(
            ResolveAudio(componentAudio, target.Component),
            info?.Data.flags ?? 0,
            "PRF_ALPHA",
            target.Component.Code == "feet" ? info?.Data.pedXml_expressionMods.f4 ?? 0 : 0,
            0);
    }

    public static YmtSettingsUpdateResult SetYmtSettings(
        string rootPath,
        ClothingEntry target,
        YmtSettings settings)
    {
        if (!float.IsFinite(settings.HeelHeight) || settings.HeelHeight < 0 || settings.HeelHeight > 3)
            throw new ArgumentOutOfRangeException(nameof(settings), "Heel height must be between 0 and 3.");
        if (!float.IsFinite(settings.HairScale) || settings.HairScale < 0 || settings.HairScale > 1)
            throw new ArgumentOutOfRangeException(nameof(settings), "Hair scale must be between 0 and 1.");
        if (target.Component.IsProp && !PropRenderFlags.Contains(settings.RenderFlag, StringComparer.Ordinal))
            throw new ArgumentException("Select a valid prop render flag.", nameof(settings));

        string fullRoot = Path.GetFullPath(rootPath);
        string ymtPath = GetYmtPath(fullRoot, target);
        PedFile ped = LoadPedFile(ymtPath);
        uint audioHash = ParseAudio(settings.Audio);
        byte[] ymtBytes = target.Component.IsProp
            ? UpdatePropSettingsXml(ped, target.Component.Slot, target.RelativeIndex, audioHash, settings)
            : UpdateComponentSettings(
                ped,
                GetCollectionName(target.Gender, target.Pack),
                Path.Combine(Path.GetDirectoryName(ymtPath)!, GetCollectionName(target.Gender, target.Pack)),
                target.Component.Slot,
                target.RelativeIndex,
                target.Component.Code == "feet" ? settings.HeelHeight : null,
                audioHash,
                settings.Flags);

        (string Path, byte[] Bytes)? creatureMetadata = target.Component.Code switch
        {
            "feet" => BuildCreatureMetadata(fullRoot, target.Gender, target.Pack, ymtPath, replacementYmt: ymtBytes),
            "p_head" => BuildCreatureMetadata(fullRoot, target.Gender, target.Pack, ymtPath, target.RelativeIndex, settings.HairScale),
            _ => null
        };

        using var backup = new ClothingBackup(fullRoot, needsRollback: true);
        backup.Save(ymtPath);
        if (creatureMetadata is { } originalCreature) backup.Save(originalCreature.Path);

        string temporaryYmt = ymtPath + ".blrp-metadata";
        string? temporaryCreature = creatureMetadata?.Path + ".blrp-metadata";
        try
        {
            File.WriteAllBytes(temporaryYmt, ymtBytes);
            if (creatureMetadata is { } updatedCreature) File.WriteAllBytes(temporaryCreature!, updatedCreature.Bytes);
            File.Move(temporaryYmt, ymtPath, true);
            if (creatureMetadata is { } writtenCreature) File.Move(temporaryCreature!, writtenCreature.Path, true);
            return new YmtSettingsUpdateResult(backup.RetainedDirectory, creatureMetadata?.Path);
        }
        catch
        {
            if (File.Exists(temporaryYmt)) File.Delete(temporaryYmt);
            if (temporaryCreature != null && File.Exists(temporaryCreature)) File.Delete(temporaryCreature);
            backup.Restore(ymtPath);
            if (creatureMetadata is { } failedCreature) backup.Restore(failedCreature.Path);
            throw;
        }
    }

    public static ClothingMetadataUpdateResult SetShoeSettings(
        string rootPath,
        ClothingEntry target,
        float heelHeight,
        string shoeSound)
    {
        if (!target.Component.Code.Equals("feet", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Heel height is only available for the FEET component.");
        }
        if (!float.IsFinite(heelHeight) || heelHeight < 0 || heelHeight > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(heelHeight), "Heel height must be between 0 and 3.");
        }
        YmtSettings current = GetYmtSettings(rootPath, target);
        YmtSettingsUpdateResult result = SetYmtSettings(
            rootPath,
            target,
            current with { HeelHeight = heelHeight, Audio = shoeSound });
        return new ClothingMetadataUpdateResult(result.BackupDirectory, result.CreatureMetadataPath!);
    }

    public static ClothingMetadataUpdateResult RepairHeelMetadata(string rootPath, Gender gender, int pack)
    {
        string fullRoot = Path.GetFullPath(rootPath);
        (string creaturePath, byte[] creatureBytes) = BuildCreatureMetadata(fullRoot, gender, pack);
        using var backup = new ClothingBackup(fullRoot);
        backup.Save(creaturePath);

        string temporaryCreature = creaturePath + ".blrp-metadata";
        try
        {
            File.WriteAllBytes(temporaryCreature, creatureBytes);
            File.Move(temporaryCreature, creaturePath, true);
            return new ClothingMetadataUpdateResult(backup.RetainedDirectory, creaturePath);
        }
        catch
        {
            if (File.Exists(temporaryCreature)) File.Delete(temporaryCreature);
            throw;
        }
    }

    public static IReadOnlyList<ClothingTextureImportResult> ImportTextures(
        string rootPath,
        ClothingEntry target,
        IReadOnlyList<string> sourceTexturePaths,
        bool optimizeCompression = false)
    {
        YtdFile[] textures = sourceTexturePaths.Select(path => PrepareTexture(path, optimizeCompression)).ToArray();
        var results = new List<ClothingTextureImportResult>(sourceTexturePaths.Count);
        for (int index = 0; index < textures.Length; index++)
        {
            string sourceTexturePath = sourceTexturePaths[index];
            try
            {
                results.Add(ImportTexture(rootPath, target, sourceTexturePath, textures[index]));
            }
            catch (Exception exception)
            {
                throw new ClothingTextureBatchException(results, sourceTexturePath, sourceTexturePaths.Count, exception);
            }
        }
        return results;
    }

    private static ClothingTextureImportResult ImportTexture(
        string rootPath,
        ClothingEntry target,
        string sourceTexturePath,
        YtdFile texture)
    {
        string fullRoot = Path.GetFullPath(rootPath);
        string fullTargetModel = Path.GetFullPath(target.FilePath);
        if (!fullTargetModel.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The selected model is outside the active EUP directory.");
        }
        if (!File.Exists(fullTargetModel))
        {
            throw new FileNotFoundException("The target clothing or prop model was not found.", fullTargetModel);
        }
        if (!File.Exists(sourceTexturePath) || !Path.GetExtension(sourceTexturePath).Equals(".ytd", StringComparison.OrdinalIgnoreCase))
        {
            throw new FileNotFoundException("Select a valid .ytd texture file.", sourceTexturePath);
        }

        string collection = GetCollectionName(target.Gender, target.Pack);
        string ymtPath = Path.Combine(fullRoot, $"clothing_addon_{target.Pack}", "stream", collection + ".ymt");
        PedFile ped = LoadPedFile(ymtPath);
        MCPedPropMetaData? prop = target.Component.IsProp
            ? ped.VariationInfo?.PropInfo?.PropMetaData?.FirstOrDefault(item =>
                item.Data.anchorId == target.Component.Slot && item.Data.propId == target.RelativeIndex)
            : null;
        MCPVDrawblData? drawable = target.Component.IsProp
            ? null
            : GetDrawables(ped, target.Component.Slot)?.ElementAtOrDefault(target.RelativeIndex);
        if (prop == null && drawable == null)
        {
            throw new InvalidDataException("The target model has no matching YMT entry.");
        }
        int textureCount = target.Component.IsProp ? prop!.TexData?.Length ?? 0 : drawable!.TexData?.Length ?? 0;
        if (textureCount >= 26)
        {
            throw new InvalidOperationException("This drawable already has the maximum 26 textures.");
        }

        bool hasSkin = !target.Component.IsProp && (((drawable!.Data.propMask >> 4) & 3) == 1 ||
            Path.GetFileNameWithoutExtension(fullTargetModel).EndsWith("_r", StringComparison.OrdinalIgnoreCase));
        string suffix = target.Component.IsProp ? string.Empty : GetTextureSuffix(sourceTexturePath, hasSkin);
        char variant = (char)('a' + textureCount);
        string assetName = target.Component.IsProp
            ? $"{target.Component.Code}_diff_{target.RelativeIndex:000}_{variant}"
            : $"{target.Component.Code}_diff_{target.RelativeIndex:000}_{variant}_{suffix}";
        string assetCollection = target.Component.IsProp
            ? collection.Replace("_01_mp_", "_01_p_mp_", StringComparison.Ordinal)
            : collection;
        string fileName = $"{assetCollection}^{assetName}.ytd";
        string targetDirectory = Path.GetDirectoryName(fullTargetModel)!;
        string textureTarget = Path.Combine(targetDirectory, fileName);
        if (File.Exists(textureTarget))
        {
            throw new IOException("Import target already exists: " + textureTarget);
        }

        byte[] textureBytes = SaveTexture(texture, assetName, out TextureFormat format);
        string collectionDirectory = Path.Combine(Path.GetDirectoryName(ymtPath)!, collection);
        byte[] ymtBytes = target.Component.IsProp
            ? AppendPropTexture(ped, collection, collectionDirectory, target.Component.Slot, target.RelativeIndex)
            : AppendComponentTexture(ped, collection, collectionDirectory, target.Component.Slot, target.RelativeIndex, suffix);

        using var backup = new ClothingBackup(fullRoot);
        backup.Save(ymtPath);
        string temporaryYmt = ymtPath + ".blrp-importing";
        try
        {
            File.WriteAllBytes(textureTarget, textureBytes);
            File.WriteAllBytes(temporaryYmt, ymtBytes);
            File.Move(temporaryYmt, ymtPath, true);
            return new ClothingTextureImportResult(textureTarget, textureCount + 1, FormatName(format));
        }
        catch
        {
            if (File.Exists(textureTarget)) File.Delete(textureTarget);
            File.Delete(temporaryYmt);
            throw;
        }
    }

    public static IReadOnlyList<(string? Target, string Source)> SuggestTextureVariants(ClothingCatalog catalog,
        ClothingEntry item, IReadOnlyList<string> sources)
    {
        // Match the component and letter independently of the source drawable number.
        // Ambiguous and nonstandard names stay unassigned for manual mapping.
        var pattern = new Regex(@"^(?:[^\^]+\^)?" + Regex.Escape(item.Component.Code) +
            @"_diff_\d+_(?<variant>[a-z])(?:_[a-z]+)?\.ytd$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        string Variant(string path) => pattern.Match(Path.GetFileName(path)).Groups["variant"].Value;
        var installed = catalog.FindTextures(item).ToLookup(Variant, StringComparer.OrdinalIgnoreCase);
        var suggestions = new List<(string? Target, string Source)>();
        foreach (string source in sources.Order(StringComparer.OrdinalIgnoreCase))
        {
            string variant = Variant(source);
            string[] candidates = installed[variant].ToArray();
            string? target = variant.Length > 0 && candidates.Length == 1 ? candidates[0] : null;
            suggestions.Add((target, source));
        }
        return suggestions;
    }

    public static TextureReplacementPlan PrepareTextureReplacements(ClothingCatalog catalog, ClothingEntry item,
        IReadOnlyList<(string Target, string Source)> pairs, bool optimizeCompression, string? sourceModelPath = null)
    {
        if (pairs.Count == 0 || pairs.Select(pair => Path.GetFullPath(pair.Target)).Distinct(StringComparer.OrdinalIgnoreCase).Count() != pairs.Count)
            throw new InvalidDataException("Select a unique existing texture for each replacement.");
        byte[] model = File.ReadAllBytes(item.FilePath);
        TextureCompatibilityCheck compatibility = TextureCompatibility.Inspect(model, sourceModelPath);
        return new TextureReplacementPlan(item, model, pairs.Select(pair =>
            PrepareTextureReplacement(catalog, item, pair.Target, pair.Source, optimizeCompression, compatibility)).ToArray(), compatibility);
    }

    private static TextureReplacement PrepareTextureReplacement(ClothingCatalog catalog, ClothingEntry item, string targetPath,
        string sourcePath, bool optimizeCompression, TextureCompatibilityCheck compatibility)
    {
        string model = Path.GetFullPath(item.FilePath);
        string destination = Path.GetFullPath(targetPath);
        string source = Path.GetFullPath(sourcePath);
        string modelRelative = Path.GetRelativePath(catalog.RootPath, model);
        if (Path.IsPathRooted(modelRelative) || modelRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            !File.Exists(model) || !catalog.FindTextures(item).Contains(destination, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected texture is no longer an existing variant of this item in the scanned workspace.");
        if (!Path.GetExtension(source).Equals(".ytd", StringComparison.OrdinalIgnoreCase) || !File.Exists(source))
            throw new InvalidDataException("Choose an existing .ytd file for the replacement.");
        if (source.Equals(destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a separate edited YTD, not the texture already in the clothing slot.");

        byte[] original = File.ReadAllBytes(destination);
        TextureDictionary oldDictionary = LoadYtd(destination, original).TextureDict ??
            throw new InvalidDataException("The existing variant has no readable texture dictionary.");
        if (oldDictionary.Textures?.data_items is not [var oldTexture] ||
            oldDictionary.TextureNameHashes?.data_items is not [var oldHash] ||
            string.IsNullOrWhiteSpace(oldTexture.Name) || (oldHash != JenkHash.GenHash(oldTexture.Name.ToLowerInvariant()) && compatibility.Installed.SingleExternal == null))
            throw new InvalidDataException("The existing variant does not have one standard named texture. It was not changed.");

        YtdFile incoming = PrepareTexture(source, optimizeCompression);
        Texture newTexture = incoming.TextureDict.Textures.data_items[0];
        if (newTexture.Width == 0 || newTexture.Height == 0 || newTexture.Data?.FullData is not { Length: > 0 })
            throw new InvalidDataException("The incoming YTD does not contain usable texture data.");
        TextureNameCheck nameCheck = TextureCompatibility.CheckName(compatibility, oldDictionary, incoming.TextureDict);
        uint expectedHash = JenkHash.GenHash(nameCheck.PreparedName.ToLowerInvariant());
        byte[] replacement = SaveTexture(incoming, nameCheck.PreparedName, out TextureFormat format);
        TextureDictionary verified = LoadYtd(source, replacement).TextureDict;
        if (verified.Textures?.data_items is not [var savedTexture] ||
            verified.TextureNameHashes?.data_items is not [var savedHash] || savedHash != expectedHash || verified.Lookup(expectedHash) == null ||
            savedTexture.Name != nameCheck.PreparedName || savedTexture.Format != format ||
            savedTexture.Width != newTexture.Width || savedTexture.Height != newTexture.Height ||
            savedTexture.Data?.FullData is not { Length: > 0 })
            throw new InvalidDataException("The replacement YTD could not be verified with the prepared internal texture name.");

        return new TextureReplacement(source, destination, original, replacement, nameCheck, MissingMipmaps(savedTexture));
    }

    public static string ApplyTextureReplacements(ClothingCatalog catalog, TextureReplacementPlan plan)
    {
        if (!plan.Model.AsSpan().SequenceEqual(File.ReadAllBytes(plan.Item.FilePath)))
            throw new IOException("The model changed during review. Prepare the replacements again.");
        void VerifyCurrent(TextureReplacement texture)
        {
            if (!texture.Original.AsSpan().SequenceEqual(File.ReadAllBytes(texture.TargetPath)))
                throw new IOException($"{Path.GetFileName(texture.TargetPath)} changed during review. Prepare the replacements again.");
        }
        foreach (TextureReplacement texture in plan.Textures) VerifyCurrent(texture);

        // Texture replacement always retains recovery copies, even if optional backups are off.
        using var backup = new ClothingBackup(catalog.RootPath, needsRollback: true, forceKeep: true);
        string[] temporaryFiles = plan.Textures.Select(texture => texture.TargetPath + "." + Guid.NewGuid().ToString("N") + ".blrp-replacing").ToArray();
        int applied = 0;
        try
        {
            for (int index = 0; index < plan.Textures.Count; index++)
                File.WriteAllBytes(temporaryFiles[index], plan.Textures[index].Replacement);
            foreach (TextureReplacement texture in plan.Textures)
            {
                VerifyCurrent(texture);
                backup.Save(texture.TargetPath, Path.GetRelativePath(catalog.RootPath, texture.TargetPath));
            }
            for (; applied < plan.Textures.Count; applied++)
            {
                VerifyCurrent(plan.Textures[applied]);
                File.Move(temporaryFiles[applied], plan.Textures[applied].TargetPath, overwrite: true);
            }
            return backup.RetainedDirectory!;
        }
        catch (Exception error)
        {
            var failures = new List<Exception> { error };
            for (int index = 0; index < applied; index++)
            {
                try { backup.Restore(plan.Textures[index].TargetPath); }
                catch (IOException rollback) { failures.Add(rollback); }
            }
            if (failures.Count > 1)
                throw new IOException($"Replacement failed and rollback was incomplete. Recovery copies: {backup.RetainedDirectory}", new AggregateException(failures));
            throw;
        }
        finally
        {
            foreach (string temporaryFile in temporaryFiles)
            {
                try { File.Delete(temporaryFile); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public static string ReplaceTextureVariant(ClothingCatalog catalog, ClothingEntry item, string targetPath,
        string sourcePath, bool optimizeCompression)
    {
        TextureReplacementPlan plan = PrepareTextureReplacements(catalog, item, [(targetPath, sourcePath)], optimizeCompression);
        string directory = ApplyTextureReplacements(catalog, plan);
        return Path.Combine(directory, Path.GetRelativePath(catalog.RootPath, targetPath));
    }

    internal static bool ReplaceTextureSelfTest()
    {
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("blrp-replace-one-texture-");
        string root = fixture.FullName;
        try
        {
            string stream = Path.Combine(root, "clothing_addon_1", "stream");
            Directory.CreateDirectory(stream);
            const string collection = "mp_m_freemode_01_mp_m_c_addons_i";
            string model = Path.Combine(stream, collection + "^jbib_000_u.ydd");
            string textureA = Path.Combine(stream, collection + "^jbib_diff_000_a_uni.ytd");
            string textureB = Path.Combine(stream, collection + "^jbib_diff_000_b_uni.ytd");
            string otherItem = Path.Combine(stream, collection + "^jbib_diff_001_a_uni.ytd");
            string source = Path.Combine(root, "edited.ytd");
            string invalid = Path.Combine(root, "invalid.ytd");
            string blacklist = Path.Combine(root, "access.lua");
            string otherMetadata = Path.Combine(root, "unrelated.ymt");
            byte[] unchanged = [0xA1, 0x22, 0x13];
            foreach (string path in new[] { model, invalid, blacklist, otherMetadata })
                File.WriteAllBytes(path, unchanged);

            static byte[] MakeYtd(string name, int width, byte intensity, bool generateMipmaps = true)
            {
                using var dds = new MemoryStream();
                var encoder = new BcEncoder(CompressionFormat.Bc1);
                encoder.OutputOptions.DdsPreferDxt10Header = false;
                encoder.OutputOptions.GenerateMipMaps = generateMipmaps;
                encoder.EncodeToDds(Enumerable.Repeat(intensity, width * 16 * 4).ToArray(), width, 16, PixelFormat.Rgba32).Write(dds);
                Texture texture = DDSIO.GetTexture(dds.ToArray());
                texture.Name = name;
                texture.NameHash = JenkHash.GenHash(name);
                var dictionary = new TextureDictionary();
                dictionary.BuildFromTextureList([texture]);
                return new YtdFile { TextureDict = dictionary }.Save();
            }

            byte[] originalA = MakeYtd("jbib_diff_000_a_uni", 16, 121);
            byte[] originalB = MakeYtd("jbib_diff_000_b_uni", 16, 94);
            byte[] supplied = MakeYtd("different_internal_name", 32, 200);
            File.WriteAllBytes(textureA, originalA);
            File.WriteAllBytes(textureB, originalB);
            File.WriteAllBytes(otherItem, originalA);
            File.WriteAllBytes(source, supplied);
            ClothingCatalog catalog = Task.Run(() => ClothingCatalog.LoadAsync(root)).GetAwaiter().GetResult();
            ClothingEntry item = catalog.Entries.Single();
            foreach (var (target, incoming) in new[] { (textureB, invalid), (otherItem, source), (textureB, textureB) })
            {
                bool rejected = false;
                try { ReplaceTextureVariant(catalog, item, target, incoming, false); }
                catch (Exception error) when (error is InvalidOperationException or InvalidDataException) { rejected = true; }
                if (!rejected || !originalB.SequenceEqual(File.ReadAllBytes(textureB))) return false;
            }
            string backup = ReplaceTextureVariant(catalog, item, textureB, source, false);
            var output = LoadYtd(textureB).TextureDict;
            bool singlePassed = originalB.SequenceEqual(File.ReadAllBytes(backup)) &&
                originalA.SequenceEqual(File.ReadAllBytes(textureA)) &&
                originalA.SequenceEqual(File.ReadAllBytes(otherItem)) &&
                supplied.SequenceEqual(File.ReadAllBytes(source)) &&
                new[] { model, blacklist, otherMetadata }.All(path => unchanged.SequenceEqual(File.ReadAllBytes(path))) &&
                output.Textures?.data_items is [var replaced] && replaced.Name == "jbib_diff_000_b_uni" && replaced.Width == 32 &&
                output.TextureNameHashes?.data_items is [var hash] && hash == JenkHash.GenHash("jbib_diff_000_b_uni");
            if (!singlePassed) return false;

            string incomingA = Path.Combine(root, "jbib_diff_042_a_uni.ytd");
            string incomingB = Path.Combine(root, "jbib_diff_042_b_uni.ytd");
            string missing = Path.Combine(root, "jbib_diff_042_c_uni.ytd");
            File.WriteAllBytes(incomingA, supplied);
            File.WriteAllBytes(incomingB, MakeYtd("replacement_b", 48, 175, generateMipmaps: false));
            byte[] beforeB = File.ReadAllBytes(textureB);
            var suggestions = SuggestTextureVariants(catalog, item, [incomingB, incomingA, missing, "task_diff_042_b_uni.ytd"]);
            if (suggestions.Count != 4 || suggestions[0] != (textureA, incomingA) || suggestions[1] != (textureB, incomingB) ||
                suggestions[2] != (null, missing) || suggestions[3].Target != null) return false;
            // A user may swap the proposed targets, but the same target may only be used once.
            try { PrepareTextureReplacements(catalog, item, [(textureA, incomingA), (textureA, incomingB)], false); return false; }
            catch (InvalidDataException) { }
            (string Target, string Source)[] pairs = [(textureB, incomingA), (textureA, incomingB)];
            try { PrepareTextureReplacements(catalog, item, [(textureA, incomingA), (textureB, invalid)], false); return false; }
            catch (InvalidDataException) { }
            if (!originalA.SequenceEqual(File.ReadAllBytes(textureA)) || !beforeB.SequenceEqual(File.ReadAllBytes(textureB))) return false;
            TextureReplacementPlan plan = PrepareTextureReplacements(catalog, item, pairs, false);
            if (plan.Textures.Single(t => t.SourcePath == incomingA).MissingMipmaps ||
                !plan.Textures.Single(t => t.SourcePath == incomingB).MissingMipmaps) return false;
            File.WriteAllBytes(textureB, originalB);
            try { ApplyTextureReplacements(catalog, plan); return false; }
            catch (IOException) { }
            if (!originalA.SequenceEqual(File.ReadAllBytes(textureA)) || !originalB.SequenceEqual(File.ReadAllBytes(textureB))) return false;
            File.WriteAllBytes(textureB, beforeB);
            string batchBackup = ApplyTextureReplacements(catalog, plan);
            return plan.Textures.All(texture => texture.Original.SequenceEqual(File.ReadAllBytes(
                    Path.Combine(batchBackup, Path.GetRelativePath(root, texture.TargetPath)))) &&
                texture.Replacement.SequenceEqual(File.ReadAllBytes(texture.TargetPath))) &&
                LoadYtd(textureA).TextureDict.Textures.data_items[0].Name == "jbib_diff_000_a_uni" &&
                LoadYtd(textureB).TextureDict.Textures.data_items[0].Name == "jbib_diff_000_b_uni" &&
                LoadYtd(textureA).TextureDict.Textures.data_items[0].Width == 48 &&
                LoadYtd(textureB).TextureDict.Textures.data_items[0].Width == 32 &&
                originalA.SequenceEqual(File.ReadAllBytes(otherItem)) &&
                new[] { model, blacklist, otherMetadata }.All(path => unchanged.SequenceEqual(File.ReadAllBytes(path)));
        }
        finally { fixture.Delete(recursive: true); }
    }

    internal static bool SelfTest(string sourceRoot, string fixtureRoot)
    {
        var countXml = new XmlDocument();
        countXml.LoadXml("<Item><numAvailTex value='255'/></Item>");
        SetComponentTextureCount(countXml.DocumentElement!, 1);
        if (countXml.SelectSingleNode("/Item/numAvailTex/@value")!.Value != "0")
            throw new InvalidDataException("Texture count must wrap at the YMT byte boundary.");
        SetComponentTextureCount(countXml.DocumentElement!, -1);
        if (countXml.SelectSingleNode("/Item/numAvailTex/@value")!.Value != "255")
            throw new InvalidDataException("Texture count must wrap when removing textures across the byte boundary.");
        string componentCode = "jbib";
        ComponentDefinition component = ClothingComponents.ByCode[componentCode];
        for (int pack = 1; pack <= RomanPacks.Length; pack++)
        {
            string collection = GetCollectionName(Gender.Female, pack);
            string sourceYmt = Path.Combine(sourceRoot, $"clothing_addon_{pack}", "stream", collection + ".ymt");
            if (!File.Exists(sourceYmt))
            {
                continue;
            }

            string targetYmt = Path.Combine(fixtureRoot, $"clothing_addon_{pack}", "stream", collection + ".ymt");
            Directory.CreateDirectory(Path.GetDirectoryName(targetYmt)!);
            File.Copy(sourceYmt, targetYmt, false);
        }

        string sourceComponentDirectory = Path.Combine(
            sourceRoot,
            "clothing_addon_5",
            "stream",
            GetCollectionName(Gender.Female, 5),
            componentCode);
        string sourceModel = Directory.EnumerateFiles(sourceComponentDirectory, "*.ydd")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .First();
        string sourceTexture = Directory.EnumerateFiles(sourceComponentDirectory, "*.ytd")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .First();

        ClothingImportPlan plan = CreatePlan(
            fixtureRoot,
            Gender.Female,
            component,
            sourceModel,
            [sourceTexture],
            false);
        int[] componentCountsBefore = Enumerable.Range(0, 12)
            .Select(slot => GetDrawables(plan.PedFile, slot)?.Length ?? 0)
            .ToArray();
        int countBefore = GetDrawables(plan.PedFile, component.Slot)?.Length ?? 0;
        int selectionCountBefore = plan.PedFile.VariationInfo?.SelectionSets?.Length ?? 0;
        int componentInfoCountBefore = plan.PedFile.VariationInfo?.CompInfos?.Length ?? 0;
        int propCountBefore = plan.PedFile.VariationInfo?.PropInfo?.PropMetaData?.Length ?? 0;
        int anchorCountBefore = plan.PedFile.VariationInfo?.PropInfo?.Anchors?.Length ?? 0;
        IReadOnlyList<string> written = Import(plan);
        PedFile updatedPed = LoadPedFile(plan.YmtPath);
        int countAfter = GetDrawables(updatedPed, component.Slot)?.Length ?? 0;
        int[] componentCountsAfter = Enumerable.Range(0, 12)
            .Select(slot => GetDrawables(updatedPed, slot)?.Length ?? 0)
            .ToArray();
        bool existingTextureMetadataValid = Enumerable.Range(0, 12)
            .SelectMany(slot => GetDrawables(updatedPed, slot) ?? [])
            .SelectMany(drawable => drawable.TexData ?? [])
            .All(texture => texture.distribution == 255 && texture.Unused0 == 0);
        MCPVDrawblData? addedDrawable = GetDrawables(updatedPed, component.Slot)?.LastOrDefault();

        string modelTarget = Path.Combine(plan.TargetDirectory, plan.ModelFileName);
        string sourceDrawableName = LoadYdd(sourceModel).DrawableDict?.Drawables?.data_items?[0].Name ?? string.Empty;
        var ydd = new YddFile();
        ydd.Load(File.ReadAllBytes(modelTarget));
        Drawable[] drawables = ydd.DrawableDict?.Drawables?.data_items ?? [];

        string textureTarget = Path.Combine(plan.TargetDirectory, plan.TextureFileNames[0]);
        string sourceTextureName = LoadYtd(sourceTexture).TextureDict?.Textures?.data_items?[0].Name ?? string.Empty;
        var ytd = new YtdFile();
        ytd.Load(File.ReadAllBytes(textureTarget));
        Texture[] textures = ytd.TextureDict?.Textures?.data_items ?? [];

        var importedEntry = new ClothingEntry(
            modelTarget,
            new FileInfo(modelTarget).Length,
            plan.Gender,
            plan.Component,
            plan.Pack,
            plan.PackDrawableIndex);
        ClothingTextureImportResult textureImport = ImportTextures(fixtureRoot, importedEntry, [sourceTexture]).Single();
        PedFile textureUpdatedPed = LoadPedFile(plan.YmtPath);
        MCPVDrawblData? textureUpdatedDrawable = GetDrawables(textureUpdatedPed, component.Slot)?.LastOrDefault();
        string importedTextureName = GetAssetName(textureImport.TexturePath);
        Texture[] importedTextures = LoadYtd(textureImport.TexturePath).TextureDict?.Textures?.data_items ?? [];
        bool textureImportValid = textureImport.TexturePath.EndsWith("_b_uni.ytd", StringComparison.OrdinalIgnoreCase) &&
            textureImport.TextureCount == 2 &&
            textureUpdatedDrawable?.TexData is
            [
                { texId: 0, distribution: 255 },
                { texId: 0, distribution: 255 }
            ] &&
            (textureUpdatedPed.VariationInfo?.CompInfos?.Length ?? 0) == componentInfoCountBefore + 1 &&
            importedTextures is [var importedTexture] &&
            importedTexture.Name.Equals(importedTextureName, StringComparison.OrdinalIgnoreCase) &&
            importedTexture.NameHash == JenkHash.GenHash(importedTextureName.ToLowerInvariant());

        MCComponentInfo? componentSettingsInfoBefore = textureUpdatedPed.VariationInfo?.CompInfos?.FirstOrDefault(info =>
            info.Data.pedXml_compIdx == component.Slot && info.Data.pedXml_drawblIdx == plan.PackDrawableIndex);
        const uint expectedComponentFlags = 2048 | 65536;
        SetYmtSettings(
            fixtureRoot,
            importedEntry,
            new YmtSettings("cloth_upper_jacket_leather", expectedComponentFlags, "PRF_ALPHA", 0, 0));
        YmtSettings savedComponentSettings = GetYmtSettings(fixtureRoot, importedEntry);
        MCComponentInfo? componentSettingsInfoAfter = LoadPedFile(plan.YmtPath).VariationInfo?.CompInfos?.FirstOrDefault(info =>
            info.Data.pedXml_compIdx == component.Slot && info.Data.pedXml_drawblIdx == plan.PackDrawableIndex);
        bool componentSettingsValid = savedComponentSettings.Audio == "cloth_upper_jacket_leather" &&
            savedComponentSettings.Flags == expectedComponentFlags &&
            componentSettingsInfoAfter?.Data.pedXml_expressionMods.f4 ==
                componentSettingsInfoBefore?.Data.pedXml_expressionMods.f4;

        string rawSourceDirectory = Path.Combine(fixtureRoot, "raw-source");
        Directory.CreateDirectory(rawSourceDirectory);
        string rawModel = Path.Combine(rawSourceDirectory, Path.GetFileName(sourceModel));
        string rawTexture = Path.Combine(rawSourceDirectory, Path.GetFileName(sourceTexture));
        File.WriteAllBytes(rawModel, DecompressResource(sourceModel, 165));
        File.WriteAllBytes(rawTexture, DecompressResource(sourceTexture, 13));
        ClothingImportPlan rawPlan = CreatePlan(
            fixtureRoot,
            Gender.Female,
            component,
            rawModel,
            [rawTexture],
            false);
        Import(rawPlan);
        int countAfterRawImport = GetDrawables(LoadPedFile(rawPlan.YmtPath), component.Slot)?.Length ?? 0;
        if (plan.Pack != 5 || rawPlan.Pack != 5 || rawPlan.SlotLimit != 255 ||
            rawPlan.PackDrawableIndex != plan.PackDrawableIndex + 1 || rawPlan.GlobalIndex != plan.GlobalIndex + 1)
            throw new InvalidDataException("Expanded add-on 5 imports did not preserve clothing numbering.");

        ComponentDefinition raceComponent = ClothingComponents.ByCode["feet"];
        string raceCollection = GetCollectionName(Gender.Female, 1);
        string raceSourceDirectory = Path.Combine(
            sourceRoot,
            "clothing_addon_1",
            "stream",
            raceCollection,
            raceComponent.Code);
        string raceModel = Path.Combine(raceSourceDirectory, $"{raceCollection}^feet_018_r.ydd");
        string raceTextureSource = Path.Combine(raceSourceDirectory, $"{raceCollection}^feet_diff_018_a_whi.ytd");
        string raceFixtureDirectory = Path.Combine(fixtureRoot, "race-source");
        Directory.CreateDirectory(raceFixtureDirectory);
        string whiteRaceTexture = Path.Combine(raceFixtureDirectory, "feet_diff_018_a_whi.ytd");
        string blackRaceTexture = Path.Combine(raceFixtureDirectory, "feet_diff_018_a_bla.ytd");
        File.Copy(raceTextureSource, whiteRaceTexture, false);
        File.Copy(raceTextureSource, blackRaceTexture, false);
        ClothingImportPlan racePlan = CreatePlan(
            fixtureRoot,
            Gender.Female,
            raceComponent,
            raceModel,
            [blackRaceTexture, whiteRaceTexture],
            true);
        string raceShopMetaSource = Path.Combine(
            sourceRoot,
            $"clothing_addon_{racePlan.Pack}",
            racePlan.CollectionName + ".meta");
        string raceShopMetaTarget = Path.Combine(
            fixtureRoot,
            $"clothing_addon_{racePlan.Pack}",
            racePlan.CollectionName + ".meta");
        File.Copy(raceShopMetaSource, raceShopMetaTarget, false);
        string raceCreatureSource = Path.Combine(
            sourceRoot,
            $"clothing_addon_{racePlan.Pack}",
            "stream",
            ReadCreatureReference(raceShopMetaSource) + ".ymt");
        string raceCreatureTarget = Path.Combine(
            fixtureRoot,
            $"clothing_addon_{racePlan.Pack}",
            "stream",
            "legacy-" + Path.GetFileName(raceCreatureSource));
        File.Copy(raceCreatureSource, raceCreatureTarget, false);
        Import(racePlan);
        string repairedRaceCreatureTarget = Path.Combine(
            fixtureRoot,
            $"clothing_addon_{racePlan.Pack}",
            "stream",
            ReadCreatureReference(raceShopMetaTarget) + ".ymt");
        var importedCreature = new RbfFile();
        importedCreature.Load(File.ReadAllBytes(repairedRaceCreatureTarget));
        bool importedShoeExpression = XDocument.Parse(RbfXml.GetXml(importedCreature))
            .Root?.Element("pedCompExpressions")?.Elements("Item").Any(item =>
                ReadHexValue(item.Element("pedCompID")) == raceComponent.Slot &&
                ReadHexValue(item.Element("pedCompVarIndex")) == racePlan.PackDrawableIndex &&
                ReadHexValue(item.Element("pedCompExpressionIndex")) == 4) == true;
        MCPVDrawblData? raceDrawable = GetDrawables(LoadPedFile(racePlan.YmtPath), raceComponent.Slot)?.LastOrDefault();
        bool raceImportValid = racePlan.ModelFileName.EndsWith("_r.ydd", StringComparison.OrdinalIgnoreCase) &&
            racePlan.TextureFileNames.Select(GetAssetName).SequenceEqual(new[]
            {
                $"feet_diff_{racePlan.PackDrawableIndex:000}_a_whi",
                $"feet_diff_{racePlan.PackDrawableIndex:000}_b_bla"
            }) &&
            racePlan.TexturePaths.SequenceEqual(new[] { whiteRaceTexture, blackRaceTexture }, StringComparer.OrdinalIgnoreCase) &&
            raceDrawable?.Data.propMask == 17 &&
            raceDrawable.TexData is
            [
                { texId: 1, distribution: 255 },
                { texId: 2, distribution: 255 }
            ] &&
            File.Exists(Path.Combine(racePlan.TargetDirectory, racePlan.ModelFileName)) &&
            racePlan.TextureFileNames.All(name => File.Exists(Path.Combine(racePlan.TargetDirectory, name))) &&
            importedShoeExpression;

        string raceModelTarget = Path.Combine(racePlan.TargetDirectory, racePlan.ModelFileName);
        var raceEntry = new ClothingEntry(
            raceModelTarget,
            new FileInfo(raceModelTarget).Length,
            racePlan.Gender,
            raceComponent,
            racePlan.Pack,
            racePlan.PackDrawableIndex,
            racePlan.TextureFileNames.Count);
        raceImportValid &= GetShoeSettings(fixtureRoot, raceEntry).HeelHeight == 0;
        ClothingMetadataUpdateResult heelUpdate = SetShoeSettings(fixtureRoot, raceEntry, 0.9f, "shoe_high_heels");
        var creatureMetadata = new RbfFile();
        creatureMetadata.Load(File.ReadAllBytes(heelUpdate.CreatureMetadataPath));
        XDocument creatureXml = XDocument.Parse(RbfXml.GetXml(creatureMetadata));
        ShoeSettings savedShoeSettings = GetShoeSettings(fixtureRoot, raceEntry);
        bool heelMetadataValid = Math.Abs(savedShoeSettings.HeelHeight - 0.9f) < 0.0001f &&
            savedShoeSettings.ShoeSound == "shoe_high_heels" &&
            !heelUpdate.CreatureMetadataPath.Equals(raceCreatureTarget, StringComparison.OrdinalIgnoreCase) &&
            creatureXml.Descendants("Item").Any(item =>
                item.Element("pedCompID")?.Attribute("value")?.Value == "0x6" &&
                item.Element("pedCompVarIndex")?.Attribute("value")?.Value == $"0x{racePlan.PackDrawableIndex:X}" &&
                item.Element("pedCompExpressionIndex")?.Attribute("value")?.Value == "0x4") &&
            HasExpectedBackup(heelUpdate.BackupDirectory, racePlan.YmtPath) &&
            (GetDrawables(LoadPedFile(racePlan.YmtPath), raceComponent.Slot)?.Length ?? 0) ==
                (GetDrawables(racePlan.PedFile, raceComponent.Slot)?.Length ?? 0) + 1;

        IReadOnlyList<ClothingImportPlan> selectorPlans = CreatePlans(
            sourceRoot,
            Gender.Male,
            ClothingComponents.ByCode["teef"],
            sourceModel,
            [sourceTexture],
            false);
        bool selectorPlansValid = selectorPlans.Count > 0 &&
            selectorPlans.Select(candidate => candidate.Pack).Distinct().Count() == selectorPlans.Count &&
            selectorPlans.Select(candidate => candidate.GlobalIndex).Distinct().Count() == 1;

        string spikedHairModel = Path.Combine(
            sourceRoot,
            "clothing_addon_1",
            "stream",
            GetCollectionName(Gender.Male, 1),
            "berd",
            $"{GetCollectionName(Gender.Male, 1)}^berd_000_u.ydd");
        byte[] convertedHairBytes = BuildDuplicateModel(
            spikedHairModel,
            ClothingComponents.ByCode["hand"],
            "hand_000_u",
            "hand_diff_000_a_uni");
        YddFile sourceHair = LoadYdd(spikedHairModel);
        var convertedHair = new YddFile();
        convertedHair.Load(convertedHairBytes);
        int sourceHairGeometryCount = sourceHair.DrawableDict?.Drawables?.data_items?
            .Sum(drawable => EnumerateModels(drawable).Sum(model => model.Geometries?.Length ?? 0)) ?? 0;
        int suppressedHairGeometryCount = sourceHair.DrawableDict?.Drawables?.data_items?
            .Sum(drawable => CountGeometriesUsingShaders(drawable, FindSuppressedHairShaders(drawable))) ?? 0;
        int convertedHairGeometryCount = convertedHair.DrawableDict?.Drawables?.data_items?
            .Sum(drawable => EnumerateModels(drawable).Sum(model => model.Geometries?.Length ?? 0)) ?? 0;
        ShaderFX[] convertedShaders = convertedHair.DrawableDict?.Drawables?.data_items?
            .SelectMany(drawable => drawable.ShaderGroup?.Shaders?.data_items ?? [])
            .ToArray() ?? [];
        bool hairShaderConversionValid = convertedShaders.Any(shader => shader.Name.Hash == PedHairCutoutAlpha) &&
            convertedShaders.All(shader => shader.Name.Hash != PedHairSpiked) &&
            suppressedHairGeometryCount > 0 &&
            convertedHairGeometryCount == sourceHairGeometryCount - suppressedHairGeometryCount &&
            convertedShaders.Where(shader => shader.Name.Hash == PedHairCutoutAlpha).All(shader =>
                !shader.ParametersList.Hashes.Any(hash => (uint)hash == HairOrderNumber) &&
                shader.ParameterCount == shader.ParametersList.Parameters.Length &&
                shader.ParameterSize == shader.ParametersList.ParametersSize &&
                shader.ParameterDataSize == shader.ParametersList.ParametersDataSize);

        ComponentDefinition duplicateTarget = ClothingComponents.ByCode["hand"];
        ClothingEntry duplicateSource = FindDuplicateSelfTestSource(sourceRoot);
        ClothingImportPlan duplicatePlan = CreateDuplicatePlans(
            fixtureRoot,
            duplicateSource,
            duplicateTarget)[0];
        MCPVDrawblData duplicateTemplate = duplicatePlan.DrawableTemplate!;
        MCComponentInfo? componentInfoTemplate = duplicatePlan.ComponentInfoTemplate;
        int duplicateCountBefore = GetDrawables(duplicatePlan.PedFile, duplicateTarget.Slot)?.Length ?? 0;
        Import(duplicatePlan);
        PedFile duplicatePed = LoadPedFile(duplicatePlan.YmtPath);
        MCPVDrawblData? duplicatedDrawable = GetDrawables(duplicatePed, duplicateTarget.Slot)?.LastOrDefault();
        MCComponentInfo? duplicatedInfo = duplicatePed.VariationInfo?.CompInfos?.FirstOrDefault(info =>
            info.Data.pedXml_compIdx == duplicateTarget.Slot &&
            info.Data.pedXml_drawblIdx == duplicatePlan.PackDrawableIndex);
        string duplicateModelTarget = Path.Combine(duplicatePlan.TargetDirectory, duplicatePlan.ModelFileName);
        string[] duplicateTextureTargets = duplicatePlan.TextureFileNames
            .Select(name => Path.Combine(duplicatePlan.TargetDirectory, name))
            .ToArray();
        string duplicateModelName = GetAssetName(duplicatePlan.ModelFileName);
        string[] duplicateTextureNames = duplicatePlan.TextureFileNames.Select(GetAssetName).ToArray();
        YddFile duplicateYdd = LoadYdd(duplicateModelTarget);
        Drawable? duplicateModel = duplicateYdd.DrawableDict?.Drawables?.data_items?.SingleOrDefault();
        TextureBase[] duplicateDiffuseTextures = duplicateModel == null
            ? []
            : GetDiffuseTextures(duplicateModel).ToArray();
        YtdFile[] duplicateYtds = duplicateTextureTargets.Select(LoadYtd).ToArray();
        var duplicateChecks = new Dictionary<string, bool>
        {
            ["drawable count"] = (GetDrawables(duplicatePed, duplicateTarget.Slot)?.Length ?? 0) == duplicateCountBefore + 1,
            ["drawable reload"] = duplicatedDrawable != null,
            ["prop mask"] = duplicatedDrawable?.Data.propMask == duplicateTemplate.Data.propMask,
            ["alternatives"] = duplicatedDrawable?.Data.numAlternatives == duplicateTemplate.Data.numAlternatives,
            ["reserved flags"] = duplicatedDrawable?.Data.Unused0 == duplicateTemplate.Data.Unused0 &&
                duplicatedDrawable?.Data.Unused1 == duplicateTemplate.Data.Unused1,
            ["cloth flags"] = duplicatedDrawable?.Data.clothData.Equals(duplicateTemplate.Data.clothData) == true,
            ["texture metadata"] = (duplicatedDrawable?.TexData ?? []).SequenceEqual(
                CreateTextureData(duplicatePlan.TexturePaths, duplicatePlan.HasSkin)),
            ["component flags"] = ComponentInfoMatches(componentInfoTemplate, duplicatedInfo),
            ["model naming"] = duplicatePlan.ModelFileName.Contains("^hand_", StringComparison.OrdinalIgnoreCase),
            ["texture naming"] = duplicatePlan.TextureFileNames.All(name => name.Contains("^hand_diff_", StringComparison.OrdinalIgnoreCase)),
            ["internal model name"] = duplicateModel?.Name.Equals(duplicateModelName, StringComparison.OrdinalIgnoreCase) == true,
            ["internal model hash"] = duplicateYdd.DrawableDict?.Hashes is [var modelHash] &&
                modelHash == JenkHash.GenHash(duplicateModelName.ToLowerInvariant()),
            ["diffuse references"] = duplicateDiffuseTextures.Length > 0 && duplicateDiffuseTextures.All(texture =>
                texture.Name.Equals(duplicateTextureNames[0], StringComparison.OrdinalIgnoreCase) &&
                texture.NameHash == JenkHash.GenHash(duplicateTextureNames[0].ToLowerInvariant())),
            ["internal texture names"] = duplicateYtds.Select((ytd, index) =>
                ytd.TextureDict?.Textures?.data_items is [var texture] &&
                texture.Name.Equals(duplicateTextureNames[index], StringComparison.OrdinalIgnoreCase) &&
                texture.NameHash == JenkHash.GenHash(duplicateTextureNames[index].ToLowerInvariant())).All(valid => valid),
            ["texture dictionary hashes"] = duplicateYtds.Select((ytd, index) =>
                ytd.TextureDict?.TextureNameHashes?.data_items is [var textureHash] &&
                textureHash == JenkHash.GenHash(duplicateTextureNames[index].ToLowerInvariant())).All(valid => valid)
        };
        bool duplicateValid = duplicateChecks.Values.All(valid => valid);
        if (!duplicateValid)
        {
            throw new InvalidDataException(
                "Duplicate self-test failed: " +
                string.Join(", ", duplicateChecks.Where(check => !check.Value).Select(check => check.Key)) +
                $". Expected textures: {FormatTextureData(duplicateTemplate.TexData)}; " +
                $"actual: {FormatTextureData(duplicatedDrawable?.TexData)}");
        }

        byte[] modelBeforeReplacement = File.ReadAllBytes(duplicateModelTarget);
        byte[] ymtBeforeReplacement = File.ReadAllBytes(duplicatePlan.YmtPath);
        byte[][] texturesBeforeReplacement = duplicateTextureTargets.Select(File.ReadAllBytes).ToArray();
        var replacementTarget = new ClothingEntry(
            duplicateModelTarget,
            modelBeforeReplacement.Length,
            duplicatePlan.Gender,
            duplicateTarget,
            duplicatePlan.Pack,
            duplicatePlan.PackDrawableIndex,
            duplicateTextureTargets.Length);
        string? replacementBackup = ReplaceClothing(
            fixtureRoot,
            replacementTarget,
            raceModel,
            [blackRaceTexture, whiteRaceTexture],
            true);
        string[] replacementTextureTargets = [
            Path.Combine(
                duplicatePlan.TargetDirectory,
                $"{duplicatePlan.CollectionName}^{duplicateTarget.Code}_diff_{duplicatePlan.PackDrawableIndex:000}_a_whi.ytd"),
            Path.Combine(
                duplicatePlan.TargetDirectory,
                $"{duplicatePlan.CollectionName}^{duplicateTarget.Code}_diff_{duplicatePlan.PackDrawableIndex:000}_b_bla.ytd")
        ];
        YddFile replacementYdd = LoadYdd(duplicateModelTarget);
        Drawable? replacementModel = replacementYdd.DrawableDict?.Drawables?.data_items?.SingleOrDefault();
        TextureBase[] replacementDiffuseTextures = replacementModel == null
            ? []
            : GetDiffuseTextures(replacementModel).ToArray();
        PedFile replacementPed = LoadPedFile(duplicatePlan.YmtPath);
        MCPVDrawblData? replacementDrawable = GetDrawables(replacementPed, duplicateTarget.Slot)?
            .ElementAtOrDefault(duplicatePlan.PackDrawableIndex);
        YtdFile[] replacementYtds = replacementTextureTargets.Select(LoadYtd).ToArray();
        string[] remainingReplacementTextures = Directory.EnumerateFiles(duplicatePlan.TargetDirectory, "*.ytd")
            .Where(path => GetAssetName(path).StartsWith(
                $"{duplicateTarget.Code}_diff_{duplicatePlan.PackDrawableIndex:000}_",
                StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        bool replacementBackupValid = replacementBackup == null ? !ImportDirectories.KeepLocalBackups :
            File.ReadAllBytes(Path.Combine(replacementBackup, Path.GetFileName(duplicateModelTarget)))
                .SequenceEqual(modelBeforeReplacement) &&
            File.ReadAllBytes(Path.Combine(replacementBackup, Path.GetFileName(duplicatePlan.YmtPath)))
                .SequenceEqual(ymtBeforeReplacement) &&
            duplicateTextureTargets.Select((path, index) =>
                File.ReadAllBytes(Path.Combine(replacementBackup, Path.GetFileName(path)))
                    .SequenceEqual(texturesBeforeReplacement[index])).All(valid => valid);
        bool replacementValid = replacementBackupValid &&
            replacementModel?.Name.Equals(duplicateModelName, StringComparison.OrdinalIgnoreCase) == true &&
            replacementYdd.DrawableDict?.Hashes is [var replacementHash] &&
            replacementHash == JenkHash.GenHash(duplicateModelName.ToLowerInvariant()) &&
            replacementDiffuseTextures.Length > 0 && replacementDiffuseTextures.All(texture =>
                texture.Name.Equals(GetAssetName(replacementTextureTargets[0]), StringComparison.OrdinalIgnoreCase) &&
                texture.NameHash == JenkHash.GenHash(GetAssetName(replacementTextureTargets[0]).ToLowerInvariant())) &&
            replacementYtds.Select((ytd, index) =>
                ytd.TextureDict?.Textures?.data_items is [var replacementTexture] &&
                replacementTexture.Name.Equals(GetAssetName(replacementTextureTargets[index]), StringComparison.OrdinalIgnoreCase) &&
                replacementTexture.NameHash == JenkHash.GenHash(GetAssetName(replacementTextureTargets[index]).ToLowerInvariant())).All(valid => valid) &&
            remainingReplacementTextures.SequenceEqual(replacementTextureTargets, StringComparer.OrdinalIgnoreCase) &&
            (GetDrawables(replacementPed, duplicateTarget.Slot)?.Length ?? 0) == duplicateCountBefore + 1 &&
            replacementDrawable?.Data.propMask == 17 &&
            replacementDrawable.TexData is
            [
                { texId: 1, distribution: 255 },
                { texId: 2, distribution: 255 }
            ] &&
            (replacementPed.VariationInfo?.CompInfos?.Length ?? 0) ==
                (duplicatePed.VariationInfo?.CompInfos?.Length ?? 0);

        const int propPack = 1;
        ComponentDefinition propComponent = ClothingComponents.ByCode["p_head"];
        string propPedCollection = GetCollectionName(plan.Gender, propPack);
        string propCollection = propPedCollection.Replace("_01_mp_", "_01_p_mp_", StringComparison.Ordinal);
        string propYmtPath = Path.Combine(fixtureRoot, "clothing_addon_1", "stream", propPedCollection + ".ymt");
        string propModel = Path.Combine(
            sourceRoot, "clothing_addon_1", "stream", propCollection, propComponent.Code,
            $"{propCollection}^{propComponent.Code}_000.ydd");
        string fixturePropModel = Path.Combine(fixtureRoot, Path.GetRelativePath(sourceRoot, propModel));
        Directory.CreateDirectory(Path.GetDirectoryName(fixturePropModel)!);
        File.Copy(propModel, fixturePropModel, false);
        MCPedPropMetaData propMetadata = LoadPedFile(propYmtPath).VariationInfo?.PropInfo?.PropMetaData?
            .First(item => item.Data.anchorId == propComponent.Slot && item.Data.propId == 0)
            ?? throw new InvalidDataException("The prop texture self-test target is missing.");
        string componentXmlBeforePropChanges = ComponentMetadataXml(LoadPedFile(propYmtPath));
        int propTextureCount = propMetadata.TexData?.Length ?? 0;
        var propEntry = new ClothingEntry(
            fixturePropModel, new FileInfo(fixturePropModel).Length, plan.Gender,
            propComponent, propPack, 0, propTextureCount);
        ClothingTextureImportResult propResult = ImportTextures(fixtureRoot, propEntry, [sourceTexture], true).Single();
        var propYtd = new YtdFile();
        propYtd.Load(File.ReadAllBytes(propResult.TexturePath));
        Texture? propTexture = propYtd.TextureDict?.Textures?.data_items?.SingleOrDefault();
        MCPedPropMetaData? rebuiltProp = LoadPedFile(propYmtPath).VariationInfo?.PropInfo?.PropMetaData?
            .FirstOrDefault(item => item.Data.anchorId == propComponent.Slot && item.Data.propId == 0);
        char expectedVariant = (char)('a' + propTextureCount);
        bool propTextureImportValid = propResult.TextureCount == propTextureCount + 1 &&
            Path.GetFileName(propResult.TexturePath).Equals(
                $"{propCollection}^{propComponent.Code}_diff_000_{expectedVariant}.ytd",
                StringComparison.OrdinalIgnoreCase) &&
            propTexture?.Format is TextureFormat.D3DFMT_DXT1 or TextureFormat.D3DFMT_DXT5 &&
            rebuiltProp?.TexData is { } propTextures &&
            propTextures.Length == propTextureCount + 1 &&
            propTextures[^1].texId == propTextureCount &&
            propTextures[^1].distribution == 255;

        string propSourceTexture = Path.Combine(
            Path.GetDirectoryName(propModel)!, $"{propCollection}^{propComponent.Code}_diff_000_a.ytd");
        ClothingImportPlan propPlan = CreatePlan(
            fixtureRoot, plan.Gender, propComponent, propModel, [propSourceTexture], false);
        int propCountBeforeImport = LoadPedFile(propPlan.YmtPath).VariationInfo?.PropInfo?.PropMetaData?.Length ?? 0;
        Import(propPlan);
        PedFile propImportPed = LoadPedFile(propPlan.YmtPath);
        MCPedPropMetaData? importedProp = propImportPed.VariationInfo?.PropInfo?.PropMetaData?
            .FirstOrDefault(item => item.Data.anchorId == propComponent.Slot && item.Data.propId == propPlan.PackDrawableIndex);
        MCAnchorProps? importedAnchor = propImportPed.VariationInfo?.PropInfo?.Anchors?
            .FirstOrDefault(item => (int)item.Data.anchor == propComponent.Slot);
        string propModelTarget = Path.Combine(propPlan.TargetDirectory, propPlan.ModelFileName);
        string propTextureTarget = Path.Combine(propPlan.TargetDirectory, propPlan.TextureFileNames[0]);
        Drawable? importedPropDrawable = LoadYdd(propModelTarget).DrawableDict?.Drawables?.data_items?.SingleOrDefault();
        Texture? importedPropTexture = LoadYtd(propTextureTarget).TextureDict?.Textures?.data_items?.SingleOrDefault();
        string propModelName = GetAssetName(propPlan.ModelFileName);
        string propTextureName = GetAssetName(propPlan.TextureFileNames[0]);
        bool propImportValid =
            (propImportPed.VariationInfo?.PropInfo?.PropMetaData?.Length ?? 0) == propCountBeforeImport + 1 &&
            propImportPed.VariationInfo?.PropInfo?.Data.numAvailProps == propCountBeforeImport + 1 &&
            importedProp?.TexData is [{ texId: 0 }] &&
            importedAnchor?.Props?.LastOrDefault() == 1 &&
            importedPropDrawable?.Name.Equals(propModelName, StringComparison.OrdinalIgnoreCase) == true &&
            importedPropDrawable != null && GetDiffuseTextures(importedPropDrawable)
                .Any(texture => texture.Name.Equals(propTextureName, StringComparison.OrdinalIgnoreCase)) &&
            importedPropTexture?.Name.Equals(propTextureName, StringComparison.OrdinalIgnoreCase) == true &&
            ComponentMetadataXml(propImportPed) == componentXmlBeforePropChanges &&
            (propImportPed.VariationInfo?.PropInfo?.PropMetaData ?? [])
                .Select(item => (item.Data.anchorId, item.Data.propId))
                .SequenceEqual((propImportPed.VariationInfo?.PropInfo?.PropMetaData ?? [])
                    .OrderBy(item => item.Data.anchorId).ThenBy(item => item.Data.propId)
                    .Select(item => (item.Data.anchorId, item.Data.propId)));
        if (!propImportValid)
        {
            throw new InvalidDataException(
                $"Prop import verification failed: count {(propImportPed.VariationInfo?.PropInfo?.PropMetaData?.Length ?? 0)}/{propCountBeforeImport + 1}, " +
                $"available {propImportPed.VariationInfo?.PropInfo?.Data.numAvailProps}/{propCountBeforeImport + 1}, " +
                $"metadata {importedProp != null}, anchor tail {importedAnchor?.Props?.LastOrDefault()}, " +
                $"drawable '{importedPropDrawable?.Name}', texture '{importedPropTexture?.Name}', " +
                $"diffuse '{string.Join("|", importedPropDrawable == null ? [] : GetDiffuseTextures(importedPropDrawable).Select(texture => texture.Name))}' expected '{propTextureName}'.");
        }

        var importedPropEntry = new ClothingEntry(
            propModelTarget,
            new FileInfo(propModelTarget).Length,
            propPlan.Gender,
            propComponent,
            propPlan.Pack,
            propPlan.PackDrawableIndex,
            propPlan.TextureFileNames.Count);
        string propShopMetaSource = Path.Combine(sourceRoot, "clothing_addon_1", propPedCollection + ".meta");
        string propShopMetaTarget = Path.Combine(fixtureRoot, "clothing_addon_1", propPedCollection + ".meta");
        File.Copy(propShopMetaSource, propShopMetaTarget, true);
        string propCreatureName = ReadCreatureReference(propShopMetaSource) + ".ymt";
        File.Copy(
            Path.Combine(sourceRoot, "clothing_addon_1", "stream", propCreatureName),
            Path.Combine(fixtureRoot, "clothing_addon_1", "stream", propCreatureName),
            true);
        string otherPropsBeforeSettings = PropMetadataXml(propImportPed, propComponent.Slot, propPlan.PackDrawableIndex);
        const uint expectedPropFlags = 4096 | 65536;
        YmtSettingsUpdateResult propSettingsUpdate = SetYmtSettings(
            fixtureRoot,
            importedPropEntry,
            new YmtSettings("none", expectedPropFlags, "PRF_CUTOUT", 0, 0.75f));
        PedFile propSettingsPed = LoadPedFile(propPlan.YmtPath);
        YmtSettings savedPropSettings = GetYmtSettings(fixtureRoot, importedPropEntry);
        MCPedPropMetaData? settingsProp = propSettingsPed.VariationInfo?.PropInfo?.PropMetaData?
            .FirstOrDefault(item => item.Data.anchorId == propComponent.Slot && item.Data.propId == propPlan.PackDrawableIndex);
        var propCreatureMetadata = new RbfFile();
        propCreatureMetadata.Load(File.ReadAllBytes(propSettingsUpdate.CreatureMetadataPath!));
        XElement[] propCreatureItems = XDocument.Parse(RbfXml.GetXml(propCreatureMetadata)).Root?
            .Element("pedPropExpressions")?.Elements("Item").ToArray() ?? [];
        bool propSettingsValid =
            savedPropSettings.Audio == "none" &&
            savedPropSettings.Flags == expectedPropFlags &&
            savedPropSettings.RenderFlag == "PRF_CUTOUT" &&
            Math.Abs(savedPropSettings.HairScale - 0.75f) < 0.0001f &&
            settingsProp?.Data.propId == propPlan.PackDrawableIndex &&
            PropMetadataXml(propSettingsPed, propComponent.Slot, propPlan.PackDrawableIndex) == otherPropsBeforeSettings &&
            propCreatureItems.Any(item => ReadHexValue(item.Element("pedPropVarIndex")) == -1) &&
            propCreatureItems.Any(item =>
                ReadHexValue(item.Element("pedPropID")) == 0 &&
                ReadHexValue(item.Element("pedPropVarIndex")) == propPlan.PackDrawableIndex &&
                ReadHexValue(item.Element("pedPropExpressionIndex")) == 0) &&
            HasExpectedBackup(propSettingsUpdate.BackupDirectory, propPlan.YmtPath);
        if (!propSettingsValid)
        {
            throw new InvalidDataException(
                $"Prop settings verification failed: ID {settingsProp?.Data.propId}/{propPlan.PackDrawableIndex}, " +
                $"audio '{savedPropSettings.Audio}', flags {savedPropSettings.Flags}/{expectedPropFlags}, " +
                $"render '{savedPropSettings.RenderFlag}', hair {savedPropSettings.HairScale}, " +
                $"other props preserved {PropMetadataXml(propSettingsPed, propComponent.Slot, propPlan.PackDrawableIndex) == otherPropsBeforeSettings}, " +
                $"creature items {propCreatureItems.Length}.");
        }

        ValidateExpandedCapacity(sourceRoot, Path.Combine(fixtureRoot, "expanded-capacity"), sourceModel, sourceTexture);

        return countAfter == countBefore + 1 &&
               countAfterRawImport == countAfter + 1 &&
               selectorPlansValid &&
               raceImportValid &&
               heelMetadataValid &&
               textureImportValid &&
               componentSettingsValid &&
               existingTextureMetadataValid &&
               hairShaderConversionValid &&
               duplicateValid &&
               replacementValid &&
               propTextureImportValid &&
               propImportValid &&
               propSettingsValid &&
               componentCountsAfter.Where((count, slot) => slot != component.Slot)
                   .SequenceEqual(componentCountsBefore.Where((count, slot) => slot != component.Slot)) &&
               (updatedPed.VariationInfo?.SelectionSets?.Length ?? 0) == selectionCountBefore &&
               (updatedPed.VariationInfo?.CompInfos?.Length ?? 0) == componentInfoCountBefore + 1 &&
               (updatedPed.VariationInfo?.PropInfo?.PropMetaData?.Length ?? 0) == propCountBefore &&
               (updatedPed.VariationInfo?.PropInfo?.Anchors?.Length ?? 0) == anchorCountBefore &&
               addedDrawable?.Data.propMask == 1 &&
               addedDrawable.TexData is [{ texId: 0, distribution: 255 }] &&
               written.Count == 3 &&
               File.ReadAllBytes(modelTarget).SequenceEqual(File.ReadAllBytes(sourceModel)) &&
               File.ReadAllBytes(textureTarget).SequenceEqual(File.ReadAllBytes(sourceTexture)) &&
               drawables.Length == 1 &&
               drawables[0].Name.Equals(sourceDrawableName, StringComparison.OrdinalIgnoreCase) &&
               textures.Length == 1 &&
               textures[0].Name.Equals(sourceTextureName, StringComparison.OrdinalIgnoreCase) &&
               (ImportDirectories.KeepLocalBackups
                   ? Directory.EnumerateFiles(Path.Combine(fixtureRoot, ".clothing-locator-backups"), "*.ymt", SearchOption.AllDirectories).Any()
                   : !Directory.Exists(Path.Combine(fixtureRoot, ".clothing-locator-backups")));
    }

    private static void ValidateExpandedCapacity(string sourceRoot, string fixtureRoot, string model, string texture)
    {
        ComponentDefinition component = ClothingComponents.ByCode["jbib"];
        foreach (Gender gender in new[] { Gender.Male, Gender.Female })
        {
            for (int pack = 1; pack <= RomanPacks.Length; pack++)
            {
                string relativePath = Path.Combine($"clothing_addon_{pack}", "stream", GetCollectionName(gender, pack) + ".ymt");
                string destination = Path.Combine(fixtureRoot, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(Path.Combine(sourceRoot, relativePath), destination);
            }

            ClothingImportPlan initial = CreatePlans(fixtureRoot, gender, component, model, [texture], false)
                .Single(plan => plan.Pack == 5 && !plan.ReusesSlot);
            if (initial.SlotLimit != ExpandedDrawableLimit || initial.RemainingSlots != ExpandedDrawableLimit - initial.ExistingCount - 1)
                throw new InvalidDataException("The expanded capacity was reported incorrectly.");

            // Fill the test copy to 254 registered drawables using its existing clothing metadata.
            // The real assets and collection numbering are untouched.
            var xml = new XmlDocument();
            xml.LoadXml(MetaXml.GetXml(initial.PedFile.Meta));
            int componentIndex = initial.PedFile.VariationInfo!.ComponentIndices![component.Slot];
            XmlNode componentNode = xml.SelectSingleNode($"/CPedVariationInfo/aComponentData3/Item[{componentIndex + 1}]")!;
            XmlNode drawables = componentNode.SelectSingleNode("aDrawblData3")!;
            XmlNode template = drawables.SelectNodes("Item")!.Cast<XmlNode>()
                .First(item => (item.SelectNodes("aTexData/Item")?.Count ?? 0) > 0);
            int count = drawables.SelectNodes("Item")!.Count;
            int textureCount = template.SelectNodes("aTexData/Item")!.Count;
            for (int index = count; index < ExpandedDrawableLimit - 1; index++)
            {
                drawables.AppendChild(template.CloneNode(true));
                SetComponentTextureCount(componentNode, textureCount);
            }
            File.WriteAllBytes(initial.YmtPath, XmlMeta.GetRSCData(xml));

            ClothingImportPlan final = CreatePlans(fixtureRoot, gender, component, model, [texture], false)
                .Single(plan => plan.Pack == 5 && !plan.ReusesSlot);
            if (final.PackDrawableIndex != 254 || final.GlobalIndex != initial.GlobalIndex + 254 - initial.PackDrawableIndex ||
                final.RemainingSlots != 0 || !final.UsesExpandedSlot)
                throw new InvalidDataException("The final expanded slot was planned incorrectly.");
            Import(final);
            if (GetDrawables(LoadPedFile(final.YmtPath), component.Slot)?.Length != ExpandedDrawableLimit)
                throw new InvalidDataException("The final expanded clothing slot did not survive YMT reload.");

            IReadOnlyList<ClothingImportPlan> fullPlans;
            try { fullPlans = CreatePlans(fixtureRoot, gender, component, model, [texture], false); }
            catch (InvalidOperationException exception) when (exception.Message.Contains("has no available slots in the addon packs", StringComparison.Ordinal))
            {
                fullPlans = [];
            }
            if (fullPlans.Any(plan => !plan.ReusesSlot))
                throw new InvalidDataException("A full collection would allow a 256th drawable.");
        }
    }

    private static bool HasExpectedBackup(string? directory, string original) =>
        ImportDirectories.KeepLocalBackups
            ? directory != null && File.Exists(Path.Combine(directory, Path.GetFileName(original)))
            : directory == null;

    private static string ComponentMetadataXml(PedFile ped)
    {
        XmlDocument document = new();
        document.LoadXml(MetaXml.GetXml(ped.Meta));
        return (document.SelectSingleNode("/CPedVariationInfo/aComponentData3")?.OuterXml ?? string.Empty) +
            (document.SelectSingleNode("/CPedVariationInfo/compInfos")?.OuterXml ?? string.Empty);
    }

    private static string PropMetadataXml(PedFile ped, int excludedAnchorId, int excludedPropId, bool includeAnchors = true)
    {
        XmlDocument document = new();
        document.LoadXml(MetaXml.GetXml(ped.Meta));
        XmlNode? excluded = FindPropXml(document, excludedAnchorId, excludedPropId);
        excluded?.ParentNode?.RemoveChild(excluded);
        XmlNode? info = document.SelectSingleNode("/CPedVariationInfo/propInfo");
        if (!includeAnchors && info?.SelectSingleNode("aAnchors") is { } anchors) info.RemoveChild(anchors);
        return info?.OuterXml ?? string.Empty;
    }

    private static ClothingEntry FindDuplicateSelfTestSource(string sourceRoot)
    {
        ComponentDefinition sourceComponent = ClothingComponents.ByCode["berd"];
        for (int pack = 1; pack <= RomanPacks.Length; pack++)
        {
            string collection = GetCollectionName(Gender.Female, pack);
            string ymtPath = Path.Combine(sourceRoot, $"clothing_addon_{pack}", "stream", collection + ".ymt");
            string componentDirectory = Path.Combine(
                sourceRoot,
                $"clothing_addon_{pack}",
                "stream",
                collection,
                sourceComponent.Code);
            if (!File.Exists(ymtPath) || !Directory.Exists(componentDirectory))
            {
                continue;
            }

            MCPVDrawblData[] drawables = GetDrawables(LoadPedFile(ymtPath), sourceComponent.Slot) ?? [];
            for (int index = 0; index < drawables.Length; index++)
            {
                MCPVDrawblData drawable = drawables[index];
                if (drawable.NumAlternatives != 0 || drawable.Data.clothData.ownsCloth != 0)
                {
                    continue;
                }

                string modelPrefix = $"{collection}^{sourceComponent.Code}_{index:000}_";
                string? modelPath = Directory.EnumerateFiles(componentDirectory, "*.ydd")
                    .FirstOrDefault(path => Path.GetFileName(path).StartsWith(modelPrefix, StringComparison.OrdinalIgnoreCase));
                string texturePrefix = $"{collection}^{sourceComponent.Code}_diff_{index:000}_";
                int textureCount = Directory.EnumerateFiles(componentDirectory, "*.ytd")
                    .Count(path => Path.GetFileName(path).StartsWith(texturePrefix, StringComparison.OrdinalIgnoreCase));
                if (modelPath != null && textureCount > 0 && textureCount == (drawable.TexData?.Length ?? 0))
                {
                    return new ClothingEntry(
                        modelPath,
                        new FileInfo(modelPath).Length,
                        Gender.Female,
                        sourceComponent,
                        pack,
                        index);
                }
            }
        }

        throw new InvalidDataException("No safe BERD fixture was found for duplicate testing.");
    }

    private static bool ComponentInfoMatches(MCComponentInfo? expected, MCComponentInfo? actual)
    {
        if (expected == null)
        {
            return actual != null;
        }
        if (actual == null)
        {
            return false;
        }

        CComponentInfo normalized = actual.Data;
        normalized.pedXml_compIdx = expected.Data.pedXml_compIdx;
        normalized.pedXml_drawblIdx = expected.Data.pedXml_drawblIdx;
        return normalized.Equals(expected.Data);
    }

    private static string FormatTextureData(IEnumerable<CPVTextureData>? textures) =>
        string.Join(" ", (textures ?? []).Select(texture =>
            $"[{texture.texId},{texture.distribution},{texture.Unused0}]"));

    internal static bool AssetSelfTest(string modelPath, IReadOnlyList<string> texturePaths)
    {
        bool modelValid;
        if (Path.GetExtension(modelPath).Equals(".ydr", StringComparison.OrdinalIgnoreCase))
        {
            modelValid = LoadYdr(modelPath).Drawable != null;
        }
        else
        {
            modelValid = (LoadYdd(modelPath).DrawableDict?.Drawables?.data_items?.Length ?? 0) == 1;
        }
        return modelValid && texturePaths.All(path =>
            (LoadYtd(path).TextureDict?.Textures?.data_items?.Length ?? 0) == 1);
    }

    internal static string CompatibilityImportTest(
        string sourceRoot,
        string fixtureRoot,
        Gender gender,
        ComponentDefinition component,
        string modelPath,
        IReadOnlyList<string> texturePaths)
    {
        for (int pack = 1; pack <= RomanPacks.Length; pack++)
        {
            string collection = GetCollectionName(gender, pack);
            string sourceYmt = Path.Combine(sourceRoot, $"clothing_addon_{pack}", "stream", collection + ".ymt");
            if (!File.Exists(sourceYmt)) continue;
            string targetYmt = Path.Combine(fixtureRoot, $"clothing_addon_{pack}", "stream", collection + ".ymt");
            Directory.CreateDirectory(Path.GetDirectoryName(targetYmt)!);
            File.Copy(sourceYmt, targetYmt, false);
        }

        ClothingImportPlan plan = CreatePlan(fixtureRoot, gender, component, modelPath, texturePaths, false);
        Import(plan);
        return plan.YmtPath;
    }

    private static byte[] DecompressResource(string path, uint version)
    {
        byte[] data = File.ReadAllBytes(path);
        RpfFile.CreateResourceFileEntry(ref data, version);
        return ResourceBuilder.Decompress(data);
    }

    private static byte[] BuildModel(ClothingImportPlan plan)
    {
        byte[] sourceBytes = File.ReadAllBytes(plan.ModelPath);
        Drawable drawable;
        if (Path.GetExtension(plan.ModelPath).Equals(".ydr", StringComparison.OrdinalIgnoreCase))
        {
            YdrFile ydr = LoadYdr(plan.ModelPath);
            drawable = ydr.Drawable ?? throw new InvalidDataException("The YDR does not contain a drawable.");
        }
        else
        {
            YddFile sourceYdd = LoadYdd(plan.ModelPath);
            Drawable[] drawables = sourceYdd.DrawableDict?.Drawables?.data_items ?? [];
            if (drawables.Length != 1)
            {
                throw new InvalidDataException($"Clothing YDD import requires exactly one drawable; this file contains {drawables.Length}.");
            }
            drawable = drawables[0];
            return HasResourceHeader(sourceBytes) ? sourceBytes : sourceYdd.Save();
        }

        string modelName = string.IsNullOrWhiteSpace(drawable.Name)
            ? $"{plan.Component.Code}_{plan.PackDrawableIndex:000}_{(plan.HasSkin ? "r" : "u")}"
            : drawable.Name;
        var dictionary = new DrawableDictionary
        {
            Hashes = [JenkHash.GenHash(modelName.ToLowerInvariant())],
            Drawables = new ResourcePointerArray64<Drawable> { data_items = [drawable] }
        };
        return new YddFile { DrawableDict = dictionary }.Save();
    }

    private static byte[] BuildDuplicateModel(
        string sourcePath,
        ComponentDefinition targetComponent,
        string targetModelName,
        string targetDiffuseName)
    {
        YddFile ydd;
        DrawableDictionary dictionary;
        if (Path.GetExtension(sourcePath).Equals(".ydr", StringComparison.OrdinalIgnoreCase))
        {
            Drawable drawable = LoadYdr(sourcePath).Drawable ??
                throw new InvalidDataException("The source YDR contains no drawable.");
            dictionary = new DrawableDictionary
            {
                Drawables = new ResourcePointerArray64<Drawable> { data_items = [drawable] }
            };
            ydd = new YddFile { DrawableDict = dictionary };
        }
        else
        {
            ydd = LoadYdd(sourcePath);
            dictionary = ydd.DrawableDict ??
                throw new InvalidDataException("The source YDD has no drawable dictionary.");
        }
        Drawable[] drawables = dictionary.Drawables?.data_items ?? [];
        if (drawables.Length != 1)
        {
            throw new InvalidDataException($"Clothing YDD duplication requires exactly one drawable; this file contains {drawables.Length}.");
        }

        dictionary.Hashes = [JenkHash.GenHash(targetModelName.ToLowerInvariant())];
        bool convertHairShader = targetComponent.Code is not ("berd" or "hair");
        foreach (Drawable drawable in drawables)
        {
            drawable.Name = targetModelName;
            TextureBase[] diffuseTextures = GetDiffuseTextures(drawable).ToArray();
            if (diffuseTextures.Length == 0)
            {
                throw new InvalidDataException("The source drawable has no DiffuseSampler texture reference.");
            }
            foreach (TextureBase texture in diffuseTextures)
            {
                texture.Name = targetDiffuseName;
                texture.NameHash = JenkHash.GenHash(targetDiffuseName.ToLowerInvariant());
            }

            ShaderFX[] shaders = drawable.ShaderGroup?.Shaders?.data_items ?? [];
            HashSet<ushort> suppressedShaderIndexes = convertHairShader
                ? FindSuppressedHairShaders(drawable)
                : [];
            foreach (ShaderFX shader in shaders)
            {
                if (!convertHairShader ||
                    (shader.Name.Hash != PedHairSpiked && shader.FileName.Hash != PedHairSpikedFile))
                {
                    continue;
                }

                ShaderParametersBlock parameters = shader.ParametersList ??
                    throw new InvalidDataException("The ped_hair_spiked shader has no parameter block.");
                int orderIndex = Array.FindIndex(parameters.Hashes, hash => (uint)hash == HairOrderNumber);
                if (orderIndex < 0)
                {
                    throw new InvalidDataException("The ped_hair_spiked shader is missing its OrderNumber parameter.");
                }

                byte removedOffset = parameters.Parameters[orderIndex].Unknown_1h;
                parameters.Parameters = parameters.Parameters.Where((_, index) => index != orderIndex).ToArray();
                parameters.Hashes = parameters.Hashes.Where((_, index) => index != orderIndex).ToArray();
                foreach (ShaderParameter parameter in parameters.Parameters.Where(parameter =>
                    parameter.DataType != 0 && parameter.Unknown_1h > removedOffset))
                {
                    parameter.Unknown_1h--;
                }

                parameters.Count = parameters.Parameters.Length;
                shader.Name = PedHairCutoutAlpha;
                shader.FileName = PedHairCutoutAlphaFile;
                shader.ParameterCount = checked((byte)parameters.Count);
                shader.ParameterSize = parameters.ParametersSize;
                shader.ParameterDataSize = parameters.ParametersDataSize;
                shader.TextureParametersCount = parameters.TextureParamsCount;
            }

            if (suppressedShaderIndexes.Count > 0 && drawable.DrawableModels is not null)
            {
                drawable.DrawableModels.High = RemoveGeometriesUsingShaders(drawable.DrawableModels.High, suppressedShaderIndexes);
                drawable.DrawableModels.Med = RemoveGeometriesUsingShaders(drawable.DrawableModels.Med, suppressedShaderIndexes);
                drawable.DrawableModels.Low = RemoveGeometriesUsingShaders(drawable.DrawableModels.Low, suppressedShaderIndexes);
                drawable.DrawableModels.VLow = RemoveGeometriesUsingShaders(drawable.DrawableModels.VLow, suppressedShaderIndexes);
                drawable.DrawableModels.Extra = RemoveGeometriesUsingShaders(drawable.DrawableModels.Extra, suppressedShaderIndexes);
            }
        }

        return ydd.Save();
    }

    private static IEnumerable<TextureBase> GetDiffuseTextures(Drawable drawable)
    {
        foreach (ShaderFX shader in drawable.ShaderGroup?.Shaders?.data_items ?? [])
        {
            ShaderParametersBlock? parameters = shader.ParametersList;
            if (parameters == null) continue;
            for (int index = 0; index < parameters.Hashes.Length; index++)
            {
                if ((uint)parameters.Hashes[index] == DiffuseSampler &&
                    parameters.Parameters[index].Data is TextureBase texture)
                {
                    yield return texture;
                }
            }
        }
    }

    private static HashSet<ushort> FindSuppressedHairShaders(Drawable drawable)
    {
        var result = new HashSet<ushort>();
        ShaderFX[] shaders = drawable.ShaderGroup?.Shaders?.data_items ?? [];
        for (ushort shaderIndex = 0; shaderIndex < shaders.Length; shaderIndex++)
        {
            ShaderFX shader = shaders[shaderIndex];
            if (shader.Name.Hash != PedHairSpiked && shader.FileName.Hash != PedHairSpikedFile)
            {
                continue;
            }

            ShaderParametersBlock parameters = shader.ParametersList ??
                throw new InvalidDataException("The ped_hair_spiked shader has no parameter block.");
            int orderIndex = Array.FindIndex(parameters.Hashes, hash => (uint)hash == HairOrderNumber);
            if (orderIndex < 0)
            {
                throw new InvalidDataException("The ped_hair_spiked shader is missing its OrderNumber parameter.");
            }
            if (parameters.Parameters[orderIndex].Data is not SharpDX.Vector4 orderNumber)
            {
                throw new InvalidDataException("The ped_hair_spiked OrderNumber parameter has an invalid value.");
            }
            if (orderNumber.X > 0)
            {
                result.Add(shaderIndex);
            }
        }
        return result;
    }

    private static int CountGeometriesUsingShaders(Drawable drawable, HashSet<ushort> shaderIndexes) =>
        EnumerateModels(drawable).Sum(model =>
            (model.ShaderMapping ?? []).Count(shaderIndexes.Contains));

    private static IEnumerable<DrawableModel> EnumerateModels(Drawable drawable)
    {
        if (drawable.DrawableModels is null)
        {
            yield break;
        }

        foreach (DrawableModel[] models in new[]
        {
            drawable.DrawableModels.High,
            drawable.DrawableModels.Med,
            drawable.DrawableModels.Low,
            drawable.DrawableModels.VLow,
            drawable.DrawableModels.Extra
        }.Where(models => models is not null))
        {
            foreach (DrawableModel model in models)
            {
                yield return model;
            }
        }
    }

    private static DrawableModel[]? RemoveGeometriesUsingShaders(
        DrawableModel[]? models,
        HashSet<ushort> shaderIndexes)
    {
        if (models is null)
        {
            return null;
        }

        var keptModels = new List<DrawableModel>(models.Length);
        foreach (DrawableModel model in models)
        {
            DrawableGeometry[] geometries = model.Geometries ?? [];
            ushort[] mappings = model.ShaderMapping ?? [];
            if (geometries.Length != mappings.Length)
            {
                throw new InvalidDataException("A drawable model has mismatched geometry and shader mapping counts.");
            }

            int[] keptIndexes = Enumerable.Range(0, geometries.Length)
                .Where(index => !shaderIndexes.Contains(mappings[index]))
                .ToArray();
            if (keptIndexes.Length == 0)
            {
                continue;
            }

            model.Geometries = keptIndexes.Select(index => geometries[index]).ToArray();
            model.ShaderMapping = keptIndexes.Select(index => mappings[index]).ToArray();
            model.GeometriesCount1 = checked((ushort)keptIndexes.Length);
            model.GeometriesCount2 = model.GeometriesCount1;
            model.GeometriesCount3 = model.GeometriesCount1;
            AABB_s[] bounds = model.BoundsData ?? [];
            bool hasOverallBounds = geometries.Length > 1 && bounds.Length == geometries.Length + 1;
            AABB_s[] keptBounds = keptIndexes
                .Select(index => bounds[hasOverallBounds ? index + 1 : index])
                .ToArray();
            model.BoundsData = keptBounds.Length > 1 && hasOverallBounds
                ? [bounds[0], .. keptBounds]
                : keptBounds;
            keptModels.Add(model);
        }
        return keptModels.Count == 0 ? null : keptModels.ToArray();
    }

    private static byte[] BuildTexture(string sourcePath)
    {
        byte[] sourceBytes = File.ReadAllBytes(sourcePath);
        YtdFile ytd = LoadYtd(sourcePath);
        Texture[] textures = ytd.TextureDict?.Textures?.data_items ?? [];
        if (textures.Length != 1)
        {
            throw new InvalidDataException($"Each clothing YTD must contain exactly one texture; {Path.GetFileName(sourcePath)} contains {textures.Length}.");
        }

        return HasResourceHeader(sourceBytes) ? sourceBytes : ytd.Save();
    }

    private static byte[] BuildDuplicateTexture(
        string sourcePath,
        string? targetName,
        bool optimizeCompression,
        out TextureFormat format) => SaveTexture(PrepareTexture(sourcePath, optimizeCompression), targetName, out format);

    private static YtdFile PrepareTexture(string sourcePath, bool optimizeCompression)
    {
        YtdFile ytd = LoadYtd(sourcePath);
        TextureDictionary dictionary = ytd.TextureDict ??
            throw new InvalidDataException($"Texture dictionary missing from {Path.GetFileName(sourcePath)}.");
        Texture[] textures = dictionary.Textures?.data_items ?? [];
        if (textures.Length != 1)
        {
            throw new InvalidDataException($"Each clothing YTD must contain exactly one texture; {Path.GetFileName(sourcePath)} contains {textures.Length}.");
        }

        Texture texture = textures[0];
        if (optimizeCompression && (texture.Width > MaxTextureDimension || texture.Height > MaxTextureDimension ||
            !IsBlockCompressed(texture.Format)))
        {
            try { OptimizeTexture(texture); }
            catch (NotSupportedException) { /* The saved asset's QC report identifies formats we could not optimize. */ }
        }
        return ytd;
    }

    private static byte[] SaveTexture(YtdFile ytd, string? targetName, out TextureFormat format)
    {
        TextureDictionary dictionary = ytd.TextureDict;
        Texture texture = dictionary.Textures.data_items[0];
        if (targetName != null)
        {
            texture.Name = targetName;
            texture.NameHash = JenkHash.GenHash(targetName.ToLowerInvariant());
        }
        format = texture.Format;
        dictionary.BuildFromTextureList([texture]);
        return ytd.Save();
    }

    private static void OptimizeTexture(Texture texture)
    {
        using var sourceDds = new MemoryStream(DDSIO.GetDDSFile(texture));
        ColorRgba32[] pixels = new BcDecoder().Decode(DdsFile.Load(sourceDds));
        bool usesAlpha = pixels.Any(pixel => pixel.a < 255);
        var rgba = new byte[pixels.Length * 4];
        for (int index = 0; index < pixels.Length; index++)
        {
            rgba[index * 4] = pixels[index].r;
            rgba[index * 4 + 1] = pixels[index].g;
            rgba[index * 4 + 2] = pixels[index].b;
            rgba[index * 4 + 3] = pixels[index].a;
        }

        CompressionFormat compression = usesAlpha ? CompressionFormat.Bc3 : CompressionFormat.Bc1;
        var encoder = new BcEncoder(compression)
        {
            OutputOptions =
            {
                Format = compression,
                GenerateMipMaps = true,
                Quality = CompressionQuality.Balanced,
                DdsPreferDxt10Header = false
            }
        };
        int width = texture.Width;
        int height = texture.Height;
        if (Math.Max(width, height) > MaxTextureDimension)
        {
            double scale = (double)MaxTextureDimension / Math.Max(width, height);
            int resizedWidth = Math.Max(1, (int)Math.Round(width * scale));
            int resizedHeight = Math.Max(1, (int)Math.Round(height * scale));
            using var source = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using var resized = new SKBitmap(new SKImageInfo(resizedWidth, resizedHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            System.Runtime.InteropServices.Marshal.Copy(rgba, 0, source.GetPixels(), rgba.Length);
            if (!source.ScalePixels(resized, new SKSamplingOptions(SKCubicResampler.Mitchell)))
                throw new InvalidDataException($"Could not resize texture {texture.Name}.");
            rgba = resized.Bytes;
            width = resizedWidth;
            height = resizedHeight;
        }

        DdsFile dds = encoder.EncodeToDds(rgba, width, height, PixelFormat.Rgba32);
        using var output = new MemoryStream();
        dds.Write(output);
        Texture converted = DDSIO.GetTexture(output.ToArray()) ??
            throw new InvalidDataException($"Could not convert texture {texture.Name} to {(usesAlpha ? "DXT5" : "DXT1")}.");
        texture.Format = converted.Format;
        texture.Width = converted.Width;
        texture.Height = converted.Height;
        texture.Stride = converted.Stride;
        texture.Levels = converted.Levels;
        texture.Data = converted.Data;
    }

    private static bool IsBlockCompressed(TextureFormat format) => format is
        TextureFormat.D3DFMT_DXT1 or TextureFormat.D3DFMT_DXT3 or TextureFormat.D3DFMT_DXT5 or
        TextureFormat.D3DFMT_ATI1 or TextureFormat.D3DFMT_ATI2 or TextureFormat.D3DFMT_BC7;

    private static string FormatName(TextureFormat format) => format switch
    {
        TextureFormat.D3DFMT_DXT1 => "DXT1 / OPAQUE",
        TextureFormat.D3DFMT_DXT5 => "DXT5 / ALPHA",
        _ => format.ToString().Replace("D3DFMT_", string.Empty, StringComparison.Ordinal)
    };

    private static byte[] AppendComponentDrawable(
        PedFile ped,
        string collectionName,
        string collectionDirectory,
        int componentId,
        bool hasSkin,
        IReadOnlyList<string> texturePaths,
        MCPVDrawblData? drawableTemplate = null,
        MCComponentInfo? componentInfoTemplate = null) => RebuildComponent(
            ped,
            collectionName,
            collectionDirectory,
            componentId,
            hasSkin,
            texturePaths,
            drawableTemplate,
            componentInfoTemplate,
            null,
            null,
            null,
            null,
            null);

    private static byte[] ReplaceComponentDrawable(
        PedFile ped,
        string collectionName,
        string collectionDirectory,
        int componentId,
        int drawableIndex,
        bool hasSkin,
        IReadOnlyList<string> texturePaths,
        MCPVDrawblData? drawableTemplate = null,
        MCComponentInfo? componentInfoTemplate = null) => RebuildComponent(
            ped,
            collectionName,
            collectionDirectory,
            componentId,
            hasSkin,
            texturePaths,
            drawableTemplate,
            componentInfoTemplate,
            null,
            null,
            drawableIndex,
            null,
            null);

    private static byte[] AppendComponentTexture(
        PedFile ped,
        string collectionName,
        string collectionDirectory,
        int componentId,
        int drawableIndex,
        string textureSuffix) => RebuildComponent(
            ped,
            collectionName,
            collectionDirectory,
            componentId,
            false,
            [],
            null,
            null,
            drawableIndex,
            textureSuffix,
            null,
            null,
            null);

    private static byte[] AppendPropTexture(
        PedFile ped,
        string collectionName,
        string collectionDirectory,
        int anchorId,
        int propId) => RebuildComponent(
            ped,
            collectionName,
            collectionDirectory,
            0,
            false,
            [],
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            anchorId,
            propId);

    private static byte[] AppendPropDrawable(
        PedFile ped,
        string collectionName,
        string collectionDirectory,
        int anchorId,
        int propId,
        int textureCount,
        CPedPropMetaData template) => RebuildComponent(
            ped,
            collectionName,
            collectionDirectory,
            0,
            false,
            [],
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            anchorId,
            propId,
            textureCount,
            template);

    private static byte[] UpdateComponentSettings(
        PedFile ped,
        string collectionName,
        string collectionDirectory,
        int componentId,
        int drawableIndex,
        float? heelHeight,
        uint audioHash,
        uint flags) => RebuildComponent(
            ped,
            collectionName,
            collectionDirectory,
            componentId,
            false,
            [],
            null,
            null,
            null,
            null,
            null,
            drawableIndex,
            heelHeight,
            componentAudioHash: audioHash,
            componentFlags: flags);

    private static byte[] RebuildComponent(
        PedFile ped,
        string collectionName,
        string collectionDirectory,
        int componentId,
        bool hasSkin,
        IReadOnlyList<string> texturePaths,
        MCPVDrawblData? drawableTemplate,
        MCComponentInfo? componentInfoTemplate,
        int? textureTargetIndex,
        string? textureSuffix,
        int? replacementTargetIndex,
        int? componentInfoTargetIndex,
        float? heelHeight,
        int? propAnchorId = null,
        int? propTargetIndex = null,
        int? propAppendAnchorId = null,
        int? propAppendId = null,
        int propTextureCount = 0,
        CPedPropMetaData? propTemplate = null,
        uint? componentAudioHash = null,
        uint? componentFlags = null)
    {
        MCPedVariationInfo source = ped.VariationInfo ?? throw new InvalidDataException("The target YMT has no ped variation data.");
        MCPVComponentData[] sourceComponents = source.ComponentData3 ?? [];
        byte[] componentIndices = source.ComponentIndices?.ToArray() ?? Enumerable.Repeat((byte)255, 12).ToArray();
        bool updatePropTexture = propAnchorId != null && propTargetIndex != null;
        bool appendProp = propAppendAnchorId != null && propAppendId != null;
        bool changeProp = updatePropTexture || appendProp;
        int targetComponentIndex = changeProp ? -1 : componentIndices[componentId];
        bool createComponent = !changeProp && targetComponentIndex == 255;
        if (createComponent)
        {
            targetComponentIndex = sourceComponents.Length;
            componentIndices[componentId] = checked((byte)targetComponentIndex);
        }

        var mb = new MetaBuilder();
        mb.EnsureBlock(MetaName.CPedVariationInfo);
        var rebuiltComponents = new List<CPVComponentData>();
        int componentCount = sourceComponents.Length + (createComponent ? 1 : 0);
        for (int componentIndex = 0; componentIndex < componentCount; componentIndex++)
        {
            MCPVComponentData? existingComponent = componentIndex < sourceComponents.Length ? sourceComponents[componentIndex] : null;
            var drawables = new List<CPVDrawblData>();
            if (existingComponent?.DrawblData3 != null)
            {
                for (int drawableIndex = 0; drawableIndex < existingComponent.DrawblData3.Length; drawableIndex++)
                {
                    MCPVDrawblData existingDrawable = existingComponent.DrawblData3[drawableIndex];
                    if (componentIndex == targetComponentIndex && replacementTargetIndex == drawableIndex)
                    {
                        CPVDrawblData replacement = drawableTemplate?.Data ?? new CPVDrawblData { propMask = (byte)(hasSkin ? 17 : 1) };
                        replacement.aTexData = AddTextureDataArray(mb, CreateTextureData(texturePaths, hasSkin));
                        drawables.Add(replacement);
                        continue;
                    }
                    CPVDrawblData data = existingDrawable.Data;
                    IEnumerable<CPVTextureData> textures = existingDrawable.TexData ?? [];
                    if (componentIndex == targetComponentIndex && textureTargetIndex == drawableIndex)
                    {
                        textures = textures.Append(new CPVTextureData
                        {
                            texId = GetTextureId(textureSuffix!),
                            distribution = 255
                        });
                    }
                    data.aTexData = AddTextureDataArray(mb, textures);
                    drawables.Add(data);
                }
            }

            if (!changeProp && componentIndex == targetComponentIndex && textureTargetIndex == null &&
                replacementTargetIndex == null && componentInfoTargetIndex == null)
            {
                CPVTextureData[] textureData = CreateTextureData(texturePaths, hasSkin);
                CPVDrawblData drawable = drawableTemplate?.Data ?? new CPVDrawblData
                {
                    propMask = (byte)(hasSkin ? 17 : 1)
                };
                drawable.aTexData = AddTextureDataArray(mb, textureData);
                drawables.Add(drawable);
            }

            CPVComponentData componentData = existingComponent?.Data ?? new CPVComponentData();
            bool changesComponentData = !changeProp && componentIndex == targetComponentIndex && componentInfoTargetIndex == null;
            componentData.numAvailTex = changesComponentData
                ? unchecked((byte)drawables.Sum(drawable => GetArrayLength(drawable.aTexData)))
                : existingComponent?.Data.numAvailTex ?? unchecked((byte)drawables.Sum(drawable => GetArrayLength(drawable.aTexData)));
            componentData.aDrawblData3 = mb.AddItemArrayPtr(MetaName.CPVDrawblData, drawables.ToArray());
            rebuiltComponents.Add(componentData);
        }

        var root = source.Data;
        var availableComponents = new ArrayOfBytes12
        {
            b00 = componentIndices[0],
            b01 = componentIndices[1],
            b02 = componentIndices[2],
            b03 = componentIndices[3],
            b04 = componentIndices[4],
            b05 = componentIndices[5],
            b06 = componentIndices[6],
            b07 = componentIndices[7],
            b08 = componentIndices[8],
            b09 = componentIndices[9],
            b10 = componentIndices[10],
            b11 = componentIndices[11]
        };
        root.availComp = availableComponents;
        root.aComponentData3 = mb.AddItemArrayPtr(MetaName.CPVComponentData, rebuiltComponents.ToArray());
        root.aSelectionSets = mb.AddItemArrayPtr(MetaName.CPedSelectionSet, source.SelectionSets?.Select(item => item.Data).ToArray() ?? []);

        var componentInfos = source.CompInfos?.Select(item => item.Data).ToList() ?? [];
        if (componentInfoTargetIndex != null)
        {
            int infoIndex = componentInfos.FindIndex(info =>
                info.pedXml_compIdx == componentId && info.pedXml_drawblIdx == componentInfoTargetIndex);
            CComponentInfo info = infoIndex >= 0 ? componentInfos[infoIndex] : new CComponentInfo
            {
                pedXml_audioID = JenkHash.GenHash("none"),
                pedXml_audioID2 = JenkHash.GenHash("none"),
                pedXml_compIdx = checked((byte)componentId),
                pedXml_drawblIdx = checked((byte)componentInfoTargetIndex.Value)
            };
            ArrayOfFloats5 expressionMods = info.pedXml_expressionMods;
            if (heelHeight is not null) expressionMods.f4 = heelHeight.Value;
            info.pedXml_expressionMods = expressionMods;
            if (componentAudioHash is not null) info.pedXml_audioID = componentAudioHash.Value;
            if (componentFlags is not null) info.flags = componentFlags.Value;
            if (infoIndex >= 0) componentInfos[infoIndex] = info;
            else componentInfos.Add(info);
        }
        else if (replacementTargetIndex != null)
        {
            componentInfos.RemoveAll(info =>
                info.pedXml_compIdx == componentId && info.pedXml_drawblIdx == replacementTargetIndex);
        }
        if (!changeProp && textureTargetIndex == null && componentInfoTargetIndex == null)
        {
            CComponentInfo componentInfo = componentInfoTemplate?.Data ?? new CComponentInfo
            {
                pedXml_audioID = JenkHash.GenHash("none"),
                pedXml_audioID2 = JenkHash.GenHash("none")
            };
            componentInfo.pedXml_compIdx = (byte)componentId;
            componentInfo.pedXml_drawblIdx = checked((byte)(replacementTargetIndex ?? (GetDrawables(ped, componentId)?.Length ?? 0)));
            componentInfos.Add(componentInfo);
        }
        root.compInfos = mb.AddItemArrayPtr(MetaName.CComponentInfo, componentInfos.ToArray());

        CPedPropInfo propInfo = source.PropInfo?.Data ?? new CPedPropInfo();
        var props = new List<CPedPropMetaData>();
        foreach (MCPedPropMetaData wrapper in source.PropInfo?.PropMetaData ?? [])
        {
            CPedPropMetaData data = wrapper.Data;
            IEnumerable<CPedPropTexData> textures = wrapper.TexData ?? [];
            if (updatePropTexture && data.anchorId == propAnchorId && data.propId == propTargetIndex)
            {
                int textureCount = wrapper.TexData?.Length ?? 0;
                textures = textures.Append(new CPedPropTexData
                {
                    texId = checked((byte)textureCount),
                    distribution = 255
                });
            }
            data.texData = mb.AddItemArrayPtr(MetaName.CPedPropTexData, textures.ToArray());
            props.Add(data);
        }
        if (appendProp)
        {
            CPedPropMetaData data = propTemplate ?? new CPedPropMetaData();
            data.anchorId = checked((byte)propAppendAnchorId!.Value);
            data.propId = checked((byte)propAppendId!.Value);
            data.texData = mb.AddItemArrayPtr(MetaName.CPedPropTexData, Enumerable.Range(0, propTextureCount)
                .Select(index => new CPedPropTexData { texId = checked((byte)index), distribution = 255 })
                .ToArray());
            props.Add(data);
        }
        propInfo.numAvailProps = checked((byte)props.Count);
        propInfo.aPropMetaData = mb.AddItemArrayPtr(MetaName.CPedPropMetaData, props.ToArray());

        var anchors = new List<CAnchorProps>();
        foreach (MCAnchorProps wrapper in source.PropInfo?.Anchors ?? [])
        {
            CAnchorProps data = wrapper.Data;
            byte[] values = wrapper.Props ?? [];
            if (appendProp && (int)data.anchor == propAppendAnchorId)
            {
                values = [.. values, checked((byte)propTextureCount)];
            }
            data.props = mb.AddByteArrayPtr(values);
            anchors.Add(data);
        }
        if (appendProp && !anchors.Any(item => (int)item.anchor == propAppendAnchorId))
        {
            anchors.Add(new CAnchorProps
            {
                anchor = (eAnchorPoints)propAppendAnchorId!.Value,
                props = mb.AddByteArrayPtr([checked((byte)propTextureCount)])
            });
        }
        propInfo.aAnchors = mb.AddItemArrayPtr(MetaName.CAnchorProps, anchors.ToArray());
        root.propInfo = propInfo;

        mb.AddItem(MetaName.CPedVariationInfo, root);
        mb.AddStructureInfo(MetaName.CPedVariationInfo);
        mb.AddStructureInfo(MetaName.CPedPropInfo);
        mb.AddStructureInfo(MetaName.CPedPropTexData);
        mb.AddStructureInfo(MetaName.CAnchorProps);
        mb.AddStructureInfo(MetaName.CComponentInfo);
        mb.AddStructureInfo(MetaName.CPVComponentData);
        mb.AddStructureInfo(MetaName.CPVDrawblData);
        mb.AddStructureInfo(MetaName.CPVDrawblData__CPVClothComponentData);
        mb.AddStructureInfo(MetaName.CPVTextureData);
        mb.AddStructureInfo(MetaName.CPedPropMetaData);
        mb.AddEnumInfo(MetaName.ePedVarComp);
        mb.AddEnumInfo(MetaName.eAnchorPoints);
        mb.AddEnumInfo(MetaName.ePropRenderFlags);
        Meta meta = mb.GetMeta();
        meta.Name = string.IsNullOrWhiteSpace(ped.Meta?.Name) ? collectionName : ped.Meta.Name;
        byte[] bytes = ResourceBuilder.Build(meta, 2);
        if (changeProp)
        {
            bytes = MergePropXml(
                ped,
                bytes,
                (propAppendAnchorId ?? propAnchorId)!.Value,
                (propAppendId ?? propTargetIndex)!.Value,
                appendProp);
        }
        else if (componentInfoTargetIndex != null)
        {
            bytes = MergeComponentInfoXml(ped, bytes, componentId, componentInfoTargetIndex.Value);
        }
        else if (!changeProp && componentInfoTargetIndex == null)
        {
            CPVTextureData[] expectedTextures = textureTargetIndex != null
                ? [new CPVTextureData { texId = GetTextureId(textureSuffix!), distribution = 255 }]
                : CreateTextureData(texturePaths, hasSkin);
            bytes = MergeComponentXml(
                ped,
                bytes,
                componentId,
                textureTargetIndex,
                replacementTargetIndex,
                expectedTextures);
        }
        string verificationXml = MetaXml.GetXml(RpfFile.GetResourceFile<PedFile>(bytes)?.Meta);
        if (!verificationXml.Contains("<CPedVariationInfo", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Generated YMT has an invalid metadata root.");
        }
        return bytes;
    }

    private static byte[] MergePropXml(PedFile source, byte[] candidateBytes, int anchorId, int propId, bool append)
    {
        PedFile candidate = RpfFile.GetResourceFile<PedFile>(candidateBytes)
            ?? throw new InvalidDataException("Generated YMT could not be read back.");
        XmlDocument sourceXml = new();
        sourceXml.LoadXml(MetaXml.GetXml(source.Meta));
        XmlDocument candidateXml = new();
        candidateXml.LoadXml(MetaXml.GetXml(candidate.Meta));
        XmlNode? sourcePropInfo = sourceXml.SelectSingleNode("/CPedVariationInfo/propInfo");
        XmlNode candidatePropInfo = candidateXml.SelectSingleNode("/CPedVariationInfo/propInfo")
            ?? throw new InvalidDataException("The generated YMT prop metadata was not found.");
        if (sourcePropInfo == null)
        {
            if (!append) throw new InvalidDataException("The source YMT prop metadata was not found.");
            XmlNode root = sourceXml.DocumentElement!;
            root.InsertBefore(sourceXml.ImportNode(candidatePropInfo, true), root.SelectSingleNode("dlcName"));
            return XmlMeta.GetRSCData(sourceXml);
        }

        string selector = $"aPropMetaData/Item[anchorId/@value='{anchorId}' and propId/@value='{propId}']";
        XmlNode candidateProp = candidatePropInfo.SelectSingleNode(selector)
            ?? throw new InvalidDataException("The generated YMT prop entry was not found.");
        XmlNode sourceProps = sourcePropInfo.SelectSingleNode("aPropMetaData")
            ?? throw new InvalidDataException("The source YMT prop array was not found.");
        XmlNode? sourceProp = sourcePropInfo.SelectSingleNode(selector);
        if (append)
        {
            if (sourceProp != null) throw new InvalidDataException("The generated prop ID already exists in the source YMT.");
            sourceProps.AppendChild(sourceXml.ImportNode(candidateProp, true));
            // YMTEditor resets prop IDs whenever the anchor changes. Keep each category together.
            XmlNode[] orderedProps = sourceProps.SelectNodes("Item")!.Cast<XmlNode>()
                .OrderBy(item => int.Parse(item.SelectSingleNode("anchorId")!.Attributes!["value"]!.Value))
                .ThenBy(item => int.Parse(item.SelectSingleNode("propId")!.Attributes!["value"]!.Value))
                .ToArray();
            foreach (XmlNode prop in orderedProps) sourceProps.AppendChild(prop);
        }
        else
        {
            if (sourceProp == null) throw new InvalidDataException("The source YMT prop entry was not found.");
            XmlNode sourceTextures = sourceProp.SelectSingleNode("texData")
                ?? throw new InvalidDataException("The source YMT prop texture array was not found.");
            XmlNodeList? candidateTextures = candidateProp.SelectNodes("texData/Item");
            int existingCount = sourceTextures.SelectNodes("Item")?.Count ?? 0;
            if (candidateTextures == null || candidateTextures.Count != existingCount + 1)
                throw new InvalidDataException("The generated YMT prop texture count changed unexpectedly.");
            sourceTextures.AppendChild(sourceXml.ImportNode(candidateTextures[existingCount]!, true));
        }

        if (append)
        {
            XmlElement sourceCount = sourcePropInfo.SelectSingleNode("numAvailProps") as XmlElement
                ?? throw new InvalidDataException("The source YMT prop count was not found.");
            XmlElement candidateCount = candidatePropInfo.SelectSingleNode("numAvailProps") as XmlElement
                ?? throw new InvalidDataException("The generated YMT prop count was not found.");
            sourceCount.SetAttribute("value", candidateCount.GetAttribute("value"));

            string anchorName = ((eAnchorPoints)anchorId).ToString();
            XmlNode candidateAnchor = candidatePropInfo.SelectNodes("aAnchors/Item")?.Cast<XmlNode>()
                .FirstOrDefault(item => item.SelectSingleNode("anchor")?.InnerText == anchorName)
                ?? throw new InvalidDataException("The generated YMT prop anchor was not found.");
            XmlNode sourceAnchors = sourcePropInfo.SelectSingleNode("aAnchors")
                ?? throw new InvalidDataException("The source YMT prop anchors were not found.");
            XmlNode? sourceAnchor = sourceAnchors.SelectNodes("Item")?.Cast<XmlNode>()
                .FirstOrDefault(item => item.SelectSingleNode("anchor")?.InnerText == anchorName);
            if (sourceAnchor == null) sourceAnchors.AppendChild(sourceXml.ImportNode(candidateAnchor, true));
            else sourceAnchors.ReplaceChild(sourceXml.ImportNode(candidateAnchor, true), sourceAnchor);
        }

        return XmlMeta.GetRSCData(sourceXml);
    }

    private static byte[] UpdatePropSettingsXml(
        PedFile source,
        int anchorId,
        int propId,
        uint audioHash,
        YmtSettings settings)
    {
        XmlDocument document = new();
        document.LoadXml(MetaXml.GetXml(source.Meta));
        XmlNode prop = FindPropXml(document, anchorId, propId)
            ?? throw new InvalidDataException("The selected prop has no matching YMT entry.");
        XmlElement audio = prop.SelectSingleNode("audioId") as XmlElement
            ?? throw new InvalidDataException("The prop audio field was not found.");
        audio.InnerText = audioHash == 0 ? string.Empty : $"hash_{audioHash:X8}";
        XmlElement expressions = prop.SelectSingleNode("expressionMods") as XmlElement
            ?? throw new InvalidDataException("The prop expression field was not found.");
        float hairScale = anchorId == 0 ? settings.HairScale : 0;
        string[] expressionValues = expressions.InnerText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string[] preservedExpressions = Enumerable.Range(0, 5)
            .Select(index => expressionValues.ElementAtOrDefault(index) ?? "0")
            .ToArray();
        if (anchorId == 0)
            preservedExpressions[0] = (-hairScale).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        expressions.InnerText = string.Join(' ', preservedExpressions);
        XmlElement renderFlags = prop.SelectSingleNode("renderFlags") as XmlElement
            ?? throw new InvalidDataException("The prop render flag field was not found.");
        renderFlags.InnerText = settings.RenderFlag == "PRF_ALPHA" ? string.Empty : settings.RenderFlag;
        XmlElement flags = prop.SelectSingleNode("propFlags") as XmlElement
            ?? throw new InvalidDataException("The prop flag field was not found.");
        flags.SetAttribute("value", settings.Flags.ToString());
        return XmlMeta.GetRSCData(document);
    }

    private static XmlNode? FindPropXml(XmlDocument document, int anchorId, int propId) =>
        document.SelectSingleNode(
            $"/CPedVariationInfo/propInfo/aPropMetaData/Item[anchorId/@value='{anchorId}' and propId/@value='{propId}']");

    private static float GetPropHairScale(PedFile ped, int anchorId, int propId)
    {
        XmlDocument document = new();
        document.LoadXml(MetaXml.GetXml(ped.Meta));
        XmlNode? prop = FindPropXml(document, anchorId, propId);
        return prop == null ? 0 : Math.Abs(ReadFirstExpression(prop));
    }

    private static string GetPropRenderFlag(PedFile ped, int anchorId, int propId)
    {
        XmlDocument document = new();
        document.LoadXml(MetaXml.GetXml(ped.Meta));
        string value = FindPropXml(document, anchorId, propId)?.SelectSingleNode("renderFlags")?.InnerText.Trim()
            ?? string.Empty;
        return value.Length == 0 ? "PRF_ALPHA" : value;
    }

    private static uint ParseAudio(string audio)
    {
        string value = audio.Trim();
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase) || value.Length == 0) return 0;
        string hex = value.StartsWith("hash_", StringComparison.OrdinalIgnoreCase) ? value[5..]
            : value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..]
            : string.Empty;
        if (hex.Length > 0 && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint hash))
            return hash;
        return JenkHash.GenHash(value.ToLowerInvariant());
    }

    private static string ResolveAudio(uint hash, ComponentDefinition component)
    {
        if (hash == 0) return "none";
        string? known = GetAudioOptions(component).FirstOrDefault(name => JenkHash.GenHash(name) == hash);
        return known ?? $"0x{hash:X8}";
    }

    private static byte[] MergeComponentXml(
        PedFile source,
        byte[] candidateBytes,
        int componentId,
        int? textureTargetIndex,
        int? replacementTargetIndex,
        IReadOnlyList<CPVTextureData> expectedTextures)
    {
        PedFile candidate = RpfFile.GetResourceFile<PedFile>(candidateBytes)
            ?? throw new InvalidDataException("Generated YMT could not be read back.");
        XmlDocument sourceXml = new();
        sourceXml.LoadXml(MetaXml.GetXml(source.Meta));
        XmlDocument candidateXml = new();
        candidateXml.LoadXml(MetaXml.GetXml(candidate.Meta));

        int sourceComponentIndex = source.VariationInfo?.ComponentIndices?[componentId] ?? 255;
        int candidateComponentIndex = candidate.VariationInfo?.ComponentIndices?[componentId] ?? 255;
        if (candidateComponentIndex == 255)
            throw new InvalidDataException("The generated YMT component index was not found.");
        XmlNode candidateComponent = candidateXml.SelectSingleNode($"/CPedVariationInfo/aComponentData3/Item[{candidateComponentIndex + 1}]")
            ?? throw new InvalidDataException("The generated YMT component was not found.");
        XmlNode candidateDrawables = candidateComponent.SelectSingleNode("aDrawblData3")
            ?? throw new InvalidDataException("The generated YMT drawable array was not found.");
        XmlNodeList generatedItems = candidateDrawables.SelectNodes("Item")
            ?? throw new InvalidDataException("The generated YMT drawables were not found.");

        if (sourceComponentIndex == 255)
        {
            XmlNode generatedDrawable = generatedItems.Cast<XmlNode>().Single();
            SetComponentTextureXml(candidateXml, generatedDrawable, expectedTextures);
            XmlNode sourceComponents = sourceXml.SelectSingleNode("/CPedVariationInfo/aComponentData3")
                ?? throw new InvalidDataException("The source YMT component array was not found.");
            sourceComponents.AppendChild(sourceXml.ImportNode(candidateComponent, true));
            XmlNode sourceAvailability = sourceXml.SelectSingleNode("/CPedVariationInfo/availComp")
                ?? throw new InvalidDataException("The source YMT component availability was not found.");
            string[] indices = sourceAvailability.InnerText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (indices.Length != 12) throw new InvalidDataException("The source YMT component availability is invalid.");
            indices[componentId] = candidateComponentIndex.ToString();
            sourceAvailability.InnerText = string.Join(' ', indices);
            AppendGeneratedComponentInfo(sourceXml, candidateXml, componentId, 0);
            return XmlMeta.GetRSCData(sourceXml);
        }

        XmlNode sourceComponent = sourceXml.SelectSingleNode($"/CPedVariationInfo/aComponentData3/Item[{sourceComponentIndex + 1}]")
            ?? throw new InvalidDataException("The source YMT component was not found.");
        XmlNode sourceDrawables = sourceComponent.SelectSingleNode("aDrawblData3")
            ?? throw new InvalidDataException("The source YMT drawable array was not found.");
        int existingCount = sourceDrawables.SelectNodes("Item")?.Count ?? 0;

        if (textureTargetIndex != null)
        {
            XmlNode sourceDrawable = sourceDrawables.SelectSingleNode($"Item[{textureTargetIndex.Value + 1}]")
                ?? throw new InvalidDataException("The source YMT drawable was not found.");
            XmlNode sourceTextures = sourceDrawable.SelectSingleNode("aTexData")
                ?? throw new InvalidDataException("The source YMT texture array was not found.");
            sourceTextures.AppendChild(CreateComponentTextureXml(sourceXml, expectedTextures.Single()));
            SetComponentTextureCount(sourceComponent, 1);
            return XmlMeta.GetRSCData(sourceXml);
        }

        if (replacementTargetIndex != null)
        {
            XmlNode sourceDrawable = sourceDrawables.SelectSingleNode($"Item[{replacementTargetIndex.Value + 1}]")
                ?? throw new InvalidDataException("The source YMT drawable was not found.");
            XmlNode generatedDrawable = generatedItems[replacementTargetIndex.Value]
                ?? throw new InvalidDataException("The generated replacement drawable was not found.");
            int oldTextureCount = sourceDrawable.SelectNodes("aTexData/Item")?.Count ?? 0;
            SetComponentTextureXml(candidateXml, generatedDrawable, expectedTextures);
            sourceDrawables.ReplaceChild(sourceXml.ImportNode(generatedDrawable, true), sourceDrawable);
            SetComponentTextureCount(sourceComponent, expectedTextures.Count - oldTextureCount);

            string selector = $"/CPedVariationInfo/compInfos/Item[pedXml_compIdx/@value='{componentId}' and pedXml_drawblIdx/@value='{replacementTargetIndex.Value}']";
            XmlNode? sourceInfo = sourceXml.SelectSingleNode(selector);
            sourceInfo?.ParentNode?.RemoveChild(sourceInfo);
            AppendGeneratedComponentInfo(sourceXml, candidateXml, componentId, replacementTargetIndex.Value);
            return XmlMeta.GetRSCData(sourceXml);
        }

        if (generatedItems.Count != existingCount + 1)
        {
            throw new InvalidDataException("The generated YMT has an unexpected drawable count.");
        }
        XmlNode appendedDrawable = generatedItems[existingCount]!;
        SetComponentTextureXml(candidateXml, appendedDrawable, expectedTextures);
        sourceDrawables.AppendChild(sourceXml.ImportNode(appendedDrawable, true));
        SetComponentTextureCount(sourceComponent, expectedTextures.Count);
        AppendGeneratedComponentInfo(sourceXml, candidateXml, componentId, existingCount);
        return XmlMeta.GetRSCData(sourceXml);
    }

    private static void SetComponentTextureXml(
        XmlDocument document,
        XmlNode drawable,
        IReadOnlyList<CPVTextureData> textures)
    {
        XmlElement textureArray = drawable.SelectSingleNode("aTexData") as XmlElement
            ?? throw new InvalidDataException("The generated YMT texture array was not found.");
        textureArray.RemoveAll();
        textureArray.SetAttribute("itemType", "CPVTextureData");
        foreach (CPVTextureData texture in textures)
            textureArray.AppendChild(CreateComponentTextureXml(document, texture));
    }

    private static XmlElement CreateComponentTextureXml(XmlDocument document, CPVTextureData texture)
    {
        XmlElement item = document.CreateElement("Item");
        XmlElement textureId = document.CreateElement("texId");
        textureId.SetAttribute("value", texture.texId.ToString());
        item.AppendChild(textureId);
        XmlElement distribution = document.CreateElement("distribution");
        distribution.SetAttribute("value", texture.distribution.ToString());
        item.AppendChild(distribution);
        return item;
    }

    private static void SetComponentTextureCount(XmlNode component, int delta)
    {
        XmlElement count = component.SelectSingleNode("numAvailTex") as XmlElement
            ?? throw new InvalidDataException("The YMT component texture count was not found.");
        int current = int.Parse(count.GetAttribute("value"));
        // GTA stores the aggregate texture count in a byte, even for collections exceeding 255 textures.
        count.SetAttribute("value", unchecked((byte)(current + delta)).ToString());
    }

    private static void AppendGeneratedComponentInfo(
        XmlDocument sourceXml,
        XmlDocument candidateXml,
        int componentId,
        int drawableIndex)
    {
        XmlNode? generatedInfo = candidateXml.SelectSingleNode(
            $"/CPedVariationInfo/compInfos/Item[pedXml_compIdx/@value='{componentId}' and pedXml_drawblIdx/@value='{drawableIndex}']");
        XmlNode? sourceInfos = sourceXml.SelectSingleNode("/CPedVariationInfo/compInfos");
        if (generatedInfo == null || sourceInfos == null)
            throw new InvalidDataException("The generated YMT component info was not found.");
        sourceInfos.AppendChild(sourceXml.ImportNode(generatedInfo, true));
    }

    private static byte[] MergeComponentInfoXml(PedFile source, byte[] candidateBytes, int componentId, int drawableIndex)
    {
        PedFile candidate = RpfFile.GetResourceFile<PedFile>(candidateBytes)
            ?? throw new InvalidDataException("Generated YMT could not be read back.");
        XmlDocument sourceXml = new();
        sourceXml.LoadXml(MetaXml.GetXml(source.Meta));
        XmlDocument candidateXml = new();
        candidateXml.LoadXml(MetaXml.GetXml(candidate.Meta));
        string selector = $"/CPedVariationInfo/compInfos/Item[pedXml_compIdx/@value='{componentId}' and pedXml_drawblIdx/@value='{drawableIndex}']";
        XmlNode? generatedInfo = candidateXml.SelectSingleNode(selector);
        XmlNode? sourceInfo = sourceXml.SelectSingleNode(selector);
        XmlNode? sourceInfos = sourceXml.SelectSingleNode("/CPedVariationInfo/compInfos");
        if (generatedInfo == null || sourceInfos == null)
        {
            throw new InvalidDataException("The generated YMT component info was not found.");
        }

        XmlNode replacement = sourceXml.ImportNode(generatedInfo, true);
        if (sourceInfo == null) sourceInfos.AppendChild(replacement);
        else sourceInfos.ReplaceChild(replacement, sourceInfo);
        return XmlMeta.GetRSCData(sourceXml);
    }

    private static Array_Structure AddTextureDataArray(MetaBuilder builder, IEnumerable<CPVTextureData>? textures) =>
        builder.AddItemArrayPtr(MetaName.CPVTextureData, (textures ?? []).ToArray());

    private static PedFile LoadPedFile(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return RpfFile.GetResourceFile<PedFile>(bytes) ?? throw new InvalidDataException("Unable to read YMT: " + path);
    }

    private static void ValidateAppendPreservesExisting(PedFile before, byte[] candidateBytes, ClothingImportPlan plan)
    {
        PedFile after = RpfFile.GetResourceFile<PedFile>(candidateBytes)
            ?? throw new InvalidDataException("The generated YMT could not be read back. No files were changed.");
        if (!plan.Component.IsProp)
        {
            ValidateComponentAppendXml(before, after, plan);
            return;
        }
        if (ComponentMetadataXml(before) != ComponentMetadataXml(after))
        {
            throw new InvalidDataException("YMT validation detected a change to existing component metadata. No files were changed.");
        }

        MCPedPropMetaData[] oldProps = before.VariationInfo?.PropInfo?.PropMetaData ?? [];
        MCPedPropMetaData[] newProps = after.VariationInfo?.PropInfo?.PropMetaData ?? [];
        int expectedProps = oldProps.Length + (plan.Component.IsProp ? 1 : 0);
        if (newProps.Length != expectedProps)
            throw new InvalidDataException($"YMT validation failed for props: expected {expectedProps}, found {newProps.Length}. No files were changed.");

        XmlDocument beforeXml = new();
        beforeXml.LoadXml(MetaXml.GetXml(before.Meta));
        XmlDocument afterXml = new();
        afterXml.LoadXml(MetaXml.GetXml(after.Meta));
        XmlNode[] oldPropNodes = beforeXml.SelectNodes("/CPedVariationInfo/propInfo/aPropMetaData/Item")?.Cast<XmlNode>().ToArray() ?? [];
        XmlNode[] newPropNodes = afterXml.SelectNodes("/CPedVariationInfo/propInfo/aPropMetaData/Item")?.Cast<XmlNode>().ToArray() ?? [];
        foreach (XmlNode oldProp in oldPropNodes)
        {
            string anchorId = oldProp.SelectSingleNode("anchorId")!.Attributes!["value"]!.Value;
            string propId = oldProp.SelectSingleNode("propId")!.Attributes!["value"]!.Value;
            XmlNode? newProp = FindPropXml(afterXml, int.Parse(anchorId), int.Parse(propId));
            if (oldProp.OuterXml != newProp?.OuterXml)
                throw new InvalidDataException($"YMT validation detected a change to existing prop {anchorId}:{propId}. No files were changed.");
        }

        foreach (MCAnchorProps oldAnchor in before.VariationInfo?.PropInfo?.Anchors ?? [])
        {
            MCAnchorProps? newAnchor = (after.VariationInfo?.PropInfo?.Anchors ?? [])
                .FirstOrDefault(item => item.Data.anchor == oldAnchor.Data.anchor);
            if (newAnchor == null || !(oldAnchor.Props ?? []).SequenceEqual((newAnchor.Props ?? []).Take(oldAnchor.Props?.Length ?? 0)))
                throw new InvalidDataException($"YMT validation detected a change to existing prop anchor {(int)oldAnchor.Data.anchor}. No files were changed.");
        }
    }

    private static void ValidateComponentAppendXml(PedFile before, PedFile after, ClothingImportPlan plan)
    {
        XmlDocument sourceXml = new();
        sourceXml.LoadXml(MetaXml.GetXml(before.Meta));
        XmlDocument candidateXml = new();
        candidateXml.LoadXml(MetaXml.GetXml(after.Meta));
        XmlNode[] sourceComponents = sourceXml.SelectNodes("/CPedVariationInfo/aComponentData3/Item")?.Cast<XmlNode>().ToArray() ?? [];
        XmlNode[] candidateComponents = candidateXml.SelectNodes("/CPedVariationInfo/aComponentData3/Item")?.Cast<XmlNode>().ToArray() ?? [];
        int targetComponentIndex = before.VariationInfo?.ComponentIndices?[plan.Component.Slot] ?? 255;
        if (targetComponentIndex == 255 || sourceComponents.Length != candidateComponents.Length ||
            targetComponentIndex >= sourceComponents.Length)
        {
            throw new InvalidDataException("YMT validation failed: component layout changed. No files were changed.");
        }

        for (int index = 0; index < sourceComponents.Length; index++)
        {
            if (index != targetComponentIndex)
            {
                if (sourceComponents[index].OuterXml != candidateComponents[index].OuterXml)
                    throw new InvalidDataException($"YMT validation detected a change to untouched component data {index}. No files were changed.");
                continue;
            }

            XmlNode[] sourceDrawables = sourceComponents[index].SelectNodes("aDrawblData3/Item")?.Cast<XmlNode>().ToArray() ?? [];
            XmlNode[] candidateDrawables = candidateComponents[index].SelectNodes("aDrawblData3/Item")?.Cast<XmlNode>().ToArray() ?? [];
            if (candidateDrawables.Length != sourceDrawables.Length + 1)
                throw new InvalidDataException("YMT validation failed: FEET drawable count changed unexpectedly. No files were changed.");
            for (int drawableIndex = 0; drawableIndex < sourceDrawables.Length; drawableIndex++)
                if (sourceDrawables[drawableIndex].OuterXml != candidateDrawables[drawableIndex].OuterXml)
                    throw new InvalidDataException($"YMT validation detected a change to existing component slot {plan.Component.Slot}, drawable {drawableIndex:000}. No files were changed.");
        }

        XmlNode[] sourceInfos = sourceXml.SelectNodes("/CPedVariationInfo/compInfos/Item")?.Cast<XmlNode>().ToArray() ?? [];
        XmlNode[] candidateInfos = candidateXml.SelectNodes("/CPedVariationInfo/compInfos/Item")?.Cast<XmlNode>().ToArray() ?? [];
        if (candidateInfos.Length != sourceInfos.Length + 1 ||
            sourceInfos.Where((item, index) => item.OuterXml != candidateInfos[index].OuterXml).Any())
            throw new InvalidDataException("YMT validation detected a change to existing component info. No files were changed.");

        XmlNode? sourceProps = sourceXml.SelectSingleNode("/CPedVariationInfo/propInfo");
        XmlNode? candidateProps = candidateXml.SelectSingleNode("/CPedVariationInfo/propInfo");
        if ((sourceProps?.OuterXml ?? string.Empty) != (candidateProps?.OuterXml ?? string.Empty))
            throw new InvalidDataException("YMT validation detected a change to props. No files were changed.");
    }

    internal static ClothingModelQuality InspectModel(string path, int textureCount, IReadOnlyList<string>? texturePaths = null)
    {
        try
        {
            Drawable[] drawables = LoadYdd(path).DrawableDict?.Drawables?.data_items ?? [];
            if (drawables.Length == 0)
            {
                return new ClothingModelQuality("INVALID MODEL", "The YDD contains no drawables.");
            }

            long Count(Func<DrawableModelsBlock, DrawableModel[]?> select) => drawables.Sum(drawable =>
                (select(drawable.DrawableModels ?? new DrawableModelsBlock()) ?? []).Sum(model =>
                    (model.Geometries ?? []).Sum(ClothingLodGenerator.CountTriangles)));
            long highPolygons = Count(models => models.High);
            long mediumPolygons = Count(models => models.Med);
            long lowPolygons = Count(models => models.Low);
            bool high = drawables.All(drawable => drawable.DrawableModels?.High?.Length > 0);
            bool medium = drawables.All(drawable => drawable.DrawableModels?.Med?.Length > 0);
            bool low = drawables.All(drawable => drawable.DrawableModels?.Low?.Length > 0);
            var quality = SummarizeQuality(highPolygons, mediumPolygons, lowPolygons, high, medium, low, textureCount);
            var warnings = InspectTextures(path, drawables, texturePaths ?? []).ToArray();
            if (warnings.Length == 0) return quality;
            string[] textureWarnings = warnings.Select(warning => warning.Message).ToArray();
            string headline = warnings.Any(warning => warning.MissingMipmaps) ? "NO MIPMAPS" : "CHECK TEXTURES";
            return quality with
            {
                Summary = quality.Summary == "OK" ? headline : $"{headline} / {quality.Summary}",
                Details = quality.Details + "\n\n" + string.Join("\n", textureWarnings),
                TextureWarnings = textureWarnings
            };
        }
        catch (Exception exception)
        {
            return new ClothingModelQuality("READ ERROR", exception.Message);
        }
    }

    private readonly record struct TextureWarning(string Message, bool MissingMipmaps = false);

    // GTA's standard mip chain stops at a 4-pixel short edge.
    private static bool MissingMipmaps(Texture texture) =>
        texture.Levels <= 1 && Math.Min(texture.Width, texture.Height) > 4;

    private static IEnumerable<TextureWarning> InspectTextures(string modelPath, Drawable[] drawables, IReadOnlyList<string> paths)
    {
        var embedded = drawables.SelectMany(drawable => drawable.ShaderGroup?.TextureDictionary?.Textures?.data_items ?? []);
        foreach (var warning in CheckTextureMetadata(modelPath, embedded, embedded: true)) yield return warning;
        foreach (string path in paths)
        {
            Texture[]? textures = null;
            string? readError = null;
            try { textures = LoadYtd(path).TextureDict?.Textures?.data_items; }
            catch (Exception ex) { readError = ex.Message; }
            if (textures is not { Length: > 0 })
            {
                yield return new TextureWarning($"{Path.GetFileName(path)}: {readError ?? "No textures found."}");
                continue;
            }
            foreach (var warning in CheckTextureMetadata(path, textures, embedded: false)) yield return warning;
        }
    }

    private static IEnumerable<TextureWarning> CheckTextureMetadata(string path, IEnumerable<Texture> textures, bool embedded)
    {
        string file = Path.GetFileName(path);
        foreach (Texture texture in textures)
        {
            bool oversized = texture.Width > MaxTextureDimension || texture.Height > MaxTextureDimension;
            bool uncompressed = !IsBlockCompressed(texture.Format);
            bool missingMipmaps = MissingMipmaps(texture);
            if (!oversized && !uncompressed && !missingMipmaps) continue;

            var reasons = new List<string>();
            if (missingMipmaps) reasons.Add("missing mipmaps");
            if (oversized) reasons.Add("over 2048 px");
            if (uncompressed) reasons.Add("uncompressed format");
            string message = $"{file}{(embedded ? " / embedded" : "")} / {texture.Name}: " +
                $"{texture.Width}×{texture.Height} {texture.Format.ToString().Replace("D3DFMT_", "")} ({string.Join(", ", reasons)})";
            if (missingMipmaps) message += ". This may shimmer as the camera moves. Export with mipmaps enabled.";
            yield return new TextureWarning(message, missingMipmaps);
        }

        byte[] header = new byte[16];
        using FileStream stream = File.OpenRead(path);
        if (stream.ReadAtLeast(header, header.Length, false) != header.Length ||
            BitConverter.ToUInt32(header, 0) != 0x37435352) yield break;
        int graphicsSize = RpfResourceFileEntry.GetSizeFromFlags(BitConverter.ToUInt32(header, 12));
        if (graphicsSize > 16 * 1024 * 1024)
            yield return new TextureWarning($"{file}: {graphicsSize / (1024d * 1024):0.##} MiB graphics allocation (over 16 MiB).");
    }

    private static ClothingModelQuality SummarizeQuality(
        long highPolygons,
        long mediumPolygons,
        long lowPolygons,
        bool high,
        bool medium,
        bool low,
        int textureCount)
    {
        var warnings = new List<string>();
        if (highPolygons > 20_000) warnings.Add("OVER 20K");
        if (!high) warnings.Add("NO HIGH");
        if (!medium) warnings.Add("NO MED");
        if (!low) warnings.Add("NO LOW");
        if (textureCount == 0) warnings.Add("NO YTD");
        return new ClothingModelQuality(
            warnings.Count == 0 ? "OK" : string.Join(" / ", warnings),
            $"HIGH POLYGONS: {highPolygons:N0} (LIMIT 20,000)\n" +
            $"MEDIUM POLYGONS: {(medium ? mediumPolygons.ToString("N0") : "MISSING")}\n" +
            $"LOW POLYGONS: {(low ? lowPolygons.ToString("N0") : "MISSING")}\n" +
            $"MATCHING YTDS: {textureCount}",
            highPolygons,
            medium ? mediumPolygons : null,
            low ? lowPolygons : null);
    }

    internal static bool QualitySelfTest(string? rootPath = null)
    {
        ClothingModelQuality good = SummarizeQuality(19_999, 9_000, 3_000, true, true, true, 1);
        ClothingModelQuality bad = SummarizeQuality(20_001, 0, 0, true, false, false, 0);
        bool summariesValid = good.Summary == "OK" &&
            bad.Summary == "OVER 20K / NO MED / NO LOW / NO YTD" &&
            bad.HighPolygons == 20_001 && good.MediumPolygons == 9_000 && good.LowPolygons == 3_000;
        var sample = new Texture { Width = 2048, Height = 2048, Levels = 1, Format = TextureFormat.D3DFMT_DXT1, Name = "chain" };
        string testFile = Path.GetTempFileName();
        try
        {
            var embedded = CheckTextureMetadata(testFile, [sample], true).Single();
            var external = CheckTextureMetadata(testFile, [sample], false).Single();
            summariesValid &= embedded.MissingMipmaps && embedded.Message.Contains("embedded / chain") &&
                external.MissingMipmaps && external.Message.Contains("missing mipmaps") && !external.Message.Contains("embedded");
            sample.Levels = 10;
            summariesValid &= !CheckTextureMetadata(testFile, [sample], false).Any();
            sample.Levels = 1;
            sample.Width = sample.Height = 4;
            summariesValid &= !MissingMipmaps(sample);
        }
        finally { File.Delete(testFile); }
        const int oversizedWidth = 4096;
        byte[] rgba = Enumerable.Repeat((byte)128, oversizedWidth * 16 * 4).ToArray();
        var encoder = new BcEncoder(CompressionFormat.Bc3);
        encoder.OutputOptions.DdsPreferDxt10Header = false;
        using var dds = new MemoryStream();
        encoder.EncodeToDds(rgba, oversizedWidth, 16, PixelFormat.Rgba32).Write(dds);
        Texture oversized = DDSIO.GetTexture(dds.ToArray());
        OptimizeTexture(oversized);
        summariesValid &= oversized.Width == MaxTextureDimension && oversized.Height == 8 &&
            oversized.Format == TextureFormat.D3DFMT_DXT5 && oversized.Levels > 1;
        string testRoot = Path.Combine(Path.GetTempPath(), "blrp-clothing-root-test");
        string testAddon = Path.Combine(testRoot, "clothing_addon_1");
        summariesValid &= ResolveAddonRoot(testRoot, 1).Equals(Path.GetFullPath(testAddon), StringComparison.OrdinalIgnoreCase) &&
            ResolveAddonRoot(testAddon, 1).Equals(Path.GetFullPath(testAddon), StringComparison.OrdinalIgnoreCase);
        if (!summariesValid || string.IsNullOrWhiteSpace(rootPath)) return summariesValid;
        string? model = Directory.EnumerateFiles(rootPath, "*.ydd", SearchOption.AllDirectories).FirstOrDefault();
        return model is not null && InspectModel(model, 1).Summary is not ("READ ERROR" or "INVALID MODEL");
    }

    private static YddFile LoadYdd(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        try
        {
            var file = new YddFile();
            if (HasResourceHeader(data)) file.Load(data);
            else file.Load(data, CreateRawResourceEntry(path, data, 165));
            return file;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"Unable to read model {Path.GetFileName(path)}: {exception.Message}", exception);
        }
    }

    private static YdrFile LoadYdr(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        try
        {
            var file = new YdrFile();
            if (HasResourceHeader(data)) file.Load(data);
            else file.Load(data, CreateRawResourceEntry(path, data, 165));
            return file;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"Unable to read model {Path.GetFileName(path)}: {exception.Message}", exception);
        }
    }

    private static YtdFile LoadYtd(string path) => LoadYtd(path, File.ReadAllBytes(path));

    private static YtdFile LoadYtd(string path, byte[] data)
    {
        try
        {
            var file = new YtdFile();
            if (HasResourceHeader(data)) file.Load(data);
            else file.Load(data, CreateRawResourceEntry(path, data, 13));
            return file;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"Unable to read texture {Path.GetFileName(path)}: {exception.Message}", exception);
        }
    }

    private static bool HasResourceHeader(byte[] data) =>
        data.Length >= 16 && BitConverter.ToUInt32(data, 0) == 0x37435352;

    private static RpfResourceFileEntry CreateRawResourceEntry(string path, byte[] data, uint version)
    {
        const int pageSize = 0x2000;
        int systemSize = Math.Min(pageSize, data.Length);
        while (systemSize < data.Length)
        {
            int maximumSystemOffset = 0;
            for (int offset = 0; offset <= systemSize - sizeof(ulong); offset += sizeof(ulong))
            {
                ulong pointer = BitConverter.ToUInt64(data, offset);
                ulong resourceOffset = pointer - 0x50000000;
                if (pointer >= 0x50000000 && pointer < 0x60000000 && resourceOffset < (ulong)data.Length)
                {
                    maximumSystemOffset = Math.Max(maximumSystemOffset, checked((int)resourceOffset));
                }
            }

            int requiredSize = Math.Min(
                data.Length,
                Math.Max(pageSize, ((maximumSystemOffset + pageSize) / pageSize) * pageSize));
            if (requiredSize <= systemSize) break;
            systemSize = requiredSize;
        }

        return new RpfResourceFileEntry
        {
            Name = Path.GetFileName(path),
            NameLower = Path.GetFileName(path).ToLowerInvariant(),
            SystemFlags = RpfResourceFileEntry.GetFlagsFromSize(systemSize, version >> 4),
            GraphicsFlags = RpfResourceFileEntry.GetFlagsFromSize(data.Length - systemSize, version & 0xF)
        };
    }

    private static MCPVDrawblData[]? GetDrawables(PedFile ped, int componentId)
    {
        MCPedVariationInfo? variation = ped.VariationInfo;
        if (variation?.ComponentIndices == null || componentId < 0 || componentId >= variation.ComponentIndices.Length)
        {
            return null;
        }
        int index = variation.ComponentIndices[componentId];
        return index == 255 || variation.ComponentData3 == null || index >= variation.ComponentData3.Length
            ? null
            : variation.ComponentData3[index].DrawblData3;
    }

    private static string GetCollectionName(Gender gender, int pack)
    {
        string letter = gender == Gender.Male ? "m" : "f";
        return $"mp_{letter}_freemode_01_mp_{letter}_c_addons_{RomanPacks[pack - 1]}";
    }

    private static string GetYmtPath(string rootPath, ClothingEntry target)
    {
        string path = Path.Combine(
            ResolveAddonRoot(rootPath, target.Pack),
            "stream",
            GetCollectionName(target.Gender, target.Pack) + ".ymt");
        return File.Exists(path) ? path : throw new FileNotFoundException("The YMT for the selected model was not found.", path);
    }

    private static string ResolveAddonRoot(string rootPath, int pack)
    {
        string fullRoot = Path.GetFullPath(rootPath);
        string addonName = $"clothing_addon_{pack}";
        return Path.GetFileName(Path.TrimEndingDirectorySeparator(fullRoot)).Equals(addonName, StringComparison.OrdinalIgnoreCase)
            ? fullRoot
            : Path.Combine(fullRoot, addonName);
    }

    private static (string Path, byte[] Bytes) BuildCreatureMetadata(
        string rootPath,
        Gender gender,
        int pack,
        string? updatedYmtPath = null,
        int updatedPropIndex = -1,
        float updatedHairScale = 0,
        byte[]? replacementYmt = null)
    {
        string addonRoot = Path.Combine(rootPath, $"clothing_addon_{pack}");
        string streamRoot = Path.Combine(addonRoot, "stream");
        string collection = GetCollectionName(gender, pack);
        string shopMetaPath = Path.Combine(addonRoot, collection + ".meta");
        if (!File.Exists(shopMetaPath))
        {
            throw new FileNotFoundException("The SHOP_PED_APPAREL metadata for this addon was not found.", shopMetaPath);
        }

        string creatureReference = ReadCreatureReference(shopMetaPath);
        string creaturePath = Path.Combine(streamRoot, creatureReference + ".ymt");
        var shoeIndices = new SortedSet<int>();
        var hatIndices = new SortedSet<int>();
        bool hasHairScale = false;
        foreach (string metaPath in Directory.EnumerateFiles(addonRoot, "*.meta", SearchOption.TopDirectoryOnly))
        {
            string reference;
            try
            {
                reference = ReadCreatureReference(metaPath);
            }
            catch (InvalidDataException)
            {
                continue;
            }
            if (!reference.Equals(creatureReference, StringComparison.OrdinalIgnoreCase)) continue;

            string ymtPath = Path.Combine(streamRoot, Path.GetFileNameWithoutExtension(metaPath) + ".ymt");
            if (!File.Exists(ymtPath)) continue;
            bool isUpdatedYmt = updatedYmtPath != null &&
                Path.GetFullPath(ymtPath).Equals(Path.GetFullPath(updatedYmtPath), StringComparison.OrdinalIgnoreCase);
            PedFile ped = isUpdatedYmt && replacementYmt != null
                ? RpfFile.GetResourceFile<PedFile>(replacementYmt) ?? throw new InvalidDataException("Could not read the updated YMT.")
                : LoadPedFile(ymtPath);
            MCPVDrawblData[] shoes = GetDrawables(ped, ClothingComponents.ByCode["feet"].Slot) ?? [];
            for (int index = 0; index < shoes.Length; index++)
            {
                if (shoes[index].TexData is { Length: > 0 }) shoeIndices.Add(index);
            }

            XmlDocument ymtXml = new();
            ymtXml.LoadXml(MetaXml.GetXml(ped.Meta));
            foreach (XmlNode prop in ymtXml.SelectNodes(
                         "/CPedVariationInfo/propInfo/aPropMetaData/Item[anchorId/@value='0']")?.Cast<XmlNode>() ?? [])
            {
                if (prop.SelectSingleNode("texData/Item") == null) continue;
                if (!int.TryParse((prop.SelectSingleNode("propId") as XmlElement)?.GetAttribute("value"), out int propIndex))
                    continue;
                hatIndices.Add(propIndex);
                float hairScale = isUpdatedYmt && propIndex == updatedPropIndex
                    ? updatedHairScale
                    : ReadFirstExpression(prop);
                hasHairScale |= hairScale != 0;
            }
        }

        XElement[] preservedPropExpressions = [];
        string? existingCreaturePath = File.Exists(creaturePath)
            ? creaturePath
            : Directory.EnumerateFiles(streamRoot, "*creaturemetadata*.ymt")
                .FirstOrDefault(path => Path.GetFileNameWithoutExtension(path).Contains(
                    gender == Gender.Male ? "mp_m_c_addons" : "mp_f_c_addons",
                    StringComparison.OrdinalIgnoreCase));
        if (existingCreaturePath != null)
        {
            var existing = new RbfFile();
            existing.Load(File.ReadAllBytes(existingCreaturePath));
            preservedPropExpressions = XDocument.Parse(RbfXml.GetXml(existing)).Root?
                .Element("pedPropExpressions")?.Elements("Item")
                .Where(item => ReadHexValue(item.Element("pedPropID")) != 0)
                .Select(item => new XElement(item))
                .ToArray() ?? [];
        }

        var componentExpressions = new XElement("pedCompExpressions",
            shoeIndices.Select(index => new XElement("Item",
                new XElement("pedCompID", new XAttribute("value", "0x6")),
                new XElement("pedCompVarIndex", new XAttribute("value", $"0x{index:X}")),
                new XElement("pedCompExpressionIndex", new XAttribute("value", "0x4")),
                new XElement("tracks", new XAttribute("content", "char_array"), 33),
                new XElement("ids", new XAttribute("content", "short_array"), 28462),
                new XElement("types", new XAttribute("content", "char_array"), 2),
                new XElement("components", new XAttribute("content", "char_array"), 1))));
        var propExpressions = new XElement("pedPropExpressions");
        if (hasHairScale)
        {
            propExpressions.Add(CreateCreaturePropExpression(-1));
            foreach (int index in hatIndices) propExpressions.Add(CreateCreaturePropExpression(index));
        }
        propExpressions.Add(preservedPropExpressions);

        var document = new XDocument(new XElement("CCreatureMetaData", componentExpressions, propExpressions));
        var xmlDocument = new XmlDocument();
        using (XmlReader reader = document.CreateReader())
        {
            xmlDocument.Load(reader);
        }
        return (creaturePath, XmlRbf.GetRbf(xmlDocument).Save());
    }

    private static float ReadFirstExpression(XmlNode prop)
    {
        string first = (prop.SelectSingleNode("expressionMods")?.InnerText ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? "0";
        return float.TryParse(
            first,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out float value)
                ? value
                : 0;
    }

    private static int ReadHexValue(XElement? element)
    {
        string value = element?.Attribute("value")?.Value ?? "0";
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            uint.TryParse(value[2..], System.Globalization.NumberStyles.HexNumber, null, out uint hex))
            return unchecked((int)hex);
        return int.TryParse(value, out int number) ? number : 0;
    }

    private static XElement CreateCreaturePropExpression(int index) => new("Item",
        new XElement("pedPropID", new XAttribute("value", "0x0")),
        new XElement("pedPropVarIndex", new XAttribute("value", $"0x{unchecked((uint)index):X}")),
        new XElement("pedPropExpressionIndex", new XAttribute("value", index < 0 ? "0xFFFFFFFF" : "0x0")),
        new XElement("tracks", new XAttribute("content", "char_array"), 33),
        new XElement("ids", new XAttribute("content", "short_array"), 13201),
        new XElement("types", new XAttribute("content", "char_array"), 2),
        new XElement("components", new XAttribute("content", "char_array"), 1));

    private static string ReadCreatureReference(string shopMetaPath)
    {
        XElement? element = XDocument.Load(shopMetaPath).Descendants()
            .FirstOrDefault(item => item.Name.LocalName.Equals("creatureMetaData", StringComparison.OrdinalIgnoreCase));
        string value = element?.Value.Trim() ?? string.Empty;
        return value.Length > 0
            ? value
            : throw new InvalidDataException($"No creatureMetaData reference was found in {Path.GetFileName(shopMetaPath)}.");
    }

    private static string GetAssetName(string fileName) =>
        Path.GetFileNameWithoutExtension(fileName).Split('^')[^1];

    private static IReadOnlyList<TextureLayout> CreateTextureLayout(
        IReadOnlyList<string> texturePaths,
        bool hasSkin)
    {
        var parsed = texturePaths.Select(path =>
        {
            string fullPath = Path.GetFullPath(path);
            Match match = TextureNamePattern.Match(Path.GetFileNameWithoutExtension(fullPath));
            return (Path: fullPath, Match: match);
        }).ToArray();

        if (parsed.All(item => item.Match.Success))
        {
            if (parsed.Length > 26)
            {
                throw new InvalidOperationException("A model can have at most 26 textures (a-z).");
            }

            return parsed
            .OrderBy(item => char.ToLowerInvariant(item.Match.Groups["variant"].Value[0]))
            .ThenBy(item => GetTextureId(item.Match.Groups["suffix"].Value))
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Select((item, index) => new TextureLayout(
                item.Path,
                (char)('a' + index),
                item.Match.Groups["suffix"].Value.ToLowerInvariant()))
            .ToArray();
        }

        if (texturePaths.Count > 26)
        {
            throw new InvalidOperationException(
                "A model can have at most 26 textures (a-z).");
        }
        return parsed.Select((item, index) => new TextureLayout(
            item.Path,
            (char)('a' + index),
            GetTextureSuffix(item.Path, hasSkin))).ToArray();
    }

    private static string GetTextureSuffix(string path, bool hasSkin)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        Match match = TextureNamePattern.Match(name);
        return match.Success ? match.Groups["suffix"].Value.ToLowerInvariant() : hasSkin ? "whi" : "uni";
    }

    private static byte GetTextureId(string suffix) => suffix.ToLowerInvariant() switch
    {
        "uni" => 0,
        "whi" => 1,
        "bla" => 2,
        "chi" => 3,
        "lat" => 4,
        "ara" => 5,
        "kor" => 8,
        "pak" => 10,
        _ => 0
    };

    private static CPVTextureData[] CreateTextureData(IEnumerable<string> texturePaths, bool hasSkin) =>
        texturePaths.Select(path => new CPVTextureData
        {
            texId = GetTextureId(GetTextureSuffix(path, hasSkin)),
            distribution = 255
        }).ToArray();

    private static int GetArrayLength(Array_Structure array) => array.Count1;
}
