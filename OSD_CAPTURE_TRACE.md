# OSD capture trace

The CapFrameX in-game DXGI hook can record CPU intervals for D3D11 and D3D12 games.
The trace is off by default and independent of Extended OSD Logging. It does not cover
Vulkan, Hook-Free or RTSS.

## Record a run

1. Turn off Extended OSD Logging to keep its cost out of the measurement.
2. Set `"captureTrace": true` in `%APPDATA%\CapFrameX\Configuration\OsdDebug.json`.
   Preserve existing options. A minimal file is `{"captureTrace":true}`.
3. Use a CapFrameX build containing the matching hooks and reader. Restart the game
   so the hook reads the setting. Let the overlay initialize before starting a capture.
4. Capture normally. To compare visible and hidden runs, change only **Auto-disable
   while capturing** between runs. Keep the scene, renderer, layout and refresh period fixed.
5. After capture, look in `%TEMP%\cfx-osd-logs` for
   `cfx_trace_<pid>_<firstFrameQpc>_<runHash>.csv`. Match the suffix to the individual
   run's `Hash` in the capture. The suffix is omitted if the run has no valid hash.
   The application logs the output path. An absent mapping or empty interval produces no CSV.
6. To disable tracing, remove the key or set it to `false` and restart the game.

## Compare live and frozen panels

Leave **Auto-disable while capturing** off in both runs. Keep `captureTrace` enabled
and Extended OSD Logging off. Change only `freezePanel` in the same JSON file and
restart the game between runs. Wait for the overlay to finish fading in before recording.

| Variant | Setting | Expected behavior |
| --- | --- | --- |
| A | `"freezePanel": false` (default) | The visible panel updates normally. |
| B | `"freezePanel": true` | The panel retains its first fully visible bitmap. Text and inline charts stay fixed. |

This diagnostic switch applies to the default D3D11 v2 and D3D12 chart-layer paths.
Metrics, change detection, separate charts and per-frame compositing keep running.
New layouts and lost textures can trigger a fresh panel. Use a fixed layout and
check for `Hook` and `PanelFrozen` events with no recurring panel publishes or uploads
after warm-up. The comparison measures rasterization, publishing and upload together.
Restore `freezePanel` to `false` and restart the game to resume live values.

## Compare producer activity with compositing disabled

For D3D11, keep `noComposite`, `freezePanel` and `captureTrace` enabled in both runs.
Leave the in-game overlay enabled and automatic hiding off. Restart the game after
changing `noProducer`. The overlay should stay invisible in both runs.

| Variant | Setting | Expected trace |
| --- | --- | --- |
| C | `"noProducer": false` (default) | Chart builds and frozen panel checks continue. D3D11 can report `Hook` even though `noComposite` skips drawing. |
| D | `"noProducer": true` | `HookNoDraw` and classic `EntryFeed` updates continue. No panel, chart, design processing or upload events. |

The DXGI hook skips creation of the producer thread and wake event. It also bypasses
inline rendering and synchronous design parsing. Shared-memory reads and the D3D11
context backup and restore remain active on the shared game context. This tests the
whole producer path, including wakeups. The setting is independent of logging and
also suppresses the D3D12 CPU producer. It takes precedence over `freezePanel`.
To resume normal rendering, remove `noProducer`, `noComposite` and `freezePanel` and restart the game.

## Interpret the CSV

Use `StartMs` relative to the first retained PresentMon frame on the selected swap chain.
`DurationUs` is elapsed CPU wall time and includes any waits or preemption. The CSV
keeps full intervals overlapping the capture, so the first start may be negative.
`StartQpc`, `EndQpc`, `FirstFrameQpc` and `QpcFrequency` expose the raw clock.
Rows are ordered by start time. `Sequence` is the ring ticket assigned at completion.
Use `ThreadId` to distinguish the producer and present threads.

