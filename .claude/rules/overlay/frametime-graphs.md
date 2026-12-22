---
paths:
  - "source/**/HookGraphSource*.cs"
  - "source/**/HookFrametime*.cs"
  - "source/**/HookMetricsPublisher*.cs"
  - "source/**/OverlayPreviewFrameFeed*.cs"
  - "source/**/CaptureManager*.cs"
---

# Frametime graphs

## In-game chart source

The in-game hook and the Vulkan layer draw their charts from their own presents unless the metrics
header carries `FlagPresentMonGraph`; then they replay PresentMon's rows from the ring
`HookFrametimePublisher` writes (`Global\CfxOsdFrametimesV1`). Only PresentMon knows display times:
with the hook's presents a design's display-time chart stayed empty (issue 483, 2026-11-20, vkcube
through the Vulkan layer). `HookGraphSource.UsesPresentMon` therefore takes PresentMon while "Use
PresentMon frame times" (`HookOverlayUsePresentMonFrametimes`, default off) is on or the active design
has a display-time series, line or stutter threshold (`OverlayRuntimeDesign.NeedsDisplayTimes`); the
frame time charts of such a design replay PresentMon's frames too, with the replay delay.
`HookMetricsPublisher` decides on every tick, `HookFrametimePublisher` at every change of the option
or the design (`IOverlayDesignService.Changed`). The hook and the layer read the flag at every present
and open the ring by themselves, so the native side needed no change. The classic `DisplayTime` row
still follows the option alone (`OverlayEntryProvider`). Tests: `HookGraphSourceTest`,
`HookMetricsPublisherTest` (`EveryTickPublishesTheGraphSourceOfTheActiveDesign`).

## Frame generation in the frametime graphs

PresentMon reports a frame-generation pair with one CPU start time (`CPUStartQPCTimeInMs`): the
generated frame ~10 ms after the previous pair, the real frame ~0.1 ms after it. Captures spread
equal start times by 0.1 ms (`CaptureManager.NormalizeTimes`); the live feeds pass them unchanged.
Every graph sample of a pair counts: the native core keeps both extremes of a pixel column that share a
timestamp (OSD `AppendColumnExtremes`), and the designer's live feed (`OverlayPreviewFrameFeed`) drops
only rows older than the previous one. Before 2026-10-31 the core drew only the 0.1 ms line with a
regular row of false ~10 ms spikes (every renderer and design, the rows' graphs included), and the
designer dropped every real frame. A FG stream's frametime graph is a band between both intervals.
Tests: `OverlayPreviewFrameFeedTest`, OSD `chart_geometry_test`.

A capture file starts after the frames of the interval's first start time
(`CaptureManager.DropFramesOfFirstStartTime`): the interval begins with the frame before the
capture start, and under frame generation that is a pair. Dropping one row left the pair's real
frame, from before the start, as the first frame of every FG capture. The defined capture time
counts from the first frame after that start time. Tests: `CaptureManagerTest`
(`DropFramesOfFirstStartTime_*`).
