# BLRP Tools

One Windows launcher and updater for BadlandsRP's internal desktop utilities.

## Included tools

- **BLRP Asset Studio** — weapon skins, cups, 3D previews, and inventory images.
- **BLRP Clothing Utility** — clothing search, preview, import, metadata, and blacklist workflows.
- **BLRP Livery Studio** — searchable vehicle selection, bulk livery exports, real vehicle 3D previews, wireframe/livery template generation with 2048 × 2048 PNG exports, and dedicated modkit setup with master-list registration. Includes metadata extraction and standalone texture/sign utilities.
- **BLRP Mapping Deconflicter** — scans mapping resources and reports duplicate assets.
- **BLRP Property Mapper** — reviews panel mapping XML, opens it in CodeWalker's GTA renderer, and exports deployable YMAP/manifest files.
- **grzyClothTool** — builds, inspects, and previews GTA clothing packs.
- **BadWalker** — the BadlandsRP CodeWalker fork for GTA maps, archives, models, and metadata.
- **BLRP NavMesh** — generate pedestrian navigation for custom maps, inspect surfaces and review unresolved collision in a desktop workflow.
- **BLRP Audio Occlusion** — preview sound on MLO floor plans, edit rooms and portals, and export FiveM audio files directly to a map resource.
- **Loading Screen Tool** — maintain numbered WebP backgrounds and export them to the active server folder.

The [NavMesh desktop tool](apps/NavMesh/README.md) is available from the Hub. Its pilot outputs still await collision review and FiveM validation.

The [Audio Occlusion guide](apps/AudioOcclusion/README.md) covers map exports, offline checks, and a solo listening test in FiveM.

The Hub launches each utility in its own hosted process, so a crash or long-running job
in one tool does not take down the others. The native utilities share the Hub's
runtime and CodeWalker dependencies. The larger third-party-derived tools remain in
their own repositories as pinned submodules; release packaging adds grzyClothTool and
the matching prebuilt BadWalker release without vendoring their source. Updates are distributed as one GitHub
release ZIP; the Hub checks `Badlands-RP/BLRP-Tools`, replaces the complete
installation, and restarts itself.

## Repository layout

```text
apps/
  ToolsHub/
  AssetStudio/
  ClothingLocator/
  LiveryTool/
  LiveryPreview/
  MappingDeconflicter/
  PropertyMapper/
  PropertyMapPreview/
  NavMesh/
  AudioOcclusion/
  LoadingScreenTool/
branding/
shared/
external/grzyClothTool/  (git submodule)
external/BadWalker/      (git submodule)
```

## Build

```powershell
git submodule update --init --recursive
dotnet build .\BLRP.Tools.sln -c Release
```

Create the complete self-contained Windows bundle:

```powershell
.\Build-Package.ps1
```

Publish the generated ZIP as a GitHub release named `v<version>`. The Hub finds
the `BLRP-Tools-v<version>-win-x64.zip` release asset automatically.
