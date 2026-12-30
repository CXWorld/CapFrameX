---
paths:
  - "source/**/EOverlayRenderer.cs"
  - "source/**/OverlayRendererSelection.cs"
  - "source/**/OverlayRendererConfiguration*.cs"
  - "source/**/OverlayActivation*.cs"
  - "source/**/OverlayService.cs"
  - "source/**/OverlayProfileRefreshTest.cs"
  - "source/**/HookOverlayManager*.cs"
  - "source/**/HookOverlayStatusEvaluatorTest.cs"
  - "source/**/HookMetricsPublisher*.cs"
  - "source/**/HookMetricsChannel*.cs"
  - "source/**/HookVisibilityChannel.cs"
  - "source/**/HookFreeHideMethod*.cs"
  - "source/**/OsdOverlayBridge.cs"
  - "source/**/CaptureManager*.cs"
  - "source/**/OverlayPreviewApp*.cs"
---

# Overlay renderer selection

`IAppConfiguration.OverlayRenderer` (`EOverlayRenderer`: `Rtss`, `InGame`, `HookFree`, `Off`) is the
stored selection. `EnableHookOverlay` and `EnableHookFreeOverlay` are derived from it and stored as its
mirror, so builds that only know the flags still read a usable choice; `Off` mirrors to the flags of
RTSS. Writing a flag selects a renderer (`OverlayRendererSelection.WithHookOverlay` / `WithHookFreeOverlay`).
A switch raises `OverlayRenderer` first and then each changed flag, all after the new selection is
stored. At load, a stored renderer is kept unless a stored flag contradicts it: then an older build
changed the selection (after a rollback), and the flags win.

`Off` clears both flags, so `HookOverlayManager` (no process-start watcher, no early-injection probe,
no injection), the metrics and design publishers (no shared memory, so the Vulkan layer stays passive)
and `OsdOverlayBridge` stay idle. `OverlayService` neither initializes nor feeds RTSS, switches the
overlay off on the switch to `Off`, and keeps `PresentMonOverlayMetrics` running for the remote API, as
for the CapFrameX renderers. `OverlayActivation` refuses every activation and the toggles are disabled.
Ask `UsesRtss()` whether RTSS renders, never "both flags false". Tests that mock `IAppConfiguration`
and switch renderers call `WireOverlayRenderer` (`CapFrameX.Test/Mocks`) after `SetupAllProperties`.

RTSS keeps the rows it was fed last, also after a switch to another renderer, and shows them again on
any `Refresh()`. So every RTSS write passes `FeedsRtss()` (overlay on, RTSS renders, "Hide OSD on
RTSS" off): the entry feed, the capture timer, the countdowns and the capture stop. The capture
auto-hide ("Auto hide while capture", `AutoDisableOverlay`) hides every renderer through
`IsOverlayActive`; RTSS' global OSD switch (`OnOSDOff`/`OnOSDOn`, which also hides other RTSS
clients) is only toggled when RTSS renders at the start, and given back at the stop even after a
renderer switch. What the start switched off, the stop switches on again, also when "Auto-disable" was
unticked in between; before 2026-12-25 the overlay then stayed off. Tests: `CaptureManagerTest` (`AutoDisableOverlay_*`), `OverlayProfileRefreshTest`.

