---
paths:
  - "overlay-templates/**"
  - "source/CapFrameX.OSD.Integration/StarterDesigns/**"
  - "source/**/OverlayDesignStarterCatalog*.cs"
  - "source/**/OverlayHybridStarterTest.cs"
  - "source/**/OverlayLogoTileTest.cs"
  - "scripts/New-AnimeOverlayArt.py"
  - "source/CapFrameX/Icons/New-OverlayLogoTiles.ps1"
  - "source/CapFrameX/Resources/OverlayGraphics/**"
---

# Starter designs

## Capture Session starter

"Capture Session" (`overlay-templates/Capture-Session.json`, catalog version 36, listed after the
Performance Strip) is the metric-heavy design for benchmark sessions around the run history tile: a
column of dark cards (`#0A101AE6`, outlined in the brand blue at 35 %), 360 × 680 design units at
scale 1, in Bahnschrift. From the top: a header in the brand blue `#0271F9` with the CapFrameX banner
(`OsdLogoPresets`) and "CAPTURE SESSION"; the capture status and timer, the game and graphics API, and
cells for present mode, frame generation factor and upscaler version (the last two need the in-game
renderer and read "N/A" elsewhere); the current frame rate large in the first column and the current
frame time in the same size from the second column on, so both share their captions and baseline
(a smaller frame time sat higher; it spans the third column too, so "16.67 ms" keeps its size), and a
wider gap below them (first a small right-aligned frame time in the top right corner, which looked
lost), then average, 1% and 0.1% low,
P1, P0.2 and the average frame time; GPU and CPU busy time, PC latency,
animation error, stuttering and GPU busy deviation; a frame pacing chart with the stutter threshold
(× 2.5) over labelled grid lines; last the run history, which reserves three runs, the default of
`SelectedHistoryRuns`. Every cell is a metric with its caption on top (10 units, `#8EA2BD`) over its
white value; the frame rate statistics keep their empty unit through `valueScale` 1 when the binder
adopts the source's "FPS". It binds semantic keys only. The file was generated through the editor's
model (`OsdDesignDocument`), so it is stored as the editor saves it; change it in the designer. Its
frames leave room below every text: at 100 and 110 % zoom the session cells, 32 units high at first,
cut one pixel row off the descender of "Composed: Flip"; they are 36 high now.

The design made a gap visible: `OverlayService.SetCaptureTimerValue` keeps the classic entry's text
with its unit ("12 s"), which RTSS shows as it is, and `OverlayTelemetryService` read no number from it,
so a tile bound to `captureTimer` never showed a value. It now drops the source's unit before it reads
a classic number: the tile shows the seconds of a capture, the countdown before a delayed one ("-3 s")
and "0 s" between captures. Tests: `CaptureSessionShowsTheCaptureItsMetricsAndTheRunHistory`,
`CaptureSessionTilesDoNotCutOffTheirTexts` (renders it at 100, 110 and 150 % with and without more
room below every text), `TheCaptureTimerReadsTheSecondsOfTheTextTheOverlayServiceWrites`.

## Generic hardware starters

APEX 3D, REDLINE and the FUSION starters (ARL, RPL, Ryzen) fit a CPU and GPU family, not one model:
they name the installed hardware with `gpuNameShort`/`cpuNameShort`, show no model-specific graphics
(`Resources/OverlayGraphics/SOURCES.md`) and bind every sensor portably. FUSION's P-CORES and E-CORES
tiles are roles of one core type, `role:cpu-loads|P` and `|E`. The runtime binder
(`OverlayRuntimeSourceBinder`) and the editor (`OsdDesignDocument.BindPresetSources`, which binds an
unmodified starter when the designer opens it) filter the family alike; keep them in sync, the parity
tests compare both. The editor keeps the type in the bound key (`device|family|unit|P`), so refreshing
the members adds that type only. The FUSION bar tiles fix the bar height but not the width (32 columns),
so their bars spread over the whole tile whatever the core count. Max clocks per core type come from `cpuPCoreClock`/`cpuECoreClock`
(sensors `CPU P Max`/`CPU E Max`). The former model-specific presets were renamed but keep their
profile IDs (`idPresetId`); `PreviousNames` lets an upgrade replace an unmodified copy under its old
name, unless another profile already has the new one. The prebuilt Controls must contain the
core-type roles: without them the designer leaves FUSION's P/E tiles unbound (the overlay binds them).

## Panther Lake starter

