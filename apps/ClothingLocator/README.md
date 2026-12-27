# BLRP Clothing Utility

Find, inspect, and manage streamed clothing without guessing which workspace is active.

- **Find & Preview:** Choose the character, category, and in-game number. The first custom number is calculated by default. Use **Advanced** to override lookup for the current workspace, gender and category for this session without renumbering files. **Export selected item** saves one model and every matching texture to a ZIP. Custom ZIPs include a reimport manifest.
- **Import & Edit:** Add an item or variant, replace a model, or edit its settings. **Replace textures...** swaps one or more installed YTD variants in the selected item, with front and back before/after previews and automatic backups. **Who can wear the new item?** applies only to new model imports and copies; textures have their own access prompt. **Set item access** reviews the existing item and its individual texture access rules.
- **Quality:** Scan warnings and compare LOD changes before applying or saving a copy.
- **Store Tools:** Open a group bundle or render thumbnails to a local staging folder. Public publishing is a separate confirmation and rejects restricted images.

### Replace existing textures in bulk

1. Find the custom clothing item and select it in the results.
2. Open **Import & Edit → Replace textures...** and multi-select the edited YTDs. Files with standard names such as `task_diff_001_a_uni.ytd` through `task_diff_001_m_uni.ytd` match the selected item's existing variant letters, even if the drawable number differs. The mapping table lets you override any proposed target or assign a file with a nonstandard name. Choose the YDD that came with the textures to check their layout. The utility selects it automatically when there is only one YDD alongside the selected files.
3. Browse the mapped variants and their front/back comparisons. The previews use the prepared YTDs, including any incoming optimisation. Choose a unique existing target for every file before review. Click any panel to open a larger preview. Drag to turn, right-drag to move, and scroll or use the zoom buttons to inspect details. Views stay synchronized, including when changing variants. Use **Reset view** to return to the starting angles or **Edit mappings...** to correct a mapping and regenerate the comparison.
4. Check the name and layout messages. The utility adjusts the name inside each YTD when the installed model has one clear texture reference. Its variant filename still identifies the original A–Z clothing slot. No manual file renaming is needed. A different layout may move the design to the wrong place on the model. If no source YDD is available, the layout cannot be checked from a YTD alone.
5. Apply the reviewed batch. The original YTDs are backed up in `.clothing-locator-backups`. The existing model, filenames, slot numbers and access rules are preserved.

### Review or change existing texture access

Select a custom clothing item, then open **Import & Edit → Set item access**. The table shows the registered in-game texture numbers and current access rules. Select a variant to rotate and zoom its model preview. Select one or more rows and use **Set selected groups...** or **Make selected public**, then **Save access rules**. For an item with a whole-model rule, **Use per-texture access** copies that rule to every registered variant so you can edit exceptions individually. The save confirmation identifies the gender-specific blacklist Lua file.

In **Store Tools → Open blacklist bundles...**, **Search access groups** filters the access-group dropdown. **Filter clothing rows** narrows only the displayed items for the selected group.

Group clothing bundles also provide **Reimport bundle...** for a previously exported ZIP or folder manifest. This overwrites the listed repository assets, including models and textures, from their corresponding edited files.

See [CHANGELOG.md](CHANGELOG.md) for release history.

## Run

Open `app\BLRP.ClothingUtility.exe`. The normal development build targets the
installed .NET 8 Windows Desktop runtime. The utility remembers the EUP folder per Windows user. On first launch it offers `D:\BadlandsRP_EUP` if that folder exists.

The GTA location and active FiveM game build are read automatically from CitizenFX.ini.
Search results show the number of indexed YTD textures available for each model.
When the quality check shows `NO MIPMAPS` or `CHECK TEXTURES`, hover over the cell for the affected
files and maps. QC flags maps over 2048 pixels on either side, uncompressed
formats, and files with over 16 MiB of graphics allocation. It checks companion
YTDs and textures embedded in the YDD. Missing mipmaps can cause shimmering when
the camera moves. Enable mipmaps when exporting the affected maps. Bulk texture
replacement also flags affected variants before you apply them.

