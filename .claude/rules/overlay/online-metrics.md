---
paths:
  - "source/**/PresentMonOverlayMetrics*.cs"
  - "source/**/PresentRuntimeTracker*.cs"
  - "source/**/PresentMode*.cs"
  - "source/**/OnlineMetric*.cs"
  - "source/**/IOnlineMetricService.cs"
  - "source/**/OnlineFpsWindow*.cs"
  - "source/**/OnlineFrameTelemetrySnapshot.cs"
  - "source/**/PresentMonSimulation.cs"
  - "source/**/PresentMonDeliveryTest.cs"
  - "source/**/HookMetricsChannel*.cs"
  - "source/**/RTSSCoreControl.cpp"
  - "source/**/FrameWarp*.cs"
  - "source/**/OverlayEntryProvider.cs"
---

# Live metrics of the target

## Graphics API label (`<APP>`)

RTSS resolves its `<APP>` macro itself. For the CapFrameX renderers and the remote API,
`PresentMonOverlayMetrics.ApplySnapshot` replaces it in copies of the entries, in this order: the
API the in-game renderer proved for the target (`HookOverlayStatus.RenderApi`: `D3D11`/`D3D12` from
the hook's device type, `Vulkan` from the loaded layer), the PresentMon `PresentRuntime` (`DXGI`,
`D3D9`, `Other`) of most of the target's presents (see "Target runtime"), then "Performance". The
hook-free renderer only has PresentMon. The proven API is
bound to the target PID and kept through statuses without one (hidden, idle, transitional): every
label change renames the group and makes the renderer rebuild its scene. A `Disabled` status (another
renderer selected) and a PID change drop it. The PresentMon runtime survives a hide too (the entry feed
switching off), so the first refresh after a show does not read "Performance"; a PID change and a
PresentMon stop drop it. API names follow RTSS's spelling (`D3D11`, `D3D12`,
`Vulkan`, `OpenGL`, ...), also in `RTSSCoreControl.cpp` (`IRTSSService.GetApiInfo`): both sources feed a
capture's `ApiInfo` and the `GraphicsAPI` overlay entry, so they must spell alike. Tests:
`PresentMonOverlayMetricsTest`.

## Target runtime

A process may present through more than one runtime: CS2 delivered rows of a DXGI and an `Other`
swapchain on 2026-11-17. Following the latest row, `HookOverlayManager` changed the target's runtime
in bursts of up to 26 per second, and each change re-evaluated visibility, availability and the
target policy and wrote a log line (1959 of the 2000 events of a crash report); the `<APP>` label
renamed its group with the same flips. `PresentRuntimeTracker` (`CapFrameX.PresentMonInterface`, pure)
now decides the runtime for both: the first one counts at once, another one takes over only with more
than twice the rows of the current one in the current and the previous second (the window of
`DominantPresentMode`). A second swapchain that presents now and then never takes over, a process that
switched is followed within about two seconds. The manager injects on the DXGI rows while DXGI is the
target's runtime, as before, and logs `HookOverlay: target PID … also presents through …` once per
further runtime. A PID change resets the tracker, in the metrics also a PresentMon stop. Tests:
`PresentRuntimeTrackerTest`, `HookOverlayStatusEvaluatorTest`
(`ASecondRuntimeOfTheTargetDoesNotDecideItsRuntime`), `PresentMonOverlayMetricsTest`
(`ASecondRuntimeOfTheTargetDoesNotRenameTheGroup`).

## Present mode entry

`OnlinePresentMode` ("Present Mode", an `OnlineMetric` text entry) shows PresentMon's `PresentMode` of
the target in every renderer, the remote API and tile designs (text source `metric/OnlinePresentMode`,
semantic key `presentMode`), shortened by `PresentModeLabel` (`HW: Legacy Copy`, `MPO: Independent
Flip`, `Composed: GPU Copy`, ...; unknown names pass through). Capture files and logs keep PresentMon's
names. No hook can provide it: DWM decides it after the present. `OnlineMetricService.GetOnlinePresentMode`
returns the mode of most of the target's presents within the last second, so a second swapchain or a
single composed frame does not make it flicker; a tie goes to the newest present, `Unknown` only shows
when nothing else was seen, and it is null (the entry reads "N/A") once no row arrived for the hold time (see "Late rows"). The entry
is registered in `RealtimeMetricEntryDict`, so showing it makes the service evaluate rows, but it is
not one of the numeric `ONLINE_METRIC_NAMES`. Tests: `PresentModeEntryTest`, `OnlineMetricTelemetryTest`.

## Late rows

The rows of a steady game can stay away for seconds. PresentMon writes the presents of all programs in one order: a
present whose end it never sees (a program that ended or froze in it) holds back everything behind it until a present
completes that started more than 2 s later (`mDeferralTimeLimit`), and the rows come in waves of about a second on top.
Measured on 2026-12-30 with CX-PresentMon 2.6.1 and vkcube at 60 fps: at most 1.1 s between two arrivals undisturbed,
2 to 3 s whenever another program was suspended, and no frame missing in the rows that then came at once.

