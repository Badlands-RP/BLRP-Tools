# BLRP Audio Occlusion

Windows utility for editing how sound travels between rooms and through doors
and windows in FiveM interiors. Open **Audio Occlusion** in the BLRP Tools Hub
or run `BLRP.AudioOcclusion.exe`.

## Desktop workflow

1. Click **Open map folder** and select the resource containing `fxmanifest.lua`
   and `stream`. You can also drop the whole folder onto the window or executable.
2. Choose the interior and **Placement for export**. Open **Files** to check
   the matched assets and any warnings.
3. Scroll over the floor plan to change floors. Right-click inside a room or
   outside the building to place the sound source.
4. Click a room to edit its sound settings or a portal to adjust how sound
   passes through the opening. Move the source to the other side to check
   one-way paths.
5. Click **Export to map** to update the selected resource. Repeat for each
   placement. Reopening the map restores the saved mix for each interior.

## Floor plan and 3D view

- **2D plan** — Drag to pan, use Ctrl + wheel to zoom and click **Fit** to
  reset the view. Use the floor selector or the wheel to change elevation.
- **3D view** — Drag to orbit, middle-drag to pan and scroll to zoom. Enable
  **Cut roof** to hide collision triangles above the selected height and check
  that the portals line up with the openings.
- **Sound preview** — Adjust **Source range (m)** and **Volume (%)** for the
  current session. The dashed circle shows the source range. Blue is quiet,
  mint is loud and each percentage estimates the volume at a room marker.
  Right-click either side of an exterior portal. The shading shows how much
  range remains after reaching the opening and accounts for its direction
  and loss. Outdoor shading excludes the current floor's room footprints.

The defaults model BLRP's pma-voice **Normal** mode with native audio.
The talker proximity is **4 m**. The **12 m** listener search radius only
selects potential recipients. Ordinary speech uses native audio without a
fixed volume override, so **100%** represents the unattenuated source.
Custom voice zones can change the range.

The preview follows the strongest route through up to five portals. It accounts
for distance, room damping and fade, and assumes maximum loss for attached
objects. **The preview is an estimate.** Check the result in FiveM with the
server's audio and voice settings.

## BLRP preset

Choose **BLRP preset · whole interior** to apply the Sandy Shores Fleeca
settings to the selected MLO. This opens every eligible portal both ways,
including exterior portals. It resets room damping to 0%, unmarked loss to
70% and fade to 0–50 m. Attached models use 50% maximum occlusion, or 80%
for recognized vault doors. The preset leaves excluded portals alone.

The tool checks door extensions, local fragment glass windows, known Fleeca
models and matching model filenames. It keeps existing positive door and
glass flags. Review **Attached models** for each portal, especially when
models come from another resource or only a hash is available. The popup
checkboxes change every attachment on that portal. Empty openings have no
model to flag. Save the mix or export when ready. Applying the preset only
changes the editor session and leaves the source controls as set.

## Rooms and portals

Select a room to adjust **Damping (%)**, **Unmarked loss (%)**, **Fade start (m)**
and **Fade length (m)**. Unmarked loss applies to openings without attached
models. Room 0 represents the outside.

Click a portal line or dot to open its controls.

- **Zone guide** — Drag the slider from **Off** to 50 m in 0.5 m steps.
  **Off** removes both paths for this portal and turns it red. Yellow shows
  the slider setting in each allowed direction. Click **Fit zone** to see
  both arrows. Sound can still travel beyond the yellow area.
- **Sound direction** — Choose **Both ways**, **Inside → outside only** or
  **Outside → inside only**. Between interior rooms, the menu shows the room
  names and IDs. Check the arrows on the plan.
- **Glass** — Tick for glazing. A diamond marks the portal on the plan. Check
  **Attached models** before ticking **Door**. An entrance may list only the
  glass above it. Ticking **Door** applies the flag to the listed models and
  cannot attach separate door leaves.

Press **Esc** or select a room to close the controls. The editor skips portals
with flag 4 and portals that connect a room to itself.

The YMT stores the allowed paths. For attached models, the editor converts
the guide to maximum occlusion using `1 - metres / 50`. For example, 0.5 m
exports `MaxOcclusion = 0.99`. The game has no per-portal distance field.
This value cannot predict the exact change in perceived loudness. The heat
map estimates volume using source range and room fade beyond the guide.

Check **Exterior paths** for the number of enabled paths into and out of the
interior. Blocking one window leaves the other entrances available. A single
room can span several visible floors.

Empty openings share the originating room's loss in DAT151. If their settings
agree, the editor exports that loss. If they differ, it keeps the room setting
and writes a warning to `audio-notes.txt` beside `mix.json`. The mix retains
each preview and any glass marking for an opening without a model.

## Map export

**Export to map** compiles and reloads the native files, writes them into the
selected resource and verifies the installed bytes. It leaves the YTYP, YMAP
and YBN files unchanged.

- `stream/<placement>.ymt` contains the sound paths for one placement.
- `blrp_<hash>_game.dat151.rel` sits beside `fxmanifest.lua` and contains the
  room settings shared by all placements of the same MLO archetype.
- `source/audio/<room-name>/` holds `mix.json`, editable YMT and REL XML, and
  any export notes.