`AUTO-OPTIMISE TEXTURES TO 2K` is checked by default for imports, replacements,
and duplicates. It optimizes incoming YTDs, preserves their aspect ratio, and
uses DXT1 for opaque pixels or DXT5 when alpha is present. Embedded textures
are flagged for review.
For an EUP repository, the scan uses the addon stream folders and skips backup
copies. `PREVIEW SELECTED` pages through the model's matching YTDs.
Turn on `KEEP LOCAL BACKUPS` to retain originals in
`.clothing-locator-backups`. This preference is off by default and is saved
for the next launch.

`SCAN REPO QC` lists models with QC warnings. Its Gender, Component and Addon
filters work together (for example, Female + Hair + Addon 2), and column headers
still sort the matching results. The result count shows visible/total models.
`CLEAR FILTERS` restores the full list; `EXPORT QC CSV` exports the visible rows.
Applying `OPTIMISE / LODS...` rechecks only the edited model and preserves the
list, filters, selection, sort and scroll position. Resolved items stay in the
list as `OK` until the next QC scan.

Rockstar extraction only reads GTA V. Copies are written to the folder selected
in the app (default: `D:\BLRP-Clothing-Exports`).

`IMPORT MODEL...` accepts one `.ydd` or `.ydr` model plus its `.ytd` textures.
It assigns the next safe filename and writes the files into the correct gender
and component directory. The target selector shows the available slot, addon
pack, and in-game clothing number. Imports can fill a deleted slot or append a
drawable to the existing addon YMT. The
tool warns as a component approaches the 128-drawable YMT limit and refuses to
create a new global addon pack automatically. Components and props are both
supported.

`DELETE ITEM...` removes the selected item's streamed files and updates the
YMT slot for reuse. It also works on a result marked `MISSING YDD`.
Other clothing numbers stay stable. Any existing blacklist for the deleted
number still applies if you reuse it.

Both normal OpenIV-style `RSC7` assets and raw decompressed resources produced
by older versions of the locator are accepted.

Race/skin models are supported. A source model ending in `_r` is imported as
`_r`, uses the skin drawable flag, and reads texture suffixes such as `_whi`,
`_bla`, `_chi`, `_lat`, `_ara`, `_kor`, and `_pak` into the YMT race IDs.
Texture letters are assigned in YMT order while the race suffix is preserved
(for example, `_a_whi` followed by `_b_bla`).

`IMPORT TEXTURE...` adds one or more YTDs to an existing custom component.
Select a custom result/YDD, or enter its in-game clothing number, then choose
the source YTDs. The tool assigns each next texture letter, renames the internal
textures and updates the drawable's YMT texture data.

Choose a business under `DRAWABLE BLACKLIST FOR MODEL / DUPLICATE IMPORTS` to
restrict the complete new drawable. Texture imports open a separate assignment
dialog: each selected YTD defaults to public and can optionally be assigned to
a different business, with an `APPLY TO ALL` shortcut. If the whole drawable is
already restricted, per-texture choices are disabled because the drawable rule
takes precedence. `REFRESH BUSINESSES` downloads the current custom-business
names from the Panel's public endpoint and caches them for offline use.
To restrict an item already in the pack, select it and use `BLACKLIST ITEM...`.

Use `BLACKLIST EXPORT...` after scanning the EUP directory to collect a group's
custom clothing for bulk editing. Choosing a group lists every matching model;
a whole-drawable rule includes all of its textures, while a per-texture rule
includes only the YTD indices assigned to that group. Extract selected rows to
an editable folder or save every result as one ZIP. Exports preserve the files'
repository-relative paths and include `blrp-clothing-export.json`. Use
`REIMPORT...` with an edited ZIP, or select that manifest inside an extracted
folder, to replace every listed YDD/YTD under its original name. Double-click
an export result or use `PREVIEW SELECTED` to inspect it in the normal clothing
viewer; texture-level results prefer the matching restricted YTD.

