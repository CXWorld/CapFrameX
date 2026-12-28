---
paths:
  - "source/CapFrameX/App.xaml.cs"
  - "source/CapFrameX/Bootstrapper.cs"
  - "source/CapFrameX/Shell.xaml.cs"
  - "source/CapFrameX/InstanceActivation.cs"
  - "source/CapFrameX.Data/CaptureManager.cs"
  - "source/CapFrameX/CapFrameXViewRegion.cs"
  - "source/**/DeferredRegionViews*.cs"
  - "source/**/MainWindowReveal*.cs"
  - "source/**/SessionMarker*.cs"
  - "source/**/UnexpectedExitReport*.cs"
  - "source/**/WindowsEventRecord.cs"
  - "source/**/JsonSettingsStorage*.cs"
  - "source/**/TemporaryFolderStart*.cs"
  - "source/**/PortableMode*.cs"
  - "source/**/PortableFolderSetting.cs"
  - "source/**/PathService.cs"
  - "source/**/AutostartTask*.cs"
  - "source/**/StartupProcessPriority*.cs"
  - "source/**/SoundManager*.cs"
  - "source/CapFrameX.Test/Data/BundledFilesTest.cs"
  - "source/LibreHardwareMonitorLib/Hardware/Computer.cs"
---

# Startup, exit and crashes

## Main window at startup

While the splash screen is up, `Bootstrapper` shows the shell through `MainWindowReveal.ShowCloaked`:
in its saved state, cloaked by DWM, which hides it but still lets WPF draw it. `App.RevealMainWindow`
uncloaks it with its first frame (`ContentRendered`), after 3 s without one, or at once when it was
saved minimized (a minimized window draws nothing), and only then closes the splash. A window nobody
reveals within 15 s appears anyway (`RevealFailsafe`): a startup that failed after the cloak never reaches
the reveal and left the app running invisibly, with its single instance. A window without a saved position
(the first start) is centered. Until 2026-12-16 the shell was shown minimized and
restored at that point: a minimized window is never drawn, so Windows animated it out of the taskbar
empty and black before its first frame came, 250 ms on a first start (light theme, at 0,0) and about
100 ms otherwise. A start to the tray or minimized (`StartMinimized`) still shows it minimized,
without a splash. Tests: `MainWindowRevealTest`.

## Pages built after the window appeared

`DeferredRegionViews` builds the pages of the tabs one per idle turn once the window is up. The region
cannot open a page that does not exist yet: until 2026-12-24 a tab clicked in the first moments was
marked as selected while the Info page stayed until a second click. The page of a clicked tab is built
next and opened as soon as it is there, unless another tab was opened meanwhile. Tests:
`DeferredRegionViewsTest`.

## Second start

