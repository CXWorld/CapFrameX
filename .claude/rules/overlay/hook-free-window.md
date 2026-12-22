---
paths:
  - "source/**/OsdOverlayBridge*.cs"
  - "source/**/HookFreeDesignFeed*.cs"
  - "source/**/HookFreeFeedDiagnostics*.cs"
  - "source/**/OverlayDesignRuntimePublisher.cs"
  - "source/**/OverlayDesignRuntimeTest.cs"
  - "source/**/OverlayTelemetryService*.cs"
  - "source/**/ExtendedOsdLogging*.cs"
---

# Hook-free overlay window

## Hook-free visibility

The hook-free overlay is only visible while the capture process list has at least one entry.
`CaptureViewModel` publishes the list's size through `IProcessService.ProcessCountStream` — the PID
stream is no substitute, it stays 0 while several processes wait for a selection — and
`OsdOverlayBridge` folds it into its visibility (`_active && _hasProcesses && exist`). An empty list
is a soft-hide like any other, so the renderer keeps existing. The overlay hotkey is untouched: it
toggles `IsOverlayActive`, which hides a visible overlay at any time but cannot show one past the
gate; the toggled state takes effect once a process is detected. RTSS and the in-game hook are not
affected.

## Hook-free tile values and root repaints

Every present of the hook-free window costs the game frame in flight GPU time (Doom: The Dark Ages,
RTX 5090, FSR FG, 2026-11-09: about 1.9 ms for a repaint of the root surface, 0.5 ms for a chart
tick). A tile design made the window repaint its root 33 to 59 times in 10 s instead of 10: the
design publisher delivers a snapshot with every sensor poll (`SensorLoggingRefreshPeriod` while a
capture logs sensors) and with its 500 ms heartbeat, and each one reached the renderer.

- **One update per OSD refresh.** `HookFreeDesignFeed.Decide` (pure) says what `OsdOverlayBridge`
  takes over from a snapshot: a design that is new, changed or removed is applied at once (the
  snapshot subscription), values alone wait for `OnEntries` (once per `OSDRefreshPeriod`) or a show.
  So tile values in the hook-free window change as often as the classic rows always did. The
  publisher keeps its cadence: it also feeds the in-game renderers and the heatmap averages. It
  builds the metrics JSON only when its inputs changed (bound design, telemetry snapshot, aliases,
  what `GetPublishableTelemetry` keeps of the snapshot) or the design tracks averaged keys; a
  heartbeat without a new snapshot republishes the same string, so the native reader still sees a
  fresh header. A telemetry snapshot holds only the sources its leases read (each one, null while
  unavailable) plus the parts of a memory total; a lease without ids (the editors) gets the whole
  catalog. Tests: `OverlayDesignRuntimeTest`, `OverlayTelemetryServiceTest` (`NarrowLease_*`).
- **Only what changed.** The native core keeps what its root surface drew and repaints and
  presents only the tiles that would draw something else, as rectangles (OSD repo CLAUDE.md,
  "Hook-free root: retained surface, partial repaint"). A snapshot whose values format to the same
  texts repaints nothing.
- **A/B.** `OsdDebug.json` `"hookFreeRepaint"` (`"legacy"`, `"skip"`, `"partialPresent"`, default
  `"partial"`) selects the native repaint mode; `"legacy"` also restores the former feed cadence
  (`HookFreeDesignFeed.AppliesEverySnapshot`). Both sides read it when the renderer starts and at
  every show, so toggling the overlay switches the mode. `"hookFreeWarp"` (device, at creation
  only) draws on the CPU.
- **Logs** (Extended OSD logging): the core's `tick 10s` line splits the content marks by feed and
  the root repaints by reason, kind and cost; the `HookFree feed: 10s` summary ends with
  `design=[templates:… metrics:… on refreshes, … on snapshots; … snapshots waited for a refresh]`.

Measurements, the probe of DXGI's partial presents and the open device question:
`dev-plans/HookFree_Partial_Repaint_DevPlan.md`. Tests: `HookFreeDesignFeedTest`; native:
`design` (`partial_repaint.h`), `diagnostics`, `hook_free_pacing`.

## Hook-free stall diagnostics

Chart pauses/hitches in the hook-free overlay have three unrelated possible causes — the render
thread not running, the replay clock holding, or PresentMon rows never reaching the feed — and
the logs are laid out to tell them apart with the **Extended OSD logging** switch (Overlay tab;
`ExtendedOsdLoggingController` sets `verboseLog` in `OsdDebug.json` and `CFX_OSD_VERBOSE_LOG=1`
in the user and process environment). Nothing below is written while the switch is off. The
hook-free overlay follows the toggle live: `OsdOverlayBridge.ApplyDiagnosticsSwitch` re-reads the
process variable once per OSD refresh and pushes it to the feed diagnostics, the managed render
loop and, through `OsdHost.VerboseDiagnostics` → `cfx_osd_set_verbose_log`, the native core.
Only the in-game hook and the Vulkan layer still read it at load:

- `%TEMP%\cfx-osd-logs\cfx_osd.log` — the native core's `[diag]` lines (timestamped): host tick gaps, slow
  ticks with a phase breakdown, replay holds/snaps, feed arrival vs. source gaps, scene rebuilds
  with the entries that changed, window placement, topmost fights, scale changes, Present
  HRESULT changes. Documented in the OSD repo's CLAUDE.md. The first process that loads the core
  keeps this file for its lifetime; a game's hook or Vulkan layer beside the hook-free window (or
  the window beside one, after a renderer switch) writes `cfx_osd_<pid>.log` instead. The header
  names the process and PID: check it before reading a log as the hook-free one.
- `CapFrameX.log` — `HookFree OSD: render loop stall/slow step/10s` (the managed render loop:
  iteration gaps, wake latency, pump/drain/tick durations, GC collection and pause deltas — the
  one thing native code cannot see) and `HookFree feed: ...` from
  `CapFrameX.OSD.Integration/HookFreeFeedDiagnostics.cs`: target PID changes, streaks of rows
  rejected for a foreign PID while the target is silent, additional swapchains inside the
  target process (the hook-free feed does not filter by swapchain, unlike captures), runtime
  label flips (they rename the `<APP>` group and rebuild the scene), frametime outliers, source
  and arrival gaps, backdated rows; one summary per 10 s, which also counts the target's frame
  types, `presentModes` and `allowsTearing`. Without an MPO plane (`[mpo]` header of
  `cfx_osd.log`) DWM composes the visible window into the picture: a game that turns from
  `Hardware: Independent Flip` to `Composed: Flip` while the overlay is on shows it there. `Overlay target process: ... PID a -> b`
  (`CaptureViewModel`), `Process list: removed ...` and `Process list: ignored a row of ...`
  (`PresentMonProcessList`) show why a PID changed. Repeating lines are rate-limited; summaries
  come once per 10 s.