Select any indexed custom component and use `DUPLICATE INTO CATEGORY` to copy it
to another component category (for example, `BERD` masks to `HAND` bags). The
tool assigns the destination filename/index automatically, retargets the model
and texture dictionaries to the destination component, and clones the source
drawable/component flags into the destination YMT entry. Hair-card
models moved outside `BERD`/`HAIR` are automatically changed from the
slot-sensitive `ped_hair_spiked` shader to GTA's cross-component
`ped_hair_cutout_alpha` equivalent. Geometry marked by the original shader's
`orderNumber` as suppressed is omitted so hidden helper hair cards do not
appear across the face. Models with
alternate drawables or cloth-simulation ownership are rejected because they
need additional companion assets and cannot be copied safely by metadata alone.

Use `REPLACE ITEM...` on an indexed custom model to replace the complete item
with a new `.ydd`/`.ydr` and all of its new `.ytd` textures while retaining the
existing clothing ID and blacklist. The replacement assets and YMT texture
metadata are retargeted to the selected slot and validated before the files
are swapped.

Select any indexed custom item and use `YMT SETTINGS...` to edit the audio and
drawable/prop flags supported by grzyClothTool. Props also expose their render
mode. `FEET` can enable or adjust heel height from 0 to 3; `P_HEAD` can enable
Cut/Scale Hair from 0 to 1. For heels or head props, saving also updates
the creature-metadata YMT named by the addon's
SHOP_PED_APPAREL metadata. Hair must be rigged to `MH_Hair_Scale` for the hat
setting to affect it; 1.0 fully hides compatible hair.

Select an indexed custom model and use `ADD TO OUTFIT`. The outfit keeps one
item per GTA clothing/prop slot, so adding another item in the same slot replaces
the old one. Use `PREVIEW OUTFIT` to send the complete outfit to the bundled,
separate grzyClothTool viewer. Later outfits are handed to the existing viewer
window over a local named pipe; if that viewer is unavailable, the locator starts
a new one. On first use, grzyClothTool may ask for the GTA V installation folder
before its CodeWalker preview can initialize. The helper is stored under
`tools\grzyClothTool-outfit`; its GPL license, upstream source reference, and BLRP patch
description are included beside it.

## Security

- The locator can refresh the public BadlandsRP Panel business list. Store thumbnail publishing contacts Backblaze only after you explicitly confirm a public upload. The locator never asks for administrator rights or Defender exclusions.
- `PREVIEW OUTFIT` launches the separate grzyClothTool process. Upstream grzyClothTool includes update/telemetry network code; see its bundled source and license notice.
- No package-manager dependencies. The unused MoonSharp and Newtonsoft dependencies from the original project were removed.
- CodeWalker Core and its two SharpDX assemblies are included locally to read Rockstar RPF archives.
- The normal `app` output is framework-dependent. `Build-Package.ps1` produces a self-contained Windows ZIP.
- SmartScreen/Defender reputation cannot be guaranteed for an unsigned private executable. For external distribution, sign the Release executable and DLL with the BadlandsRP Authenticode certificate.

## Build

```powershell
dotnet publish .\BLRP.ClothingLocator.csproj -c Release -r win-x64 --self-contained false -o .\app
```

Build the all-inclusive Windows ZIP from the current Badlands-RP grzyClothTool
checkout (no symlink required):

```powershell
.\Build-Package.ps1
```

If the checkout moves:

```powershell
.\Build-Package.ps1 -GrzySource D:\path\to\grzyClothTool
```

The script also copies CodeWalker's SharpDX runtime modules. If that checkout
moves, pass `-CodeWalkerDependencies D:\path\to\CodeWalker\bin\Codewalker`.

Run the built-in logic check:

```powershell
.\app\BLRP.ClothingUtility.exe --self-test
$LASTEXITCODE
```

Run the GTA archive/extraction check:

```powershell
.\app\BLRP.ClothingUtility.exe --base-self-test D:\BLRP-Clothing-Test
$LASTEXITCODE
```

Run the importer against an isolated fixture copy (the source EUP files are
read-only during this check):

```powershell
.\app\BLRP.ClothingUtility.exe --import-self-test D:\BadlandsRP_EUP D:\BLRP-Clothing-Import-Test
$LASTEXITCODE
```
