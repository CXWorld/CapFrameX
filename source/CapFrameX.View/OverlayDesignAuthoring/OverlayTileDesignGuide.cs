using System;
using System.Linq;
using CapFrameX.OSD.Controls;

namespace CapFrameX.View.OverlayDesignAuthoring
{
    /// <summary>
    /// The reference an automation client reads before it designs a tile profile. It describes the
    /// tile document of <see cref="OverlayTileDocument"/>; ranges mirror OsdDesignDocument.Validate.
    /// </summary>
    public static class OverlayTileDesignGuide
    {
        private static readonly Lazy<string> Content = new Lazy<string>(() => Body
            .Replace("{KINDS}", string.Join(", ", OsdDesignDocument.WidgetKinds.Append("group")), StringComparison.Ordinal)
            .Replace("{SERIES}", string.Join(", ", OsdDesignDocument.ChartSeries), StringComparison.Ordinal)
            .Replace("{MAXTILES}", OsdDesignDocument.MaximumTiles.ToString(), StringComparison.Ordinal)
            .Replace("{FIELDS}", string.Join(", ", OverlayTileDocument.TileFieldNames), StringComparison.Ordinal));

        public static string Text => Content.Value;

        private const string Body = @"# CapFrameX tile overlay design guide

A tile profile is a saved design for the CapFrameX OSD: a canvas of tiles that show live readings
(FPS, frame times, temperatures, clocks, loads, ...), charts, text, icons and images. The in-game and
the hook-free renderer draw tile profiles; RTSS cannot (it always shows the classic row overlay).
The profile library is shared with the tile editor in CapFrameX (Overlay tab > tile overlay > Open
designer): everything you save here opens there, and the user can fine-tune it by mouse.

## Workflow

1. Orient: cfx_list_tile_profiles (saved profiles), cfx_list_tile_templates (gallery templates),
   cfx_list_tile_sources (readings and sensor families on this machine).
2. Create: cfx_create_tile_profile from a template (the quickest good-looking start), as a copy of a
   profile, or from your own tile document. A design file the tile editor exported (version 1, editor
   format cfx-grid) goes whole and unchanged to cfx_import_tile_profile, which adapts its hardware
   sensors to this machine and reports what it could not map.
3. Look: cfx_render_tile_profile returns a PNG made by the real OSD renderer. Check it after every
   change: clipped values, overlaps, empty tiles (a key without a reading) and contrast.
4. Refine: cfx_edit_tile_profile for targeted changes (one tile, one color), cfx_update_tile_profile to
   replace the whole document. cfx_get_tile_profile returns the current document with tile paths.
5. Show it: cfx_activate_tile_profile puts the profile on the OSD. It needs the in-game or the
   hook-free renderer (cfx_set_osd_options renderer=InGame or HookFree). While a profile is active,
   every saved change appears on screen immediately. cfx_deactivate_tile_profile returns to rows.

Where the overlay sits on screen (corner, margins, zoom, scale with resolution) is a global OSD
option (cfx_set_osd_options anchor/marginX/marginY/zoom), not part of a profile.

If the user has unsaved changes in the open tile editor, every library change is refused until they
save or discard them. Tell the user; never ask them to lose their work.

## Tile document

