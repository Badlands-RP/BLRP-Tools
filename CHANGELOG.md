# Changelog

## v1.0.68

- Clothing Utility 1.10.16 warns about missing mipmaps in models, texture files and replacement previews.

## v1.0.67

- Audio Occlusion restores compatible saved mixes after YTYP changes and adds a whole-interior BLRP preset with door and glass detection.

## v1.0.66

- Clothing Utility 1.10.15 supports up to 255 clothing models per category and gender in addon 5, with updated FiveM clients and server.

## v1.0.65

- Clothing Utility 1.10.14 simplifies routine texture naming messages and retains prominent warnings for issues that need review.

## v1.0.64

- Clothing Utility 1.10.13 clarifies the difference between the YTD filename and the internal texture name during replacement.

## v1.0.63

- Clothing Utility 1.10.12 checks texture names and layouts before replacement, fixes names where possible, and warns when the design may look wrong.
- Click any replacement comparison panel to open a larger interactive preview.

## v1.0.62

- Clothing Utility 1.10.11 adds per-texture access review and editing from Set item access, with an interactive model preview.
- Search groups in the Group clothing bundles dropdown independently of the clothing-row filter.

## v1.0.61

- Clothing Utility 1.10.10 adds synchronized rotation, pan, and zoom to texture replacement comparisons and improves restored-window layout.

## v1.0.60

- Clothing Utility 1.10.9 lets you override automatic texture mappings before applying a bulk replacement. Return from the before/after review to remap and regenerate previews.

## v1.0.59

- Clothing Utility 1.10.8 adds bulk texture replacement for custom clothing with front/back comparisons and automatic recovery copies.
- Renames the group export reimport action for clarity.

## v1.0.58

- Open Audio Occlusion from the Hub and select a FiveM map folder. Inspect MLO rooms and portals on a floor plan or in the 3D collision view.
- Place a sound source, adjust room settings and edit portal direction, glass and door flags. The yellow zone is a visual guide. Sound can travel farther in FiveM.
- Export the selected placement directly to the map. The editor saves an editable mix, verifies the native audio files and updates `fxmanifest.lua`.

## v1.0.57

- Replace one existing clothing texture from Import & Edit, with an automatic backup. Keeps the model, other variants, clothing number, and access rules unchanged.
- Remember the selected clothing repo across restarts, even when its drive is temporarily unavailable.
- Choose System, Light, or Dark in grzyClothTool appearance settings. The choice is saved.

## v1.0.56

- Clothing Utility 1.10.6 adds a stable task layout, clearer import/access controls, and individual clothing ZIP exports.
- Local edits identify the target workspace; thumbnail rendering no longer implies public upload.

## v1.0.54

- Keep newly exported liveries grouped after the last existing livery in carcols.meta, ahead of following horns and other upgrades.
- Put a vehicle's first livery at the top of visibleMods while preserving existing entries, comments, formatting and livery slot numbers.

## v1.0.53

- Generate vehicle wireframes and livery templates directly from the selected car, without queued artwork or modkit setup.
- Preview the flat UV layout and export a transparent PNG at 2048 × 2048 by default.
- Automatically select recognised livery surfaces, with manual surface and UV selection for custom models.
- Choose optional reference artwork, line colour and 1024 / 2048 / 4096 export sizes.
- Added a step-by-step template creation guide in Help.

## v1.0.52

- Clothing Utility 1.9.5 generates creature metadata for all occupied shoe slots, including shoes with zero heel height. Deleting a shoe updates the same metadata.

## v1.0.51

- Changed Loading Screen Tool export to keep existing active images in order, append only project images that are missing, skip exact duplicates, and close active numbering gaps.
- Updated the action label and result summary to show kept, added, skipped and renumbered images.

## v1.0.50

- Replaced separate metadata insertion steps with one reviewed vehicle setup flow for carcols, carvariations and modkit registration.
- Added automatic discovery of shared metadata files, with manual choices when destinations are ambiguous.
- Added safe repair of identical duplicate modkits and clearer diagnostics for conflicting definitions.
- Read stock livery templates directly from GTA; only new custom livery YFTs are exported to the repository.
- Fixed stock livery previews and automatic selection of equivalent stock templates.
- Updated Help with the simpler setup workflow.

## v1.0.49

- Added a shared-modkit override to export liveries for every vehicle using the same kit, with affected models listed in review.
- Preserved livery template rules for hiding vehicle extras during export.
- Added all 19 business permissions to the livery access dropdown, plus custom permission support.
- Improved batch errors to identify the affected vehicle and artwork.
- Fixed carcols ID mismatches when converting registered modkits.
- Added preview loading progress and step-by-step how-to guides in Help.

## v1.0.48

