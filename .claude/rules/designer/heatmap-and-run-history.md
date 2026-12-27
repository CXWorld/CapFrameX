---
paths:
  - "source/**/OverlayMovingAverages*.cs"
  - "source/**/SlidingWindowAverage*.cs"
  - "source/**/OverlayRuntimeSourceBinder*.cs"
  - "source/**/RunHistory*.cs"
  - "source/**/OverlayRunHistoryTileTest.cs"
  - "source/**/OverlayDesignRuntimePublisher.cs"
  - "source/**/OverlayTileDocument.cs"
  - "source/**/OverlayService.cs"
  - "source/**/MetricSamples.cs"
---

# Tile designs: heatmap and run history

## Heatmap tiles

A group tile with `GroupDisplay = "heatmap"` exports the native `heatmap` widget, one cell per
member, and keys every cell `avg:{seconds}:{source}` (`GroupWindowSeconds`, 1..600, default 10).
The native widget only draws. The averages come from CapFrameX: `OverlayMovingAverages`
(`CapFrameX.OSD.Integration`) keeps one `SlidingWindowAverage` (`CapFrameX.Statistics.NetStandard`,
a running sum, O(1) amortized per sample) per tracked key; the newest reading stays current for twice
the gap between the last two readings, so a window shorter than the overlay refresh (1 s at the default
`OSDRefreshPeriod`) never falls empty between readings. `OverlayDesignRuntimePublisher` feeds it
from every telemetry snapshot and asks the binder for the plain sources behind the averaged keys
(`GetRequiredSourceIds`). The designer's live preview keeps its own instance. The MCP render has no
history and shows current readings. `OverlayRuntimeSourceBinder.ExpandHeatmap` expands a
`role:cpu-loads` heatmap like the editor: ordered by core type, core and thread, with `types` so
that every core type forms a labelled block of its own (`HeatmapRows` and the label row repeat the
renderer's layout for the flow height). A group without an explicit window takes it from its saved
cell keys (`SavedHeatmapWindow`), so designs saved while the default was 60 s keep it, as the editor's
`FromJson` does.
`OverlayRuntimeSourceBinderTest` checks parity for hybrid CPUs with HT P-cores. The prebuilt
Controls must contain the heatmap: a Controls build without it rejects FUSION. Block and row rules:
the OSD repo's CLAUDE.md.

## Run history tiles

A `runHistory` tile (the editor's "Run history", MCP kind `runHistory`, issue 487) shows the run
history of a benchmark session (Capture tab: Run history, Aggregation) as a table: the title on the
left and, right-aligned, one progress dot per run of the session (the tile's accent for a completed
run, red for an outlier, the caption color for a pending one) and the count "(3/5)"; the captions
(Avg and the run history's second and third metric, short names through CxLang), one row per run, a
column of each run's deviation from the median ("Δ P1"), and the aggregated result. The newest run reads in bold, outliers in theme red,
pending runs as dashes. The deviation is the outlier detection's own quantity: the related metric
(`RelatedMetricOverlay`) against `GetPQuantileSequence(…, 0.5)` of every completed run, so a run is an
outlier exactly when |Δ| exceeds `OutlierPercentageOverlay` (one run: no deviation).

- **Data.** `OverlayService` publishes `RunHistoryTable` (`RunHistorySnapshot`, CapFrameX.Contracts:
  slots, every run's three values with the metrics it was measured in, deviation and outlier flag,
  the aggregation's numbers) as a whole on every change of the history. `OverlayTelemetryService`
  offers it as the text source `metric/RunHistoryTable` (semantic key `runHistoryTable`, not process
  specific), built by `RunHistoryTablePayload` (pure) in the renderer's line format (OSD
  `RunHistory.h`, `RH1` header, tab-separated, at most 2048 bytes, the renderer's limit for a text
  reading). A run measured in another metric than the history shows now (changed mid-session) leaves
  those cells empty. Digits follow `FpsValuesRoundingDigits`; with `UseRunHistory` off the title row
  shows "Off" (CxLang) and no dots. The editor hides the source from every other tile's picker
  (`OsdDesignDocument.IsRunHistorySource`) and binds the tile to it like a semantic key.
- **Values.** `IStatisticProvider.GetMetricAnalysis` takes `MetricSamples` (frame, display, GPU active and
  CPU active times, power readings), for the runs, their aggregation and the Aggregation page alike.
  Until 1.9.4 it took frame times only: "GPU Active 1% percentile" was P1, and the metrics per watt
  had no value. A metric whose samples a run does not have is NaN, shown as a dash.
- **Reserved room.** The tile reserves `Runs` rows (1..20, a new tile takes `SelectedHistoryRuns`
  through `OsdEditorControl.DefaultRunHistoryRuns`), so a session never changes its height. Heights
  are fixed shares of the text size (`ValueSize`, default 14), never measured text: title 1.6, captions
  1.3, a run 1.4, result 0.4 + 1.4 (`OsdDesignDocument.RunHistoryContentHeight`, the same constants as
  the native widget). On a canvas the frame is exactly that plus the padding, rounded up to the grid
  (`RunHistoryFrameHeight`); `Validate` refuses a shorter frame, a resize changes only the width.
  A session of more runs than reserved rows shows the latest runs through the next pending one.
- **Vertical auto-translation.** Changing the runs, the text size, the result row or the padding fits
  the tile (`OsdDesignDocument.FitRunHistory`, called by the editor state and by the MCP tile document):
  every tile below it that it overlaps horizontally, and every tile below one of those, moves by the
  change, down when it grew and back up when it shrank. Shrinking moves them up only as far as no tile
  above them that stays comes closer than the design's gap. The canvas, or the container (as
  `GrowTileToHeight`), grows when needed; in a flow design the tile's height follows its runs anyway.
  The MCP tile document fits from the `frameHeight` it is given, so that height has to be the one the
  tile had: `updateTile` refuses another one and keeps the stored one for `null`
  (`OverlayTileDocument.KeepRunHistoryHeight`). Until 2026-12-12 a `frameHeight` of 60 on a tile of 152
  left the tile as it was and moved every tile below it 92 down. In a new tile or a whole document
  the given height still only says how tall the tile was.
- **Renderers.** The native widget draws in every CapFrameX renderer and preview; a design with it
  needs the prebuilt core, hooks, Vulkan layers and Controls of this change (older ones reject the
  scene: unknown widget type). Its signature is the payload text, so the hook-free window repaints the
  tile only when the history changes. RTSS and the classic rows keep their run history rows.

Tests: `RunHistoryTableTest` (payload, `OverlayService` with outlier replacement and aggregation,
telemetry source), `OverlayRunHistoryTileTest` (reserved room, translation both ways, the gap rule,
validation, flow designs, styles, MCP document, the renderer's pixels), `OverlayTileDocumentTest`
(`ARunHistoryKeepsItsHeightAndTheTilesBelowFollowOnlyItsRows`); OSD `design_test`
(`runHistoryTests`, `partial_repaint`).
