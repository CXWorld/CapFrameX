---
paths:
  - "source/CapFrameX.Test/**"
---

# Run Tests

Tests use MSTest framework:
```bash
vstest.console source\CapFrameX.Test\bin\x64\Release\net11.0-windows\CapFrameX.Test.dll /Platform:x64 /TestCaseFilter:TestCategory!=Integration
```

The filter skips the `Integration` category (nothing else excludes it), which drives the **real** PresentMon capture service and
`CaptureManager` against `vkcube.exe` (staged from `source\CapFrameX.Overlay\3d-test-app\` into the
app output). Those tests report themselves as *skipped* — not failed — whenever their prerequisites
are missing, so a green run is no evidence that they executed. Run them explicitly, **from an
elevated shell**:
```bash
vstest.console source\CapFrameX.Test\bin\x64\Release\net11.0-windows\CapFrameX.Test.dll /Platform:x64 /TestCaseFilter:TestCategory=Integration
```
Prerequisites, each of which turns into a skip instead of a failure:
- administrator privileges (ETW),
- the main application built, so `PresentMon\` and `3d-test-app\` exist in its output directory,
- a Vulkan-capable GPU — the tests abort if vkcube exits immediately.

The run takes about a minute, opens vkcube windows and starts PresentMon. Frame-time assertions
tolerate occasional stalls: vkcube shares the desktop, and a window losing the foreground or being
occluded stalls its presents.

When every PresentMon test fails with "not detected" or "got 0", look at the trace sessions of Windows
before the code: a crashed service of Intel leaves its session `DCA_PMON` behind, which blocks every
PresentMon (`.claude/rules/capture/blocked-frames.md`). `logman stop DCA_PMON -ets` from an elevated shell or a
restart of the PC ends that. Do not kill PresentMon in a script of your own: its session stays behind the same
way. End it with `--terminate_existing_session --session_name <name>`.

The category also holds `HotkeyWitnessIntegrationTest`, which drives the real global hotkey hook and
the hotkey witness with F24 presses injected through `SendInput` (see "Global hotkeys and the hotkey
witness" in `.claude/rules/app/hotkeys.md`). It needs no administrator rights but an unlocked interactive desktop whose foreground
window is not elevated above the test process; otherwise it reports itself inconclusive. The presses
go to the foreground window, so do not type meanwhile.

Tests of what depends on PresentMon's delivery need no PresentMon: `PresentMonSimulation` (`CapFrameX.Test/Mocks`) takes its
place behind `ICaptureService` and delivers the rows of `MockCaptureService` in waves, late or not at all, on a simulated
clock ("Late rows" in `.claude/rules/overlay/online-metrics.md`). They run with the unit tests, not in this category.

The other tests may run beside a running CapFrameX and its game. What the app shares with its
hooks is system-wide, so a test never creates it under the live name: the metrics, placement and
frametime mappings get names of their own through the internal constructors of their publishers
(`Local\…Test_<guid>`), the design channel is a fake, and the visibility event comes through the
internal constructor of `HookOverlayManager` (`HookOverlayStatusEvaluatorTest.NewManager`). An
event or mapping that exists is opened as it is. Until 2026-12-12 every manager a test built opened
`Global\CfxOsdOverlayVisible` and reset it, as a manager without a target does at construction: a
test run hid the in-game overlay of the running app until its visibility changed again (The Last
Caretaker: `overlay hidden` in `cfxhook.log` at the second the tests started, no cause in
`CapFrameX.log`). A new test that needs a manager or a publisher takes those constructors. Test:
`HookOverlayStatusEvaluatorTest` (`TheManagerOfATestHidesAndShowsItsOwnVisibilityEvent`).