- Added existing-livery browsing with in-game Lua names and searchable, styled selectors.
- Added YFT-only artwork replacement, preserving filenames, slots, Lua names and access rules.
- Added independent primary and secondary paint colours and finish previews.
- Redesigned Scene settings with Paint, Lighting and Scene pages.
- Fixed Pantor and Blimp3 previews and automatic camera framing between vehicles.
- Paint finishes are preview-only studio approximations.

## v1.0.47

- Overhauled Livery Studio with a modern dark interface, searchable addon vehicle discovery, and bulk livery creation and exports.
- Added real vehicle 3D previews with or without liveries, smoother camera controls, lighting, paint, body-part settings, custom backgrounds, and screenshots.
- Automated YFT building and verification, export destinations, metadata updates, and consistent vehicle filenames and Lua entries.
- Added dedicated modkit conversion, master-list registration, portable file discovery, and conversion-only exports without artwork.
- Fixed mixed-vehicle modkit selection, access and permission handling, background placement, and export cancellation and rollback.
- Added built-in Help and clearer handling of encrypted or unsupported models. Offline previews still require FiveM validation.

## v1.0.46

- Clothing Utility 1.9.4 automatically optimises incoming YTDs during import, replacement, and duplication. Oversized maps are resized to fit within 2048 pixels while preserving aspect ratio. Re-encoding uses DXT1 for opaque maps and DXT5 when alpha is present.
- Model QC flags oversized and uncompressed maps, including textures embedded in YDDs, and graphics allocations over 16 MiB. Imports surface remaining issues for review.

## v1.0.45

- Clothing Locator opens and previews the streamed model and textures for each clothing number. LOD and other backup copies are skipped.
- Use **Delete Item** to remove streamed files and free a custom YMT slot for reuse, including slots with a missing YDD. Other clothing numbers stay stable.
- Use **Previous** and **Next** in **Preview Selected** to browse texture variants. Use **Blacklist Item** to restrict clothing that is already in the pack.
- **Keep Local Backups** is off by default. Enable it to retain originals in `.clothing-locator-backups`. Temporary rollback copies still protect edits that update multiple files.

## v1.0.44

- Improved readability in Clothing Utility's Batch Previews window.

## v1.0.43

- Fixed Loading Screen Tool tab colors so labels stay readable on the dark background.
- Replaced broad patch copying with brush and small preset masks using local inpainting. Only marked pixels change, and masks covering over 2.5% of an image are rejected.
- Added Preview Removal, Show Original, Clear Mask, and Save Changes controls. Previewing does not modify project images; saving checks that originals have not changed.
- Image backups now keep their original file extensions so they can be opened directly.

## v1.0.42

- Added a separate size check and resize button in Loading Screen Tool. It center crops project images to 1920×1080, lists changed files and their previous dimensions, and keeps originals in `.blrp-image-backups`.
- Added a UI removal tab with numbered WebP selection, common FiveM watermark and FPS corner presets, and a draggable custom area. Selected areas are filled from nearby image content; originals are backed up for visual review.

## v1.0.41

- Fixed the Batch Previews window becoming unresponsive under rapid progress updates. Export and upload work run outside the UI thread, and the window displays the latest progress at most four times per second.
- Keep the owned export dialog attached to the Clothing Utility window instead of presenting a separate taskbar entry. Standalone batch-preview windows remain accessible from the taskbar.
- Show an explicit cancelling state and check cancellation while indexing custom textures.
- Label the public preview URL and progress bar. Clothing Utility is now v1.9.1.

## v1.0.40

- Added Batch Previews to Clothing Utility, with saved folders, target build and export options.
- Export Rockstar and custom clothing for both genders and every registered texture as transparent WebP previews. Unchanged clothing is cached; new or modified models and textures are regenerated.
- Improved automatic framing, prop orientation, front-facing badges, empty-slot handling and facial-hair previews on a neutral reference head. Facial hair uses reviewed collection identities rather than geometry guesses.
- Added Backblaze Update + Upload: upload unique images by content hash, skip matching remote files, retry transient failures and verify checksums and public downloads. Application keys are masked and are not saved in export settings.
- Generate collection-based catalogue metadata for the updated clothing store. Images load individually from Backblaze instead of adding the complete image library to the FiveM resource download.

## v1.0.39

- Added Loading Screen Tool to the Hub and release package.
- Link a project image folder and active server backgrounds folder. Existing numbered WebPs keep their relative order while gaps close; new PNG, JPEG, BMP, GIF and WebP images are appended as numbered WebPs.
- Processing retains original source images and records processed inputs to avoid duplicate additions on later runs.
- Export synchronizes numbered WebPs to the active folder and removes stale numbered WebPs there, leaving other files alone.

Earlier changes are documented in `release-notes/`.
