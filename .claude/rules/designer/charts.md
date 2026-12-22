---
paths:
  - "source/**/OverlayRuntimeDesign.cs"
  - "source/**/OverlayChart*.cs"
  - "overlay-templates/Performance-Strip.json"
---

# Tile designs: charts

## Counted frame rates and grid lines

A chart's series `framespersecond` ("Frames per second (counted)") draws the frames presented in the
second before every instant, as a frame counter counts them, instead of 1000 / frame time of each frame
(`framerates`). The native core (`CountedFramerate.h`) runs a frame counter linearly between frame
timestamps, so a steady stream reads its exact rate and a frame-generation pair counts as two frames;
it samples the count every 50 ms of stream time (aligned, so the shape does not change while it
scrolls) and draws Steffen's monotone cubic through the samples, one point per pixel column: smooth,
without peaks or dips the counts do not have. A 1920 px strip costs about 70 µs per rebuild including
the coverage raster, whatever the frame rate (per-frame rates: 80 to 290 µs at 60 to 500 FPS;
`chart_perf_bench`). The scale is the frame rate scale with the median at 70 % (60 FPS on 0..100), and
the scene keeps one more second of history (`kCountedFramerateLookbackMs`). It is FPS like
`framerates`: both may share a chart, a stutter threshold may not use it. `OverlayRuntimeDesign` feeds
it frames (`NeedsFrametimes`). A chart's `gridLines` (`OsdDesignTile.ShowGridLines`, "Grid lines")
draws horizontal lines at round values (`ChartGridStep`: 1, 2, 2.5 or 5 × 10ⁿ, as many as their labels
have room for) in the outline color, labelled in a column right of the plot instead of the min/max
corner labels. The bitmap preview builds its lines before it draws the panel, so a single render shows
the scale it draws. The prebuilt core, hooks, layers and Controls must contain this change. Tests: OSD
`design_test` (`countedFramerateTests`), `ACountedFramerateChartIsFedFramesAndDrawsGridLines`.

A chart's outline and grid lines are one physical pixel wide unless the tile sets
`OsdDesignTile.ChartBorderWidth` (the inspector's "Outline and grid line width", MCP `chartBorderWidth`,
0.5..8 design units; the chart widget's `borderWidth`, exported × the design scale). The native core
rounds it × uiScale to whole pixels, at least one, centres a grid line on its value and keeps the
outline inside the tile, snapped inward to whole pixels; the color stays `ChartBorderColor`. Unset,
nothing is exported and the outline stays as before. A full-width design shrunk to fit puts its tiles on
fractional coordinates: there the unsnapped outline read far dimmer than the grid lines, and the
Performance Strip's right and bottom chart edges looked missing in a 1262 px Vulkan window. Labelled grid
lines of every chart end 8 units from the right edge, as far as the lines start from the left one (6
after the line ends for a three-digit label; before 2026-11-20 they nearly touched a two-pixel outline),
a wider label takes the room up to the outline, and the lowest grid line sits on whole rows too.
The prebuilt core, hooks, layers and Controls must contain this change (2026-11-20): a Controls build
without it rejects designs that set it, older renderers draw one-pixel lines. Tests: OSD `design_test`
(`chartLineWidthTests`), the editor demo's `--verify`, `PerformanceStripSpansTheScreenWidth`.

A chart's lines, the graph itself, have a width of their own: `OsdDesignTile.ChartLineWidth` (the
inspector's "Graph line width", above the outline width, MCP `chartLineWidth`, 0.5..8 design units; the
chart widget's `lineWidth`, exported × the design scale), for every series and stutter threshold of the
chart alike. The native core draws it × uiScale (`ChartWidget::lineWidthPx`, `ChartLineWidthPx`)
antialiased and unrounded, from 0.5 to 8 physical pixels, in every raster path (hook-free window,
in-game D3D11, the CPU producer of the D3D12 hook and the Vulkan layer, the editor preview, × its fit
there). The cap is the cost: the coverage raster of the 1920 px strip took 1.5× the time of a one-pixel
line at 2 px, 3× at 4 px, 7× at 8 px and 24× at 16 px (`chart_perf_bench --line-widths`). Unset, nothing
is exported and the line keeps the process-wide width (`chartLineWidth` in OsdDebug.json, 1 px). An
empty width field, this one and the outline's, shows that pixel as a grey placeholder in the field's
design units, "0.67 (1 px)" at scale 1.5 (`OsdOnePixelWidthConverter`, 1 / scale; the renderer keeps the
pixel at every zoom, a typed width grows with it): an empty field looked as if no width were in use
(2026-11-21). It is written like the field, in the culture of Windows (`OsdEditorControl` takes its
`Language` from `CurrentCulture`; a German Windows reads "0,67 (1 px)"), and the field reads a point or a
comma; the test checks both cultures. The container scaling, the tile style copy and a change of kind treat it like the outline
width. The Performance Strip starter sets it since catalog version 35 (1 and 2 design units, see
"Full-width designs" in `.claude/rules/designer/layout-fonts-styles.md`). The prebuilt core, hooks, layers and Controls must contain this change: a
Controls build without it rejects designs that set it, older renderers draw one-pixel lines. Tests: OSD
`design_test` (`chartDataLineWidthTests`), the editor demo's `--verify`,
`AChartLineWidthIsATileFieldTheRendererDraws`, `EmptyChartWidthFieldsShowTheOnePixelTheRendererDraws`.

## Multi-line charts and stutter thresholds

A chart tile may carry `chartLines` (`OsdChartLine`, 1..4), the renderer's `lines`, drawn in order on
one Y axis. `kind` `value` draws a frame series, `stutter` its adaptive stutter threshold: `factor`
(1..10, default 2.5, per line) x the moving average of the analysis chart
(`FrametimeStatisticProvider.GetMovingAverage`); the live chart takes N from the mean of its visible
window instead of the capture. Lines are all in ms or all in FPS, a threshold needs frametimes or
display times, and the tile's `key` is the series of its first value line (unit, value badge and feed
follow it). The editor (`OsdDesignDocument.ValidateChartLines`) and the native parser apply the same
rules; `OverlayRuntimeDesign.Parse` requests the feed of every line's series, and `OverlayTileDocument`
checks the fields of each line. The editor keeps each line's `label` (the legend) on its localized
default unless it was set elsewhere. The palette's "Stutter charts" (`OsdChartPresets`) adds frametimes
and display times with their thresholds: a container on a canvas, two tiles in a grid. The FRAME
PACING chart of the three FUSION starters draws the frametimes in the design's color and their
threshold (x2.5, legend "Stutter Threshold"; catalog version 23).
`OverlayChartLinesTest` covers export, round trips, validation and the feeds. The prebuilt Controls
must contain this change: a Controls build without it rejects designs with `chartLines`. Native
details: the OSD repo's CLAUDE.md.