"Panther Lake - Arc Aurora" (`overlay-templates/Panther-Lake-Arc-Aurora.json`) is bound to the cores of a
Core Ultra X7 358H and names its Arc B390. Its GPU row mirrors the CPU row below it: load, temperature,
power, clock. The temperature came with catalog version 38, when CapFrameX learned to read it
(`.claude/rules/hardware/intel-gpu-temperature.md`); shared memory moved beside RAM and GAME RAM for it.
The two temperatures stand above each other as GPU TEMP and CPU TEMP; the latter was called PACKAGE, which
nobody read as a temperature.
Every other starter with GPU readings binds `gpuTemp` already, as does the 2.0 design of this name
(`CapFrameX.Service.Shared/overlay-designs`), so they needed no change. Test:
`PantherLakeArcAuroraShowsTheSameReadingsOfTheGpuAndTheCpu`.

## Anime starters

CHERRY BLOSSOM, NEON NIGHT and LUNAR (`overlay-templates/Anime-*.json`, catalog version 24) embed
original artwork from `scripts/New-AnimeOverlayArt.py`: a banner and a character image whose head rises
above it (provenance: `Resources/OverlayGraphics/SOURCES.md`). The channel name is a text tile with the
placeholder `@channel_name`. Labels use CxLang's source spelling (`Framerate`, `1% Low`, `Frametime`,
`GPU Load`, ...), never hand-written translations; tile labels keep their text and do not follow the
overlay language. A design saved through the editor or MCP is bound to the PC (`sensor:`/`metric/`
keys): map them back to semantic keys before shipping it as a starter.

## DUOLINE starters

Five starters (`overlay-templates/DUOLINE-*.json`, catalog version 25) share one vertical layout in the
colors of a GPU and CPU vendor: Radeon + Ryzen, GeForce RTX + Ryzen, Radeon + Intel Core, GeForce RTX +
Intel Core, Arc + Intel Core. Each device has a block under a header bar in its vendor's color that names
the installed model (`gpuNameShort`/`cpuNameShort`), the GPU above the CPU, with usage, temperature,
clock, power and VRAM/RAM (label left, value right). Below them sit the frame time graph, the current
FPS and the frame time. Both header names carry the dark color as their value color, and the design's
text color is dark too: until 2026-11-21 the native metric drew every text reading in the theme's
subtext (the design's text color) and ignored its value color. The files are stored as the editor saves them;
`DuolineStarterShowsTheGpuAboveTheCpuInTheColorsOfTheirVendors` checks layout and colors.

## Hybrid starters

Hybrid Benchmark, Hybrid Compact and Hybrid Thread Deck (`StarterDesigns/hybrid-*.json`) embed the
linked row profile, whose length only the user knows. Their row block follows its rows
(`classicRowsAutoHeight`, the editor's "Height follows the rows"): widget height 0 and no panel
`frameHeight`, so the renderer measures every row and graph and nothing is clipped. It grows
downward, so it is the last tile, below the headlines, the frametime strip or the thread loads; the
editor rejects a tile below it and such a block inside a container. Its editor frame height only
reserves room, and `OverlayRuntimeSourceBinder.GrowFrame` takes that reservation from the editor
metadata when a group above it grows (16 threads already grow Hybrid Thread Deck's loads), as the
editor does. Hybrid Thread Deck draws its thread loads in its cyan accent on the neutral panel
(catalog version 26, which replaces unmodified version-1 copies). The files are the gallery presets
applied as the editor applies them (native measured canvas conversion, no host sources). Tests:
`OverlayHybridStarterTest`.

## CapFrameX logo tiles

The palette's "CapFrameX banner" and "CapFrameX logo" (`OsdLogoPresets`, OSD Controls) are image tiles
in the brand blue `#0271F9` that draw the white and lime mark with fit `contain` and no padding. The
banner spans the whole overlay at its ratio of 5:1 (`BannerAspectRatio`): every column of a grid with
`Height` = width / 5, the full width of a canvas. The logo is a square: one grid column, or 96 x 96. In a
container both shrink to its height. A frame of another ratio (the overlay widened later, a resized
tile) shows more blue beside the logo instead of distorting it; the tile color stays editable, so the
logo also sits on a dark tile. The transparent PNGs (1280 x 256, 512 x 512) are rendered from the masters
in `Icons/CX_Concepts/Production` by `source/CapFrameX/Icons/New-OverlayLogoTiles.ps1` into the OSD
Controls' `Resources/Logos`, so the prebuilt Controls must contain them. Tests: `OverlayLogoTileTest`.