A hide costs the game nothing in any CapFrameX renderer. The in-game hook and the Vulkan layer keep
their OSD instance and GPU resources through it and only stop drawing (OSD repo CLAUDE.md, "Hide and
show keep the renderer"). Until 2026-10-31 the hook and the layer released everything on the hide,
inside the game's Present, and rebuilt it on the show: every auto-hidden capture began with the frame
in flight at the start ~5 ms late (Mafia: The Old Country, RX 9070 XT) and the overlay came back
with a ~45 ms rebuild. Measured by CapFrameX.Test's `verify-osd-hide-cost.ps1`.

The hook-free window keeps everything too, but a window that leaves the composition makes DWM
reassign its planes: in the same game (VRR, FSR FG) the cloak and `ShowWindow(SW_HIDE)` alike cost
1-2 s of lost displays at every capture start while the game stayed on its plane. So
`OsdOverlayBridge` chooses the method right before each hide (`HookFreeHideMethods.Choose`, applied
through the core's `cfx_osd_set_hide_mode`): a target whose `DominantPresentMode` in the process
list (`GetProcessActivity`) is `Hardware…` is on a plane of its own and is hidden by one empty frame,
the window staying composed (three captures began clean); a composed or unknown target is cloaked,
because a window that stayed would keep it composed for the whole capture. Until 2026-11-01 the
latest present decided: in Doom: The Dark Ages one composed present chose the cloak, although the
capture ran on its plane from the first frame. The log reads `HookFree
OSD: hides by <method>; pid … presents …`. A core without the export keeps cloaking. OsdDebug.json
`"hideMode"` forces one method for A/B runs; `verify-osd-hookfree-hide.ps1` measures a method over a
fullscreen app with PresentMon. Tests: `HookFreeHideMethodTest`.

After a show the charts continue on the current window in every CapFrameX renderer. The hook-free
bridge keeps its frame subscription while hidden (`UpdateFrameSubscription`), and the hook and the
Vulkan layer drain what the PresentMon ring (`HookFrametimePublisher`, written regardless of the
hide) kept of the hidden time. The core then re-anchors its replay on the newest sample
(`cfx_osd_resume_charts`; OSD repo CLAUDE.md, "Charts after a show"). Before, a shown chart played
the samples from before the hide and then jumped over the gap: the hook-free one because its feed
followed the visibility, the in-game ones once they kept their instance through the hide.

The show publishes the whole metrics snapshot with the target (`HookMetricsPublisher.OnOverlayActiveChanged`,
`PublishEntriesLocked`), and `HookMetricsChannel.SetTargetPid` withdraws only the entries, never the
header flags: they are settings (graph source, zoom, opacity, replay buffer), and the hook and the
Vulkan layer apply every flag word they read. Until 2026-12-12 the show wrote the game's PID with no
entries and flags 0 until the next tick; a hook that read that snapshot switched to its own presents,
which clears the charts, and to 100 % zoom, then back. After two of four captures in The Last
Caretaker the charts started empty and stood still for about 3 s (`cfx_osd.log`: `structure changed:
46 -> 0 entries`, `charts resume … delay=0`). Test: `HookMetricsPublisherTest`
(`ShowingTheOverlay_PublishesTheSettingsWithTheTarget`).

The visibility reaches the hook twice (`HookVisibilityChannel`): as the event `Global\CfxOsdOverlayVisible`
and, since 2026-12-21, as a 16-byte mapping of that name with `_State`, which the hook reads in every
Present, because polling the event is a system call of about 1 µs there. The mapping is created before the
event, since the hook looks for it once, right after it opened the event; hooks and CapFrameX versions
without it keep using the event. Tests: `HookOverlayStatusEvaluatorTest`
(`TheVisibilityIsAlsoInSharedMemoryForTheHook`, `AReservedNameLeavesTheHookWithTheEvent`).

A hide still withdraws the data: the metrics channel's target becomes 0 and the design channel is
disabled, and the Vulkan layer, which reads no visibility event, hides only through that. So the
order around the visibility event decides what the hook reads. All three react to the same
`IsOverlayActive` notification, synchronously and in subscription order, and `HookOverlayManager`
is created before both publishers. A hide therefore hides the hook first; the show raises the
visibility only after the publishers published, through the subscription
`HookOverlayManager.ShowAfterPublishers` adds, which `Bootstrapper` calls after creating them.
Until 2026-12-12 the show raised it first, and after one of three captures the hook read the hide
state for about 20 ms: "custom design cleared -> classic entries", the design parsed again. Test:
`HookOverlayStatusEvaluatorTest` (`TheShowRaisesTheVisibilityAfterThePublishers_TheHideBeforeThem`).

## Options without effect

In the OSD options, what only RTSS reads ("Custom position") and what only the CapFrameX renderers read stand
in groups of their own. A line above each group says so in every state, and the group is disabled with a
renderer that does not use it; nothing is hidden, so nothing moves. The hook-free options stay enabled with
the in-game renderer, since the hook-free window may stand in for it. The position hotkey and the row/tile
hotkey only carry the line: a disabled box could not be cleared while its hotkey still acts. Test: `OverlayRendererOptionsTest`.

## Why the overlay is not visible

A line in the header of the Overlay page (`OverlayViewModel.OverlayStatusLine`) says why the overlay cannot be
seen (`OverlayNotVisibleReason`), and only what CapFrameX knows for sure: renderer off, RTSS not installed, hidden
by a capture (`CaptureManager.OSDAutoDisabled`), switched off, "Hide OSD on RTSS", RTSS not running. Otherwise it
names the renderer. That RTSS does not run comes from the checks of the RTSS
feed (`IRTSSService.IsMissingStream`), which start RTSS themselves: it counts as missing while a Vulkan game holds
the start back, or when it still does not run after a start. Tests: `OverlayNotVisibleReasonTest`,
`RtssRunningCheckTest`.

## Overlay preview

"Preview" on the Overlay page starts vkcube (`OverlayPreviewApp`, CapFrameX.Overlay). RTSS draws into every
program, so it always worked there; the CapFrameX renderers need three things for it:

- **No ignore entry.** With vkcube on the ignore list PresentMon excludes it: the in-game overlay has no
  target and an empty process list hides the hook-free one. Neither the bundled list nor the server's can
  take a name off a user's list, both only add missing ones. So opening the preview does
  (`OverlayPreviewApp.StopIgnoring`): entry off, list saved, PresentMon restarted, as "Remove from ignore
  list" on the Capture page; during a capture it leaves everything as it is.
- **The target.** The in-game overlay draws only in the target. With another program listed before, that one
  stayed the target ("previous target") unless vkcube met the GPU rule (10 % busy, 3× the others), which a
  cube at 60 FPS should not do on a fast graphics card (not measured). The preview reports its process
  (`IProcessService.PreviewProcessId`, 0 once it exited) and the automatic target prefers it. A process the
  user selected still wins. On the integrated Arc B390 vkcube reaches 97 % GPU load and always was the
  target, so the fault does not show there: list a second vkcube under another name first.
- **The place.** The hook-free window is anchored to a corner of the display, not to the target. With that
  renderer the preview's window is moved to the same corner (`GetWindowPosition`, the display's edges, not
  its work area), also when the renderer, the corner or the display changes while it is open.

With RTSS as the renderer an open preview does not hold back the start of RTSS, as a Vulkan game does
(`RTSSService.IsGame`): until 2026-12-25 a switch to RTSS with the preview open started nothing before the cube was
closed. RTSS draws into a cube that already runs, too: its layer stays registered while RTSS is not running.

Vulkan programs draw with the *registered* layer, the preview included, whichever build started them. On a PC with an
older installation a newer build therefore shows the overlay of the older layer there: "Small unit" does nothing with
the layer of 1.9.3 (version 2). Compare the "Vulkan layer" tile of the Info page with the build's manifest first.

Opening the preview never switches the overlay on: it is a setting of the user, and the hotkey or the switch can
show it while the cube runs. The button's tool tip gives the reason the overlay will be missing.

A user reported on 2026-12-23 that the preview of 1.9.4 (CI build 408) stayed empty with both CapFrameX
renderers while games showed them; which of the three it was there is not known. Tests:
`OverlayPreviewAppTest`, `CaptureTargetResolverTest` (`Preview_*`), `CaptureViewModelTest`
(`UpdateProcessToCaptureList_OverlayPreview_BecomesTheTargetBesideAnotherProcess`).