    {
      ""layout"": ""canvas"",
      ""width"": 320,
      ""tileOpacity"": 0.9, ""fontFamily"": ""Bahnschrift"",
      ""tiles"": [
        { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"", ""valueSize"": 36, ""valueColor"": ""#00C8FFFF"" },
        { ""kind"": ""metric"", ""key"": ""frametime"", ""label"": ""Frame time"", ""unit"": ""ms"", ""digits"": 1 },
        { ""kind"": ""chart"", ""key"": ""frametimes"", ""columnSpan"": 2, ""frameHeight"": 120, ""color"": ""#00C8FFFF"" }
      ]
    }

Document fields (all optional except tiles):
- name: the profile name. Output only; rename with cfx_rename_tile_profile.
- layout: ""canvas"" (default) or ""grid"". Canvas: every tile has a frame (x, y, frameWidth,
  frameHeight) and may overlap; required for containers. Grid: tiles flow left to right in
  `columns` and size themselves; coordinates are ignored.
- width: 220..1600 design pixels. Omitted on a canvas: fitted to the tiles.
- canvasHeight: 64..4096 (canvas). Omitted: fitted to the tiles. A canvas grows when tiles need it.
- columns: 1..4. Grid: number of columns. Canvas: a new tile defaults to width / columns per
  columnSpan, so columns 2 gives half-width tiles.
- gap (0..40, space between auto-placed tiles), padding (0..40, default inner padding of every tile),
  radius (0..32, corner radius of tile backgrounds), scale (0.5..2, scales the whole design).
- gridSize (1..128, default 8), showGrid, snapToGrid: editor canvas helpers; auto placement snaps to
  gridSize.
- tileOpacity (0..1, default 1): scales the background opacity of every tile. At 1 each tile shows
  its backgroundColor as given; a transparent tile stays transparent at any value.
- fontFamily: the one font of every text in the design (default Segoe UI), an installed font family
  such as Bahnschrift or Consolas. Tiles have no text font of their own; only an icon names its glyph
  font. Fonts that are not installed fall back to a system font.
- accent, tileColor, textColor: the defaults for every tile color left unset (see Tile colors):
  accent for titles, text, icons, bars, arcs and chart lines, tileColor for backgrounds, textColor
  for labels and values. Colors belong to the tiles: the tile editor edits them per tile and no
  longer shows these defaults, so prefer setting a tile's own colors.
- pixelShift: { ""intervalSeconds"": 10..3600, ""radius"": 1..32 } moves the overlay by one pixel per
  interval (OLED burn-in protection). Omit or null for none.
- fullWidth (default false): the overlay spans the screen between the left and right margins. The
  renderer scales the x and the width of every tile by the screen width over the design width;
  heights, text and padding keep their size, so charts get longer and text stays put. Design it at
  the width of a 1080p screen (width x scale = 1920, e.g. width 1280 at scale 1.5) and keep values
  and labels aligned to a tile edge, since a tile's interior grows on wider screens. The render tool
  and the editor show the design at its own width.
- edge (with fullWidth): ""top"" or ""bottom"" places the overlay at that edge whatever corner it is
  anchored to; omitted, null or ""anchor"" follows the anchored corner.
- tiles: the tiles, at most {MAXTILES} including nested ones.

Colors are ""#RRGGBB"" or ""#RRGGBBAA"" with alpha last: ""#20242CEB"" is 92 % opaque,
""#00000000"" is fully transparent (a tile without background).

## Tiles

Every tile is a panel (background, rounded corners, padding) with one widget inside. Fields shared
by all kinds:
- kind: {KINDS}. Default metric.
- label: the caption (metric/bar/gauge), the chart title, the group title; the layer name for the rest.
- x, y, frameWidth, frameHeight (canvas): the panel's frame in design pixels, relative to the canvas or,
  for children, to the container's inner area (its frame minus padding). Omit x and y (always both)
  to place a tile automatically in the first free spot; omit frameWidth/frameHeight to size it
  naturally. In cfx_edit_tile_profile, set them to null to recompute. Content is clipped to the
  frame. Minimum frameWidth on the canvas is 64 + 2 x padding (8 + 2 x padding for containers, icons,
  images and container children); minimum frameHeight 24.
- columnSpan (1..columns): grid columns the tile spans; on a canvas it sets the default width.
- padding (0..40), backgroundColor, borderColor, borderWidth (0..32): the panel. Omitted values use
  the document's padding and tileColor; the border is drawn while borderWidth is above 0.
- The colors of the widget inside: see Tile colors.
- family: an icon's glyph font. Text tiles take the document's fontFamily; a family on them is
  rejected.
- locked: editor-only, prevents moving the tile with the mouse.

## Tile colors

Every tile owns its colors. A field left out draws the default named after it.
- every kind: backgroundColor (tileColor), borderColor (#3A3A4A80).
- metric: labelColor (textColor), valueColor (color, then textColor), unitColor (the value's color).
  color is an older shared value color; prefer valueColor.
- text: color, the text (accent). icon: color, the glyph (accent).
- bar: color, the fill (accent); trackColor, the empty track (#3A3A4A80); labelColor (textColor);
  valueColor (textColor).
- gauge: color, the arc (accent); trackColor; labelColor; valueColor; defaults as for a bar.
- chart: color, the line (accent; with chartLines each line has its own color); labelColor, the title,
  scale and legend (textColor); valueColor, the currentValue badge (textColor); chartBackgroundColor,
  the plot area while showBackground is on (#0E0E16EE); chartBorderColor, its outline while
  showBorder is on, and its grid lines (#3A3A4A80).
- group: titleColor (color, then accent); labelColor, the member labels (textColor). As metrics:
  valueColor (color, then textColor) and unitColor. As bars: color, the fill (accent), trackColor and
  valueColor (textColor). As a heatmap: valueColor, the fully loaded cells (textColor), and
  labelColor, the legend and core type labels (textColor).
- runHistory: titleColor (color, then accent); color, the progress dots of completed runs and the
  result row (accent); labelColor, the count, pending dots, column captions, run numbers and deviations
  (textColor); valueColor, the runs' values (textColor). Outliers draw in red.
- classicRows, image and container: backgroundColor and borderColor only; the classic rows keep the
  colors of the Overlay tab.

Kinds:
- metric: one reading. key (a source key, see Keys), unit, digits (0..3 decimals), valueSize (10..128,
  value font size), labelPosition (top, left, bottom, none), labelSize and unitSize (6..72),
  align (left, center, right), valueLines (1..16, for multi-line text readings), showValue.
  valueScale multiplies the value (0.001 turns MB into GB; then set unit). valueFormat ""duration""
  shows seconds as a clock (h:mm:ss) instead of ""number"".
  A second reading in the same tile: secondaryKey, secondaryUnit, secondaryScale,
  secondaryDigits (0..6), separator (default "" / ""), for example temperature / power.
- bar: one bar. key, unit, minimum, maximum (the bar's range), digits, showValue. orientation
  (horizontal, vertical; default horizontal): a horizontal bar draws its label and value above a
  track of thickness px (1..128, default 8); a vertical one fills from the bottom up across the
  tile's width, with the value above and the label below the track, which takes the rest of the
  frame (in a grid, height 24..240 is its length). A vertical bar may be narrow: 8 px plus padding.
- gauge: ring gauge. key, unit, minimum, maximum, digits, startAngle (degrees, -3600..3600),
  sweepAngle (1..360), thickness, showValue, gaugeValueSize (10..128, the value's font size; omitted,
  the value is drawn in the design's text size of 14 and does not grow with the gauge; a value too
  large for the ring shrinks to fit it). In a grid, height (24..512) is the diameter.
- chart: live line chart. key is the series: {SERIES} (frametimes in ms, framerates in FPS per frame,
  framespersecond in FPS as counted over the second before each instant and drawn as a smooth curve,
  displaytimes in ms). label is the title, unit the axis unit. showBackground, showBorder,
  showLabels (axis labels and, with several lines, a legend), currentValue (badge with the latest
  value of key), showGridLines (horizontal lines at round values in the outline color, labelled
  right of the plot instead of the min/max labels), chartBorderWidth (0.5..8, the width of the
  outline and the grid lines in design units, drawn in whole pixels; left out, one pixel),
  chartLineWidth (0.5..8, the width of the chart's lines, every series and threshold alike, in
  design units, antialiased and at most 8 pixels; left out, one pixel). In a grid, height 24..240.
  chartLines (optional, 1..4) draws several lines on one axis instead of the single line of key:
  [{""series"": ""frametimes"", ""kind"": ""value""}, {""series"": ""frametimes"", ""kind"": ""stutter"",
  ""factor"": 2.5, ""color"": ""#E5534BFF""}]. kind ""value"" draws the series, ""stutter"" its adaptive
  stutter threshold: factor (1..10, default 2.5) x the moving average of the analysis chart. A
  threshold needs frametimes or displaytimes; the lines are all in ms or all in FPS; key must be
  the series of the first value line. color (default accent, threshold red) and label (legend text,
  up to 64 characters) are optional.
- text: static text. text (up to 500 characters, ""\n"" for a line break), valueSize (10..128, font size),
  align (left, center, right).
- icon: one glyph. glyph (1..16 characters, e.g. """" from Segoe MDL2 Assets or Segoe Fluent
  Icons), family (default Segoe MDL2 Assets), valueSize (10..128, glyph size).
- image: PNG or JPEG. dataUri (""data:image/png;base64,..."", at most 512 KB and 2048 x 2048 px),
  fit (contain, cover, stretch), opacity (0..1).
- group: many readings of one sensor family, e.g. every CPU core clock or thread load. Set groupKey to
  a family key from cfx_list_tile_sources and the members are filled in; a family that lists
  coreTypes there also takes its key followed by ""|P"" (or E, LPE, D, LP) for the readings of that
  core type alone. To give an existing group other readings, use the setGroupReadings operation.
  groupDisplay (metric, bar
  or heatmap), groupColumns (1..32), groupBarOrientation (horizontal, vertical), groupShowValues,
  groupShowLabels, groupByCoreType (a row per CPU core type), groupBarWidth, groupBarHeight,
  minimum and maximum (bar range), unit, digits, valueSize. groupMembers lists
  { ""key"", ""label"", ""isEnabled"" }: rename or hide members there. A template role with
  placeholder members binds to this machine's family as in a template: role:cpu-loads takes every
  thread load, role:cpu-loads|P only those of one core type (P, E, LPE, D or LP).
  groupDisplay ""heatmap"" draws one cell per member, shaded from idle to full load in valueColor
  under the title and an idle..maximum legend. Each
  cell shows its reading averaged over groupWindowSeconds (1..600, default 10). Members are ordered
  P-cores first with each core's threads together, and every core type forms a block of its own,
  labelled (P-Cores, E-Cores, ...) and side by side. Up to 16 cells share one row; more take the
  fewest rows at which the
  blocks need at most 16 columns (8 P + 16 E cores: 4x2 beside 8x2). The cells fill the tile's
  height; minimum and maximum set the range. Use it with a thread or core load family
  (role:cpu-loads).
- container (canvas only): holds tiles in `children`; build cards from several pieces (icon + text +
  metric). Containers nest up to 4 levels.
- classicRows: embeds the classic row overlay (the entries configured on the Overlay tab, see
  cfx_get_overlay_entries). height (24..2048), classicRowScale (0.5..2). classicRowsAutoHeight
  true makes the block as tall as its rows and graphs, so a long profile never clips; it grows
  downward, so on a canvas no tile may sit below it (frameHeight only reserves room in the editor)
  and it cannot sit in a container.
- runHistory: the run history of a benchmark session (capture settings: Run history, Aggregation) as
  a table: label is the title on the left, and right-aligned beside it the session's progress, a dot
  per run (filled for completed runs, red for outliers) and the count ""(3/5)""; then one row per run with its
  average and the two further metrics of the run history, a column of each run's deviation from the
  median in the metric the outlier detection compares, and the aggregated result. runs (1..20,
  default 3) reserves the rows; pending runs show dashes, so the tile keeps its height through a
  session, and a session of more runs shows the latest ones. showResult and showDeviation (default
  true) hide the result row and the deviation column. valueSize (10..128, default 14) is the text
  size. key stays runHistoryTable. On a canvas the tile is exactly as tall as its rows: frameHeight
  is computed from runs, valueSize, showResult and the padding, and the tiles below follow its lower
  edge when those change. Leave frameHeight out: updateTile refuses another height than the tile
  has, and in a new tile or a whole document it only says how tall the tile was.

Omitted fields get the editor's defaults: a metric takes label and unit from its reading, a chart
defaults to frametimes, an icon to Segoe MDL2 Assets.

## Keys

A metric, bar or gauge shows the reading named by `key`. Use:
- a source key from cfx_list_tile_sources (`key`), exact for this machine, or
- a semantic key (`semanticKey` there) such as fps, frametime, fps1pctLow, gpuTemp, gpuLoad, cpuLoad,
  gpuPower, cpuTemp, gpuClock, vramUsed, ramLoad, gpuHotSpot, vramTemp (the hottest memory module on
  NVIDIA), vramTempSpread (the hottest minus the coolest module) or vramChipTemp1, vramChipTemp2, ...
  (NVIDIA's memory modules one by one, partition order A0, A1, B0, ...). Saving binds it to this
  machine's matching reading.
A key that matches nothing is accepted but shows no value; the tools report it as a warning. Text
readings (isText, e.g. the GPU name or the game) belong in metric tiles; bars and gauges need numbers.

## Edit operations (cfx_edit_tile_profile)

An array, applied in order, saved only if all succeed. Paths are tile indices joined by ""/"":
""0"" is the first tile, ""2/1"" the second child of container 2. Each operation sees the result of the
previous one, so removing tile 1 shifts later paths.

    [
      { ""op"": ""setDocument"", ""values"": { ""tileOpacity"": 0.8, ""canvasHeight"": null } },
      { ""op"": ""addTile"", ""tile"": { ""kind"": ""gauge"", ""key"": ""gpuTemp"", ""label"": ""GPU"" } },
      { ""op"": ""addTile"", ""parent"": ""3"", ""index"": 0, ""tile"": { ""kind"": ""text"", ""text"": ""CPU"" } },
      { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""valueSize"": 40, ""frameWidth"": null, ""frameHeight"": null } },
      { ""op"": ""moveTile"", ""path"": ""4"", ""index"": 0 },
      { ""op"": ""removeTile"", ""path"": ""2"" }
    ]

- setDocument: values merge into the document fields; null restores the default (or the fit).
- addTile: appends to the canvas, or to the container `parent`, at `index` (default: the end).
- updateTile: values merge into the tile; null removes a field (default value, or automatic frame).
- moveTile: to `index` within `parent` (default: the top level). A change of parent re-places the tile.
- removeTile: removes the tile and its children.
- duplicateTile: a copy of the tile at `path` (with its children) becomes the next layer above it and
  takes the first free spot; give it its place with updateTile.
- resetColors: every color of the tile at `path` returns to its default.
Later tiles draw over earlier ones: index order is the layer order.

The commands of the tile editor work as they do there. Each needs a design that is valid at that
point, and changes it the way the editor's button does:

    [
      { ""op"": ""placeIntoContainer"", ""paths"": [""0"", ""1""], ""label"": ""GPU card"" },
      { ""op"": ""resizeContainer"", ""path"": ""0"", ""width"": 240 },
      { ""op"": ""mergeProfile"", ""profile"": ""Capture Session"", ""tiles"": [5] },
      { ""op"": ""setGroupReadings"", ""path"": ""3"", ""groupKey"": ""<family key>|P"" },
      { ""op"": ""addPreset"", ""preset"": ""cfxBanner"", ""index"": 0 }
    ]

- placeIntoContainer: the tiles at `paths` (one level, one is enough) move into a new container that
  is exactly their bounding box, transparent and without padding, so nothing moves or looks
  different. It takes the layer of the topmost tile (their paths change) and `label` as its name.
- trimContainer: the container at `path` shrinks to its children plus its padding; they keep their
  places on the screen.
- resizeContainer: `width`, `height` or both for the container at `path`. Its contents scale with it,
  evenly when only one side is given (the other follows); `scaleContents` false changes the frame
  only and refuses a size that would cut off a child. Setting frameWidth with updateTile never
  scales the children.
- mergeProfile: adds copies of the top-level tiles of the saved profile `profile` (all of them, or
  those at the indexes in `tiles`) below this design's tiles. They keep their arrangement and their
  look: what a tile left to its profile's defaults becomes its own. Scale, font, corner radius and
  tile opacity stay this design's; the canvas grows as needed.
- addPreset: a composed tile of the editor's palette as `preset`, at `index` within `parent` like
  addTile: stutterCharts (frame times and display times, each with its stutter threshold, in one
  container), cfxBanner (the CapFrameX banner across the whole width, 5:1) or cfxLogo (the square
  CapFrameX logo).
- copyStyle: the colors and border of the tile at `path`, a chart also its line widths, go to every
  tile of its kind on the same level (groups: of the same display).
- setGroupReadings: the group at `path` takes the readings of the sensor family `groupKey`, or of one
  CPU core type of it (`coreType`, or a key ending in ""|P""). Display, colors and width stay,
  numbered members stay numbered, and the tile grows for more members. This rebinds a group made
  for another CPU.
- numberGroupMembers: labels the shown members of the group at `path` 1, 2, 3, ...
- resetGroupMemberLabels: gives every member of the group at `path` the short name of its reading
  again (""P C1 T1"").
- fitGroupToContent: the group at `path` becomes as tall as its members need, also shorter.
- setBarOrientation: `orientation` ""horizontal"" or ""vertical"" for the bar at `path`; unlike
  updateTile it turns the frame along.
- enableCanvas: turns a grid design into a canvas whose tiles keep the frames the renderer gave
  them. Setting layout to canvas with setDocument places the tiles anew instead.

## Design advice

- An overlay sits over a game: keep it compact (a corner overlay is often 240..420 px wide), use
  semi-transparent dark tiles (alpha around CC..EB, or tileOpacity) or transparent ones, one accent
  color for titles, bars and lines, high contrast for values and two or three font sizes.
- Typical sizes at the default padding of 12: a metric tile with valueSize 28 and the label on top is
  about 90 px high; a chart needs 100..200 px.
- Render after every change. A clipped value means the frame is too small: enlarge it or set
  frameWidth/frameHeight to null to fit.
- Templates and existing profiles show good patterns; cfx_get_tile_profile on a shipped profile is a
  good way to learn how cards, groups and charts are built.

## Limits

At most {MAXTILES} tiles, 4 container levels and 512 renderer nodes (a group costs 4 plus one per
member); a saved design is at most 1 MiB.

## All tile fields

{FIELDS}
";
    }
}
