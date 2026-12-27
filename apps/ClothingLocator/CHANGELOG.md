# Changelog

This records the user-facing changes since BLRP Clothing Utility 1.4.2.

## 1.10.16

- Quality checks flag missing mipmaps on separate textures and textures embedded in clothing models. Hover over the warning to see the affected files and maps.
- Texture replacement marks affected variants before you apply them. Missing mipmaps can cause shimmering when the camera moves.

## 1.10.15

- Allow up to 255 clothing models per category and gender in addon 5 when adding or copying an item. The import screen shows the available slots and indicates when an expanded slot requires updated FiveM clients and server.

## 1.10.14

- Present automatic texture naming and the optional layout check as routine information. Highlight warnings only when a name or layout requires review, or a preview fails.

## 1.10.13

- Clarify automatic internal texture naming during replacement. The variant filename keeps its letter, and the source model for layout checks is optional.

## 1.10.12

- Check texture names and fix them when the installed model has a clear diffuse texture reference. Flag identical artwork and ambiguous references.
- Compare the supplied model’s texture layout against the installed model. Show a plain-language warning when artwork may be misplaced.
- Click any replacement preview panel to open a larger viewer with rotation, pan and zoom.

## 1.10.11

- Review and edit current access for individual clothing or prop texture variants in Set item access, with a rotatable preview, multiple-group selections and explicit public access.
- Search the access-group dropdown in Group clothing bundles. The clothing-row filter remains available separately.

## 1.10.10

- Rotate, pan and zoom the four replacement preview views together. The camera is retained while browsing variants, with a reset-view control.
- Fit the task area to the active tab, reduce wasted space in restored windows, and resize result columns to the available width.

## 1.10.9

- Edit automatic texture variant mappings using dropdowns, assign unmatched filenames manually, and swap targets. Return from the preview to edit mappings and regenerate comparisons.

## 1.10.8

- Replace existing YTD variants in bulk from Import & Edit. Match variant letters across drawable numbers, compare front and back previews, and apply the reviewed batch with retained backups.
- Renamed the group bundle action to Reimport bundle to clarify that it uses the original export manifest.

## 1.10.7

- Replace one existing clothing texture from Import & Edit, with an automatic backup. Keeps the model, other variants, clothing number, and access rules unchanged.
- Remember the selected clothing repo across restarts, even when its drive is temporarily unavailable.
- Choose System, Light, or Dark in grzyClothTool appearance settings. The choice is saved.

## 1.10.6

- Kept results and outfits in place when switching tasks. Moved new-item access settings under Import & Edit.
- Added single-item model and texture ZIPs, optional Advanced lookup numbering, and separate public thumbnail publishing.
- Added clearer write previews, stale-workspace safeguards, and safer external model optimisation export.

## 1.9.5

- Shoe imports generate creature metadata for all occupied shoe slots, including shoes with zero heel height. Deleting a shoe updates the same metadata.

## 1.9.4

- Clothing Utility 1.9.4 automatically optimises incoming YTDs during import, replacement, and duplication. Oversized maps are resized to fit within 2048 pixels while preserving aspect ratio. Re-encoding uses DXT1 for opaque maps and DXT5 when alpha is present.
- Model QC flags oversized and uncompressed maps, including textures embedded in YDDs, and graphics allocations over 16 MiB. Imports surface remaining issues for review.

## 1.9.3

- Clothing Locator opens and previews the streamed model and textures for each clothing number. LOD and other backup copies are skipped.
- Use **Delete Item** to remove streamed files and free a custom YMT slot for reuse, including slots with a missing YDD. Other clothing numbers stay stable.
- Use **Previous** and **Next** in **Preview Selected** to browse texture variants. Use **Blacklist Item** to restrict clothing that is already in the pack.
- **Keep Local Backups** is off by default. Enable it to retain originals in `.clothing-locator-backups`. Temporary rollback copies still protect edits that update multiple files.

## 1.8.8 - 2026-10-15

### Fixed

- Clothing numbers use the drawable counts registered in each addon's YMT,
  preventing unused model files from shifting the following addon packs.
- Male JBIB numbering uses the build-3095 base count of 524 with the actual
  registered pack sizes. Jacket 625 now selects addon 1 drawable 101; the
  previously verified addon 2-5 numbers retain their existing mappings.
- Models outside the YMT's registered slots are excluded from the catalog,
  preventing them from sharing a clothing number with the next addon.

## 1.8.7 - 2026-10-15

### Fixed

- Prop imports keep YMT entries grouped by category and prop ID, preventing
  YMTEditor from resetting IDs when saving a pack with recently imported props.
- Import verification checks existing props by anchor and ID so grouping does
  not bypass the check that unrelated metadata stays unchanged.

## 1.8.6 - 2026-10-05

### Added

- QC results can be narrowed by gender, component and addon together, while
  retaining column sorting. `CLEAR FILTERS` restores the complete scanned list;
  `EXPORT QC CSV` exports the visible results.

### Fixed

- Applying optimisation or LOD generation keeps the QC list, filters, selected
  item, sort and scroll position. Only the edited model is rechecked, and fixed
  items remain visible as `OK` until the next QC scan.

## 1.8.5 - 2026-09-06

### Fixed

- Texture imports and replacements now wrap the aggregate YMT texture count
  within its byte field, preventing an overflow when crossing 255 textures.
- Verified repeated texture imports against the repaired Plogtember2 addon 4
  and 5 YMTs: new universal textures retain texId 0 and distribution 255, and
  unrelated metadata remains unchanged.

## 1.8.4 - 2026-09-06

### Added

- `YMT SETTINGS...` is available for every custom component and prop, with the
  audio choices and drawable/prop flags exposed by grzyClothTool.