- `fxmanifest.lua` gains missing `files` and `AUDIO_GAMEDATA` entries while
  keeping the existing map registrations.

The source folder uses the first playable room name, such as `psb_hall` at
Pacific Standard. If that name is taken, the editor adds the archetype hash.
Older hash-named folders move to the readable name on the next successful
export. The native filenames stay the same.

**Save mix** and **Load mix** let you keep a separate JSON copy. Use the same
YTYP file and archetype when loading it. Older mixes default to both directions.
Opening a map or its `stream` folder restores compatible map mixes even after
a YTYP update. The editor checks the archetype, room and portal counts, and
ordered attachment models. New mixes also record room names, portal endpoints
and corners in a layout fingerprint. Review recovered assignments under **Files**
before exporting, especially with older mixes that lack this fingerprint.
Incompatible revisions open with defaults and a warning. Opening leaves the
saved file untouched. Export to map backs up a changed revision as
`mix.previous-<id>.json` beside the new mix.

Without a saved mix, the editor starts from defaults. It does not import existing
YMT or REL overrides and may block overwriting files without matching sources.

## Inputs and troubleshooting

The editor scans `stream` for YTYP interiors and matches YMAP placements by
archetype hash. It uses the YMF interior bounds to find local YBN collision.
When no bounds are listed, it checks the physics dictionary or archetype hash.

- **Missing floors** — The plan uses collision triangles grouped by room ID
  and falls back to YTYP room boxes. Stairs, furniture and missing room IDs
  can affect the detected levels. For a single room with an empty box, a
  matching YBN with room 1 floor triangles can supply the plan.
- **Missing or duplicate files** — Check **Files** and resolve duplicate
  stream names. Use **Manual files** to select collision or add assets from
  another resource. Export requires a matching YMAP placement.
- **Separate resource** — Open a stream folder or a loose YTYP and choose
  **Export FiveM…** to write a standalone resource into an empty folder.
  Editable files go in its `source` folder.

## FiveM listening test

1. Back up the map and use a test server on the intended game build. The
   development server uses build 3095. Check for duplicate YMT filenames and
   competing audio definitions for the same interior.
2. Restart the updated map and reconnect. For a standalone export, start the
   audio resource after the map. Check the console for streaming or audio
   registration errors.
3. To test solo, park a vehicle with a siren outside the entrance. If the
   siren stays on after you exit, leave the vehicle in place and walk from
   outside into the lobby, then into the next room.
4. For a controlled comparison, save the original mix separately. On a test
   copy, turn every exterior portal **Off** and check that **Exterior paths**
   shows zero in and out. Export, restart and reconnect. Repeat with just one
   portal at 50 m. Keep the source and listener in the same positions. If both
   sound alike, check resource loading and try a second sound source before
   adjusting the slider. Restore the original mix and export again.
5. Compare the same listening positions with the door open and closed. Repeat
   upstairs and downstairs. To test the reverse direction, put a sound source
   inside and listen outside.
6. Test proximity voice separately with another player. Check both directions
   and confirm that nearby interiors still sound as expected.

## Build

Run these commands from the BLRP Tools repository root in PowerShell on
Windows x64 with the .NET 8 SDK installed.

```powershell
dotnet publish .\apps\AudioOcclusion -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -o .\release\AudioOcclusion
& .\release\AudioOcclusion\BLRP.AudioOcclusion.exe
```

For a development run, use `dotnet run --project .\apps\AudioOcclusion -c Release`.
`Build-Package.ps1` includes the tool in the Hub bundle and requires the suite's
other dependencies and submodules.

## Developer checks

Run the map check against Pacific Standard in the sibling server checkout.
It compares installed audio with the saved mix when present and tests repeated
exports against a temporary manifest. The original map stays unchanged.

```powershell
$map = '..\BadlandsRP\resources\[custom_maps]\[civilian]\map_blrp_pacific'
& .\release\AudioOcclusion\BLRP.AudioOcclusion.exe --check-map $map | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Map check failed' }
```

The stream check lists the interiors and tests the first one. Change `$stream`
to check another map.

```powershell
$stream = '..\BadlandsRP\resources\[custom_maps]\[civilian]\map_littleseoul-weazlenews\stream'
$out = Join-Path $env:TEMP ("blrp-audio-" + [guid]::NewGuid())
& .\release\AudioOcclusion\BLRP.AudioOcclusion.exe --check-stream $stream $out | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Audio check failed' }
Get-ChildItem -LiteralPath "$out\source"
```

Expect `PASS` and exit code 0. Review the editor, plan and collision PNGs.
For an exterior portal, compare `blocked.png`, `both-ways.png` and `portal.png`.
The check exercises the slider, glass flag, directions, mix restoration and
native export and reload. The test resource uses the initial mix.

To check individual files, use
`--check interior.ytyp placement.ymap collision.ybn empty-output-directory`.

## Dependencies

The editor uses the CodeWalker and SharpDX libraries in `shared/lib`.
Placement hashes, local portal indices, route keys and audio defaults follow
[gtav-audio-occlusion](https://github.com/pedr0fontoura/gtav-audio-occlusion).
