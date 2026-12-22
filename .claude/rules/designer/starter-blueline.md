---
paths:
  - "overlay-templates/BLUELINE-*.json"
---

# BLUELINE starters

"BLUELINE - Core Ultra X9", "X7" and "X5" (`overlay-templates/BLUELINE-Core-Ultra-X9.json`, `-X7`, `-X5`;
catalog version 37, listed in this order) are one design for the Core Ultra Series 4 desktop CPUs (Nova
Lake) and differ only in the badge at their top left and in their name. The design was made before the
launch, from the leaked configurations: up to 8 P- (Coyote Cove), 16 E- (Arctic Wolf) and 4 LP-E cores on
one compute tile (6+12+4 and 4+8+4 below it), 16+32+4 on the dual compute tile flagship, no
Hyper-Threading. It binds semantic keys and roles only: the badge shows a tier, the header beside it the
installed CPU (`cpuNameShort`), the GPU bar the installed GPU (`gpuNameShort`).

The badge is an image tile of 160 x 180 design units with a 320 x 360 PNG of
`Resources/OverlayGraphics/Intel/Intel-Core-Ultra-X9-Series-4.svg` (`-X7`, `-X5`; `SOURCES.md`). An image
tile draws its picture square, so the picture itself carries the rounded corners of the tiles (radius 12,
24 px in the PNG); the tile adds a thin outline. Beside it, down to its lower edge, stand the "NOVA LAKE"
header and the current frame rate, its 1% low and the frame time. The badge sets the colors, all measured
in it: the blue of its upper pattern rows (`#3244E3`; their mean `#1226B0` fills the header) is the accent
and the P-cores, the violet of its lower rows (`#9A41D4`; mean `#522D9A`, the GPU bar) the E-cores and the
stutter threshold, the pale blue of "Series 4" (`#AAE0FE`) the LP-E cores and, at 70 %, the captions, the
lettering's white (`#F2FDFF`) the values and its light blue (`#B7EEFF`) the frame time line. The tiles are
a near-black navy (`#04061E`). Derived, not pixels of the badge: the title of the P-cores (`#777AFF`, the
color of the glow gradient behind the lettering) and the tints of the clock values.

"BLUELINE - Core 9", "Core 7" and "Core 5" (`overlay-templates/BLUELINE-Core-9.json`, `-7`, `-5`; catalog
version 37, listed after the X designs) are the same design, tile for tile, around the badges of the Core
9, 7 and 5 of Series 4 (`Intel-Core-9-Series-4.svg`, `-7-`, `-5-`) and in their colors. The light blue of
the brightest rectangles at the badge's upper left (`#3ABDF3`) is the accent and the P-cores, the lavender
the numerals end in (`#D0B7FE`) the E-cores, the stutter threshold and the captions of the GPU bar, the
near-white "Series 4" begins with (`#EFFDFE`) the LP-E cores and the values, the pale blue it ends in
(`#ABDEFD`), at 70 %, the captions, the middle of the numerals (`#BDF0FF`) the frame time line. The mean of
the rectangles at the lower left (`#0A7ACC`) fills the header, the background's darkest blue (`#0040A3`)
the GPU bar and the chart's tile. Each is a color all three badges show: `#D3B1FE`, where the 9 ends, is
7 levels from every pixel of the 7. The tiles are the darkest blue darkened (`#00183D`, the frame rate
`#002257`), which no badge shows: tiles in `#0040A3` itself read as one blue area with the badge. The header
reads "NOVA LAKE" as in the X designs: the maintainer confirmed on 2026-12-05 that it applies to the Core 9,
7 and 5 of Series 4 too.

Each core type has a load card of its own (`role:cpu-loads|P`, `|E`, `|LPE`), as wide as the single-tile
flagship's cores need; `GroupColumns` 8, 16 and 4 wrap a dual-tile CPU into two even rows. Below them a
table shows every core's clock as a number (`role:cpu-clocks|…`): a row per core type, eight cells of a
fixed width (`GroupBarWidth` 54) over a flat line. Binding gives a group its source's unit, so a cell reads
"5650 MHz", which no narrower cell or card column holds; a vertical bar that flat shows no level, so the
line is one color. Loads and clocks each sit in a full-width container because a growing tile moves only
the tiles below it that it overlaps: a container moves every tile below alike. On a CPU without LP-E cores
the LP-E card and clock row stay empty.

Until catalog version 37 there was one such design, "BLUELINE - Nova Lake" (version 29): no picture, a
blue header with a rail per core type, azure, cyan and ice blue cards. The X9 design keeps its profile ID
(`idPresetId` `BLUELINE-Nova-Lake`) and names it in `PreviousNames`, so the upgrade turns an unmodified
copy into "BLUELINE - Core Ultra X9" and leaves an edited or renamed one alone; X7 and X5 are added. On
2026-12-05 a fresh version-36 library and a copy of the development PC's library both upgraded so. The
six files were built from the former design's tile document through the editor's model
(`OverlayTileDocument`, `OsdDesignDocument`), so they are stored as the editor saves them; change them in
the designer, all six alike. Tests: `BluelineStarterShowsItsBadgeAndTheLoadAndClockOfEveryCore`,
`BluelineStartersDifferOnlyInTheirBadgeAndName`, `BluelineSeriesShareTheirLayoutAndDifferInTheirColors`,
`BluelineCoreUltraX9KeepsTheProfileOfBluelineNovaLake`, `BluelineStarterShowsEveryCoreOfAnyNovaLakeCpu`, and
`BluelineTilesDoNotCutOffTheirTexts`, which renders every metric and text alone with and without more room
below it: the tiles fill their frames and stand a gap apart, so the frames cannot grow in place as in the
AQUALINE test.
