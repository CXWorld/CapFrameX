---
paths:
  - "source/CapFrameX.Hotkey/**"
  - "source/CapFrameX.Test/Hotkey/**"
  - "source/**/HotkeyWitnessIntegrationTest.cs"
  - "source/**/OverlayViewModel.Designs.cs"
  - "source/**/OverlayModeHotkeyTest.cs"
---

# Global hotkeys and the hotkey witness

All hotkeys go through one `WH_KEYBOARD_LL` hook on the thread "CX Global Hotkey Hook"
(`GlobalHotkeyHook`, `CapFrameX.Hotkey`), which posts the actions to the registering dispatcher. A
50 ms heartbeat installs a new hook after a stall (`HookThreadStallDetector`, at most once per 2 s),
a timer every 60 s. A keystroke the hook never receives leaves no log line, so `HotkeyWitness` also
watches the keyboard through raw input: thread "CX Hotkey Witness", a message-only window,
`RIDEV_INPUTSINK`. The hook reports every key-down of a trigger key with its outcome (dispatched,
discarded by the repeat filter, modifiers that form no hotkey), its heartbeats, stalls and
installations. `HotkeyWitnessLedger` pairs the reports with the raw keystrokes by virtual key and
input time stamp (`KBDLLHOOKSTRUCT.time` and the WM_INPUT message time are the same value) and
gives every hotkey press a verdict. A press without a report becomes `NotReceived` only after a hook
heartbeat that started after the witness saw the press (the hook thread handles all pending hook
calls before a timer message), or after 30 s without one. The witness tracks the modifiers from the
raw keystrokes in order, since a late hook call reads the modifiers of its own moment, and checks
them against `GetAsyncKeyState` only for events it processed within 50 ms, because a key-up on the
secure desktop (Ctrl+Alt+Del) never reaches it.

The witness takes the keyboard only while another process is in front. Windows does not call a
process's own low-level keyboard hook while one of its windows is in front and the process has raw
keyboard input registered (measured on build 26300, with RIDEV_INPUTSINK and RIDEV_EXINPUTSINK, in
whatever order hook and registration came); without the registration it calls it. From 1.9.2 to 1.9.3
no hotkey worked in CapFrameX's own windows because of that. So `HotkeyWitness.FollowForeground`
unregisters (RIDEV_REMOVE) when a window of the process comes to the front and registers again when
another one does (`EVENT_SYSTEM_FOREGROUND`). It takes the process from the window of the event:
during the event `GetForegroundWindow` still returns the previous window. Presses in CapFrameX's own
windows are therefore not witnessed. Test: `HotkeyWitnessIntegrationTest`
(`PressesAreDispatched_WhileAWindowOfThisProcessIsInFront`).

Every press the hook did not dispatch is a warning (`Hotkey witness: Alt+O (Overlay) was pressed,
but ...`) with the heartbeat age at the press, the longest hook-thread stall around it and whether
it re-armed, the last hook installation and its reason, the foreground process and whether the
input was injected. The same applies to an auto-repeat the hook dispatched as a press. A summary
follows every 10 minutes with activity and at exit (`HotkeyDictionaryBuilder.LogSessionSummary` in
`App.ApplicationExit`); it also counts hook dispatches raw input never showed (the witness was
blind). Limits: a keystroke another program's hook swallows reaches neither side, and a process can
register one raw input window per device type, so nothing else in CapFrameX may register the
keyboard (the summary timer logs a takeover). No timer runs while no verdict is outstanding.

Measured on Windows 11 build 26300 (2026-10-25): contrary to the documentation, a timed-out hook was
not removed. Keystrokes made during a hook-thread stall past the timeout (about 250–300 ms) were
lost or reached the hook late, the hook kept working, and raw input saw every one. While the hook
thread stalls, Windows holds back all keyboard input for up to the timeout per keystroke. Tests:
`HotkeyWitnessLedgerTest`, and `HotkeyWitnessIntegrationTest` (category `Integration`, see "Run
Tests" in `.claude/rules/build/testing.md`), which writes its verdicts per press to the test output.

The warning "Global keyboard hook thread was unresponsive for about 1500 ms" usually means that Windows turned the
display off, not that something is wrong. Checked on the development PC on 2026-12-27 (Intel Arc B390, display
timeout 5 min): of 34 logged stalls of 1.4 to 1.9 s since September, 24 had the system entering Modern Standby
(Kernel-Power 506) within 6 s, against 0.04 % for a random moment, and all six of that day ended within 0.1 s of the
graphics driver's display-off event (`Intel-Gfx-Display-External` 10, Param1 `0x1000000B`). Nobody has pressed a key
for the whole display timeout then, so no hotkey is lost, and the hook is re-armed. Whether every program with a
window stalls or only this one was not measured. Compare a stall in a user's log with those events before looking for
load. Gaps of minutes in logs from .NET 10 and older are standby time (see "Tick counts since .NET 11" in `CLAUDE.md`).

The boxes that set a hotkey (`*HotkeyTextBox_PreviewKeyDown`, Capture and Overlay page) take every key as
the new one except Tab and Shift+Tab, which move the focus (`CXHotkey.MovesFocus`). Test: `HotkeyTextBoxTest`.

Two hotkeys with the same keys both run, in the order of `HotkeyDictionaryBuilder.BuildRegistrations`; nothing
warns about it. With the same trigger key and other modifiers, the exact combination wins.

The row/tile hotkey (`OverlayModeHotkey`, not set by default) switches the overlay mode as the switch of the Overlay
page does, with two differences, because it is pressed in a game. It activates the tile profile without showing the
overlay (`IOverlayDesignService.Activate`, `showOverlay: false`): a capture hides the overlay on its own thread, so a
check before the switch alone could bring it back in the middle of a capture. And it does nothing while the overlay
is hidden or a capture is busy (`CaptureManager.IsBusy`: countdown to file written). A switch to tiles reads the
whole design library, which took 70 to 165 ms (measured 2026-12-29). Test: `OverlayModeHotkeyTest`.