- Prop settings include alpha, decal, and cutout render modes. Head props also
  include `CUT / SCALE HAIR`; saving it updates both the prop expression and
  the addon's required creature-metadata YMT.

### Fixed

- Saving head-prop settings preserves the real prop ID (for example, `065`)
  instead of rebuilding or renumbering the prop entry.

## 1.8.3 - 2026-09-06

### Added

- Blacklist group selectors and blacklist export results can be filtered by
  partial text without losing the active or checked selections.
- Model and texture file pickers remember separate folders between sessions.

### Fixed

- Prop model and texture imports now preserve every existing component and prop
  entry in the target YMT, preventing unrelated clothing metadata changes.
- Multi-texture component imports now read texture metadata from its exact
  unaligned array offset instead of shifting texture IDs after the first entry.

## 1.8.2 - 2026-09-04

### Fixed

- Male JBIB clothing numbers now match the in-game clothing store instead of
  resolving to the preceding model.

## 1.8.1 - 2026-09-04

### Added

- Blacklist export results can be previewed in the existing clothing model
  viewer by double-clicking a row or choosing `PREVIEW SELECTED`. Texture-level
  rules open the exact matching restricted texture when it is available.

## 1.8.0 - 2026-09-04

### Added

- `BLACKLIST EXPORT...` lists every custom model and applicable texture assigned
  to a selected business/group. Selected rows can be extracted to an editable
  folder, or the complete group can be exported as one ZIP.
- Exported bundles include their original repository paths and a manifest.
  Edited ZIPs or extracted folders can be reimported in bulk; every replaced
  YDD/YTD is backed up first.

### Fixed

- Blacklist lookups and automatic updates now skip the commented Lua example
  and target the live freemode blacklist table.

## 1.7.6 - 2026-09-04

### Fixed

- FEET imports and heel/sound edits preserve every existing YMT texture array,
  preventing LOWR (and other clothing categories) from being altered.

## 1.7.5 - 2026-09-02

### Added

- FEET YMT settings now include a shoe-sound dropdown alongside heel height.

### Fixed

- Preserve untouched YMT component metadata when importing clothing, preventing FEET imports from altering LOWR settings.

## 1.7.4 - 2026-08-31

### Fixed

- Model imports preserve existing component texture metadata instead of
  regenerating it while appending a new item.
- Prop imports accept legacy YMT texture layouts without falsely reporting that
  an existing prop changed.

## 1.7.3 - 2026-08-26

### Fixed

- The optimiser and repository QC now recover polygon totals from a model's
  real index buffer when third-party YDDs incorrectly declare zero triangles.
- These malformed-but-renderable models can now generate reviewed LODs instead
  of reporting `HIGH 0` and failing the Medium reduction check.

## 1.7.2 - 2026-08-24

### Fixed

- LOD generation now updates the serialized index, triangle, and vertex counts;
  OpenIV and the utility therefore report the same reduced polygon totals.
- Candidates are reloaded and rejected before apply/export if polygon metadata,
  vertex indices, shader bindings, or texture references are inconsistent.
- Model imports now verify that every existing drawable and prop YMT entry is
  unchanged before writing the appended entry, preventing adjacent-slot damage.
- Optional texture compression preserves unsupported source formats instead of
  aborting a texture batch partway through.

### Added

- `EXTERNAL YDD...` opens the optimiser for clothing that is not in the active
  repository and exports the reviewed YDD with all detected sibling YTDs.

## 1.5.4 - 2026-08-22

### Added

- Blacklist selectors now combine current Panel businesses, common vRP service
  groups, and restriction values already used by the selected EUP repository.
- Multiple groups can be selected and saved as the server's existing
  pipe-separated access rule, such as `LEO|LSFD`.

## 1.5.2 - 2026-08-12

### Fixed

- FEET imports now rebuild the creature-metadata file referenced by
  `SHOP_PED_APPAREL`, preventing existing heel-height entries from being ignored
  when that referenced file is missing or incorrectly named.
- The importer backs up and rolls back the companion metadata together with the
  shoe model, textures, and component YMT if an import fails.

## 1.5.1 - 2026-08-12

### Added

- Import multiple texture YTDs onto an existing clothing item in one operation.
- Optionally assign each imported texture to a different business, leave it
  public, or use `APPLY TO ALL` for a shared assignment.
- Replace an existing custom clothing item with a new model and complete set of
  textures while keeping its clothing ID and blacklist entries.
- Edit heel height from `YMT SETTINGS...` for indexed `FEET` items.

### Fixed

- Full item replacement now retargets embedded model and texture names, removes
  obsolete textures, updates the drawable's YMT texture metadata, and rolls the
  operation back if any step fails.
- Heel-height saves update both the component YMT expression modifier and the
  creature-metadata YMT referenced by `SHOP_PED_APPAREL`, repairing or creating
  that companion file when needed.
- Per-texture blacklist controls are disabled when the complete drawable is
  already restricted, because the drawable rule takes precedence.
- Import summaries now report the exact drawable and texture blacklist changes.

### Known limitation

- Prop import is not supported yet, so hat hair scaling/cutting settings are not
  exposed by the utility.

## 1.5.0 - 2026-08-12

### Added

- Load current custom-business names from the BadlandsRP Panel's public
  endpoint, with manual refresh and an offline cache.
- Automatically update the matching male or female Lua clothing blacklist when
  importing a model, duplicating an item, or importing a texture.
- Assign model imports and duplicates as complete-drawable restrictions, while
  texture imports restrict only the new texture.

### Security

- Documented that the business-list endpoint is the utility's only direct
  network request.