Until 1.9.4 two limits of 2 s took that for a game that stopped. The frame values of the tile designs became null, a dash
for one or two refreshes (reported for 1.9.3.3), and the first late row cleared the metric window, so the average and the
1 % low started over in every renderer. Now:

- **The values stay for `OnlineFrameTelemetrySnapshot.HoldTime` (5 s)** after the last arrival. It is the one limit for
  `OnlineMetricService`, `OverlayTelemetryService` and the age of a sensor snapshot in `OverlayDesignRuntimePublisher`,
  which carries the game values too (3 s before: with an overlay refresh of 2 s a poll that took a second longer blanked
  them). Another target, or none, drops them at once as before. PMD readings keep their 2 s, they are not PresentMon's.
- **Only a pause of the game starts new windows**, judged by the frames' own time (`FollowsPause`: more than 2 s between
  the CPU start times of two rows), never by the arrival.

RTSS and the classic rows never had the dash, they keep the last value (`PresentMonOverlayMetrics`).

Tests: `PresentMonDeliveryTest` runs the real services from the frame stream to the metrics JSON on
`PresentMonSimulation` (`CapFrameX.Test/Mocks`), which takes the place of PresentMon behind `ICaptureService`: waves,
hanging presents (`HangPresent`), pauses (`PauseGame`), on a clock of its own. The services take that clock as a
`TimeProvider` through internal constructors.

## Online FPS metrics

`OnlineMetricService` keeps the realtime window (`MetricInterval`, 20 s by default) of the target's
frame and display times. Its FPS metrics (average, P1, P0.2, P0.1 and the low averages) come from one
sorted copy of the window (`OnlineFpsWindow`), instead of one copy and one quantile copy per metric
and refresh. The copy is reused while no frame arrived and, while frames arrive, for up to 100 ms
(`FPS_WINDOW_REUSE_MS`); a reset starts a new one. The values equal
`FrametimeStatisticProvider.GetFpsMetricValue` on the same window to the bit (MathNet's R-8 quantile on
the same order statistics, the same rounding; `OnlineFpsWindowTest`). Only rows of the target reach
the metric thread (`IsRowOfCurrentProcess`, before `ObserveOn`), and none while no realtime metric is
demanded. `HookMetricsChannel.Publish` encodes header, records and font name into reused buffers and
copies them into the view inside the sequence window (byte for byte as before,
`HookMetricsChannelTest`).

## Frame Warp entry

`OnlineFrameWarp` ("Reflex Frame Warp", group "Frame Warp", an `OnlineMetric` text entry behind "Present
Mode", hidden by default) shows whether PresentMon sees the warp markers of NVIDIA Reflex Frame Warp in the
target's frames, in every renderer, the remote API and tile designs (text source `metric/OnlineFrameWarp`,
semantic key `frameWarp`). The source is CX-PresentMon's column `PCLFrameWarpDetected`: 1 for a frame with
warp markers, 0 for a frame matched to PCL markers without them, NA for an unmatched one. It exists only in
a session with PC latency tracking (`--track_pc_latency --write_frame_warp`), so the entry follows
`UsePcLatency` like "PC Latency" (`CONFIG_GATED_ENTRIES`), and `ICaptureService.FrameWarpDetected_Index` is
-1 without it. Without the tracking both entries only lose `IsEntryEnabled` and `ShowOnOverlayIsEnabled`;
`ShowOnOverlay` keeps the user's choice for the next time, so whatever reads it has to check
`IsEntryEnabled` too. `OnlineMetricService.GetOnlineFrameWarpDetected` looks at the target's presents within the
last second: one marker makes it "Detected", matched frames without one "Not detected" (`FrameWarpLabel`;
never "Off", because missing markers do not prove that the game's setting is off), unmatched frames alone,
or no row for the hold time (see "Late rows"), "N/A". A capture whose frames differ reads "Mixed" instead
(`SessionExtensions.GetFrameWarpStatus`), since it judges every frame.

A text entry needs a line in two lists to be evaluated while it is shown alone:
`OnlineMetricService.EvaluateRealtimeMetrics` and the registration in `RealtimeMetricEntryDict`
(`OverlayEntryProvider`).

MCP: `cfx_get_frame_warp_status` (`FrameWarpTools`) reads the live flag also while the overlay is off or the
entry hidden, where `cfx_get_overlay_entries` holds no current value. It requests the target's rows itself
(`IOnlineMetricService.AcquireTelemetry`) for up to 1.5 s, longer than the metric's window, and returns
`detected`, `not-detected`, `no-markers`, `no-target` or `tracking-off`. `cfx_get_record` returns a
capture's status as `frameWarpStatus`. Tests: `FrameWarpEntryTest`, `FrameWarpToolsTest`,
`OnlineMetricTelemetryTest` (`FrameWarpIsDetectedByOneMarker…`).