A second start asks the running CapFrameX for its window and ends. `InstanceActivation` is a named
event, created right after the single-instance mutex, so a request during the startup waits until the
window is there. `Shell.BringToFront` then shows it as it was before it was minimized or hidden in the
tray; the tray icon uses the same method. Up to 1.9.3 the second start looked for
`Process.MainWindowHandle` from outside: in the tray there is none ("There is already an instance
running..."), and with the hook-free renderer Windows returned the overlay window, so nothing happened.
Tests: `InstanceActivationTest`.

## Settings that cannot be read

`JsonSettingsStorage` writes a new file and swaps it with `AppSettings.json`, so a crash or a power cut
leaves the former or the new settings, never a part. `File.Replace` and not `File.Move`: the move fails
while a program that shares the file for deletion, such as a backup, has it open. A file that is no
settings object (cut off, empty, zeros) is kept as `AppSettings.damaged.json`, CapFrameX starts with the
defaults and says so once the window is up (`Appxaml_SettingsDamaged0`), before the other questions of a
start, which would lie on top. A file that cannot be opened is tried again for two seconds, because an
antivirus or a backup may hold it for a moment; then it is left alone and the start ends with a message. Up to 1.9.3 both showed an English message with the wrong
folder below the topmost splash screen, and the process stayed behind without a window and blocked every
further start. `App.OnStartup` ends the process now after any error while the main window is being built.
Tests: `JsonSettingsStorageDamagedFileTest`.

## Closing with something unfinished

`Shell_Closing` puts the close off (`BeginDeferredClose`) while it asks about unsaved overlay changes or waits
for a capture or the settings, and closes the window again afterwards. WPF throws at every `Show()` and
`Close()` while the `Closing` event is being raised, so `BeginDeferredClose` returns only after it. Tests:
`ShellClosingTest`, with the real window.

It waits for `CaptureManager.FinishCapture`: the capture ends as with the hotkey, its file is written and the
overlay that `AutoDisableOverlay` switched off is shown again, a countdown is cancelled. Before 1.9.4 the
capture was lost and the overlay stayed off after the next start. Hotkey, capture time and exit can stop the
same capture; it is stopped once, and all of them wait for the same task. The combined file of an aggregation
is written a second after the last run (`IOverlayService.AggregatedFileWrite`); the exit waits for it too. A
sensor, overlay or RTSS call that fails at the stop is logged, and the file is written nevertheless. A start
is refused until the former capture is saved, also through REST and MCP: the write still reads its options,
times and sensor data. A Windows shutdown or a crash during a capture still loses it and leaves the overlay
off. Tests: `FinishCapture_*`, `StartCapture_*` and `StopCapture_*` in `CaptureManagerTest`.

## Settings that cannot be saved, starts from a temporary folder

A failed write of `AppSettings.json` does not end the app. `JsonSettingsStorage` tries a save four times;
after the last attempt `.Catch` ends that save with `false`, so `WaitForPendingSaveAsync` (awaited by the
window close) completes, and publishes the error on `SaveFailures`, which replays the latest one to a late
subscriber. A setting changed while the file is written belongs to the pending save as well. Before 2026-11-10
the error reached a `Subscribe()` without an error handler, and Rx threw it on the thread pool: crash reports
of the portable version in `OneDrive\Documents`, where Controlled folder access denied every write (creating a
file failed as "Could not find file"), and in a deleted WinRAR folder. `App` shows the first failure of a
session (`Appxaml_SettingsNotSaved*`, one text for the portable and one for the installed version); the
settings stay in memory and the next change tries again.

An archive program that runs `CapFrameX.exe` from an archive extracts the archive to a temporary
folder and deletes it once it considers the program finished. WinRAR (`%TEMP%\Rar$EXa…`) did so 3 s
after the start while CapFrameX was running: the configuration and captures folders went with it,
and every DLL not loaded yet (`System.Management`, `RAMSPDToolkit-NDD`). `TemporaryFolderStart`
(`CapFrameX.Configuration`) recognizes a folder below `Path.GetTempPath()` (unless TEMP names a
drive root) or below any `\AppData\Local\Temp\`. `App.OnStartup` then explains it
(`Appxaml_TemporaryFolder*`, in the configured language, else in the one of Windows) and exits before
anything is written. Tests: `JsonSettingsStorageSaveFailureTest`, `TemporaryFolderStartTest`.

## Portable mode at startup

`PortableModeDetector` reads `portable.json` before the log exists. A file it cannot use (invalid JSON,
mostly a single backslash in a path, an empty file, an impossible path) ends the start with a message
(`LoadError`, `App.AbortStartup`), as does a log folder that cannot be created (missing or read-only drive).
Up to 1.9.3 the first silently switched to installed mode, so settings and captures seemed lost and nothing
was logged, and the second ended the app without a message, because the exception handlers are set up later.
The static methods of `PathService` resolve the folders `App` needs before the container exists; do not
resolve `portable.json` paths anywhere else.

`CapFrameXConfiguration` stores the four folder settings (observed, capture root, screenshots, cloud)
relative to the app folder (`.\Portable\Mine`) when they lie inside it, in portable mode only, and returns
them with their full path (`PortableFolderSetting`). Tests: `PortableModeTest`.

## Crashes without a dialog

A .NET exception that nothing handles is logged and shows the "Fatal Error" dialog
(`SetupExceptionHandling`). A native crash, a stack overflow, heap corruption and a process another
program ends stop CapFrameX before either. Issue 489 (2026-11-26) had nothing else: 1.9.1.5 on a fresh
Windows 11 closed about 6 s after every start, silently, while the Info page still waited for the
hardware detection. Two records cover such ends now:

- **Session marker.** `CapFrameX.session.json` beside the logs (`SessionMarkerFile`; no `.log` name,
  so the log roller keeps it) holds the PID, the process start, the version and a phase. `App` writes
  it once the startup checks passed, before Prism builds anything, sets `ShuttingDown` at the start of
  `ApplicationExit` and `WindowsSessionEnding` in `OnSessionEnding` (kept from then on: Windows cutting
  the exit short is no failure of CapFrameX), and deletes it as the last step of `ApplicationExit`. A
  start that finds one runs `UnexpectedExitReport` in the background: a warning that the previous
  session ended without shutting down or did not finish its shutdown (an information after a Windows
  shutdown), then what the Windows event log recorded since that session started, read from the named
  event data, which do not depend on the language: Application Error 1000 and Application Hang 1002
  of `CapFrameX.exe` with its PID (module, version, path, exception code and its name, offset), .NET
  Runtime 1023/1025/1026 that name `CapFrameX.exe` (with the stack of a stack overflow), Kernel-Power
  41 and BugCheck 1001 of the System log (PawnIO runs ring-0 code). Each of them ends the session, so
  events more than 10 min after the first one belong to later sessions; at most five are written.
  Without any, the report says that another program may have ended it. The update restart ends a
  previous instance that hangs in its exit after 30 s; the next start then reports an unfinished
  shutdown.
- **Hardware detection steps.** `Computer.Detect` (LibreHardwareMonitorLib) logs `Hardware detection:
  <step>` before SMBIOS is read and before each hardware group is created, whose constructors load
  vendor libraries and drivers; CapFrameX runs SMBIOS, CPU, NVIDIA GPUs, AMD GPUs, Intel GPUs, Memory
  and Storage. `SensorService` closes them with `Hardware detection finished in … ms: <hardware>`, and
  the PmcReader plugin, which initializes beside them, logs its start and its end. A log that ends with
  a step line was cut off in that step. PawnIO is installed or started in the first step that loads one
  of its modules, the CPU on AMD and Intel processors.

The current log file can be `CapFrameX_0NN.log`, so ask reporters for the whole `Logs` folder. Tests:
`SessionMarkerTest`, `UnexpectedExitReportTest` (also runs both event log queries on the test machine).

## Autostart task

"Autostart" registers the scheduled task `CapFrameX` (`AutostartTask`, `CapFrameX.ViewModel`): at the
user's logon plus 20 s, elevated, with the app folder as working directory. The app registers it again
at every start (`ColorbarViewModel.OnAutostartChanged`), so changes made to the task by hand do not
last. The Task Scheduler's defaults for a new task do not suit CapFrameX, so the task sets two of them:

- **Priority** `Normal` (`<Priority>5</Priority>`). The default is 7, below normal, and PresentMon
  inherits the priority class of CapFrameX. A user reported on 2026-11-22 that the hook-free frame time
  and frame rate charts did not work after an autostart until CapFrameX was started by hand. The likely
  cause, not reproduced: under a game's load PresentMon and the overlay's render thread fall behind the
  game's threads, rows arrive late and in waves, and the replay clock holds; the values, refreshed once
  per second, barely show it.
  Tasks registered before 1.9.3 have no priority, so `App.OnStartup` raises the process to normal
  priority when it starts below it, before PresentMon starts (`StartupProcessPriority`, log `Started
  with process priority BelowNormal, raised to Normal.`), and the installer's
  `UpdateAutoStartTaskPath` sets both values in an existing task.
- **Execution time limit** none (`PT0S`). The default ends the task, and CapFrameX, after 72 hours.

Tests: `AutostartTaskTest` (a definition only, nothing is registered), `StartupProcessPriorityTest`.

The working directory is still nothing to rely on: a shortcut with another "Start in" folder or a
launcher sets their own. Files beside the executable are found through `AppContext.BaseDirectory`.
The task of 1.8.x had no working directory, so CapFrameX ran in System32 and every sound failed to
load (crash reports of 1.8.6.2); `SoundManager.GetSoundFilePath` now builds absolute paths. Until 2026-12-28
the chart help in the settings stayed empty and the bundled process list with its online update was skipped,
both without a message, when CapFrameX started in System32; `explorer.exe <path of CapFrameX.exe>` from a
shell does that. Tests: `SoundManagerTest`, `BundledFilesTest`.