| Event | Interval | Value |
| --- | --- | --- |
| `Hook`, `HookNoDraw` | Hook work before the original DXGI Present, with or without a reported draw | Swap chain address in decimal |
| `VisibilityCheck` | Host watchdog and overlay visibility | 0 |
| `RendererSelection` | Compatibility checks, frame generation routing, D3D11 device probe when needed, renderer lease and visibility transitions up to backend dispatch | 0 |
| `D3D11Resources` | D3D11 immediate context, back buffer, RTV cache and owner tracking | 0 |
| `ColorInfo` | D3D11 output color space and SDR white level refresh, only on cache refresh | 0 |
| `MetricsCheck` | Shared-memory flags and placement before the drain, then the metrics snapshot and sequence check after it | 1 for flags and placement, 2 for snapshot |
| `FrameDrain` | Ingest PresentMon samples or local present ring data | Number of samples forwarded |
| `DesignFeed` | Read the design channel, check target and apply or queue updates when enabled | 0 |
| `D3D11StateBackup` | Read the game's immediate context state before rendering | Context address in decimal |
| `D3D11StateRestore` | Restore the saved state and release the acquired COM references | Context address in decimal |
| `EntryFeed` | Classic row update or resize | Metrics generation |
| `DesignSubmit`, `DesignApply` | Submit a design update, apply it on the producer | Metrics revision |
| `Rebuild` | Rebuild the scene | Entry count |
| `PanelChart`, `PanelMetric`, `PanelRow`, `PanelOther` | Rasterize and publish the panel, classified by the first changed widget | One-based leaf in paint order |
| `PanelForced` | Rasterize without a changed-widget classification | 0 |
| `PanelSkipped` | Check unchanged widget signatures and skip the raster | 0 |
| `PanelFrozen` | Skip a requested repaint in variant B | First changed leaf, or 0 for an unconditional repaint |
| `Charts` | Prepare chart data | Chart count |
| `PanelPublish`, `Upload11`, `Upload12` | Publish pixels and consume them on the D3D11 or D3D12 path | Panel sequence |

Sum both `MetricsCheck` intervals per hook. The two parts exclude `FrameDrain`.
The seven pre-backup phases exclude the existing `EntryFeed` interval. `DesignSubmit`
can be nested inside `DesignFeed`. Gaps include uninstrumented work and probe overhead.
Early returns can produce a partial sequence. A failed D3D11 probe can precede D3D12 dispatch.
When comparing with earlier builds, sum `RendererSelection` and `D3D11Resources`
because the draw now reuses the device obtained during selection. `DesignFeed`
includes the initial open and retry scheduling. Background open attempts run outside
the Present interval.

Pair backup and restore by context and thread inside the same enclosing `Hook` or
`HookNoDraw` interval. Both run when D3D11 uses the shared game context, even with
`noProducer` or `noComposite`. An early exit before state capture produces neither event.
The combined `stateBackup` metric in Extended OSD Logging still sums both durations.

Match a publish to its upload by panel sequence within the same renderer lifetime.
Compare their timestamps with slow frames. Intervals can nest and overlap, so adding
all durations double-counts work. The original Present call and GPU execution time
are outside these measurements. Timing overlap alone does not establish causality.

## Cost and limits

When enabled, the hook preallocates and touches a rolling 10 MiB buffer plus a 64-byte
header once at initialization. The probes use QPC ticks and fixed-size writes with
lock-free atomics. They do no formatting, allocation, file I/O or waiting for the reader.
CapFrameX opens a read-only view at capture start and exports after the PresentMon drain.
The game keeps writing until the hook unloads.

The ring holds 262,144 intervals across all threads. A D3D11 capture with ten intervals
per present at 220 FPS retains about 119 seconds before additional events and the
delay before export. Higher frame rates reduce the available window. `LostSlots` repeats the
count of overwritten, busy or invalid tickets since attachment, including any during
the drain. Shorten the capture if the count is nonzero. For an overhead check, repeat
the same scene and overlay settings with tracing off and on across game restarts.
