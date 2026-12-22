# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

CapFrameX is a Windows desktop application for frametime capture and analysis, built on Intel's PresentMon. It provides an overlay via Rivatuner Statistics Server (RTSS) and is used for gaming performance benchmarking.

## Build Commands

### Prerequisites
- Visual Studio 2026 (toolset v145; the native projects pin it)
- WiX Toolset v6.0.2 — nothing to install. `CapFrameXInstaller` and `CapFrameXBootstrapper` are SDK-style projects (`<Project Sdk="WixToolset.Sdk/6.0.2">`); MSBuild restores the SDK and the `WixToolset.*.wixext` extensions from NuGet, so build them with `/restore`. The extension versions live in `source/Directory.Packages.props` and must match the SDK version. Stay on v6: WiX v7 requires accepting the Open Source Maintenance Fee EULA before it builds, which is the owner's decision. The HeatWave Visual Studio extension only adds IDE integration.
- C++ MFC build tools

### Build the Main Application
```bash
nuget restore CapFrameX.sln
msbuild source\CapFrameX\CapFrameX.csproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
```

### Build Native C++ Components (required for full functionality)
```bash
msbuild source\CapFrameX.Hwinfo\CapFrameX.Hwinfo.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
msbuild source\CapFrameX.IGCL\CapFrameX.IGCL.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
msbuild source\CapFrameX.ADLX\CapFrameX.ADLX.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
```
Build them before the application. They are reached through P/Invoke only, so they are solution
build dependencies, not project references, and they build into their own
`source\<project>\x64\<Configuration>\`. The `StageCapFrameXNativeRuntime` target in
`CapFrameX.csproj` copies the three DLLs from there next to `CapFrameX.exe` and logs every DLL it
cannot find; a missing one does not fail the build, the sensor groups just fall back silently.
`CapFrameX.RTSSInterface` (C++/CLI) is an ordinary project reference and needs no staging.

### Output layout
Every project builds into its own `bin\x64\<Configuration>\<tfm>\` (`obj\` beside it); the native
projects into `x64\<Configuration>\`. There is no shared output folder: `source\bin` and the flat
`source\CapFrameX\bin\x64\<Configuration>\` were the former LibreHardwareMonitorLib and .NET
Framework layouts. Folders for other target frameworks (`net10.0-windows`, `net9.0`, `netstandard2.0`, `net472`, ...)
are leftovers of earlier builds and can be deleted.

### Build Installer
```bash
msbuild source\CapFrameXInstaller\CapFrameXInstaller.wixproj /restore /p:SolutionDir=%CD%\ /p:Configuration=Release /p:Platform=x64
msbuild source\CapFrameXBootstrapper\CapFrameXBootstrapper.wixproj /restore /p:SolutionDir=%CD%\ /p:Configuration=Release /p:Platform=x64
```
Build the application (and the native DLLs) first: the MSI's file list is harvested at build time
from `source\CapFrameX\bin\x64\<Configuration>\net11.0-windows` by the `<Files>` element in
`Product.wxs`, whose `<Exclude>` entries replace the former `heat.exe` step and `filter.xslt`.
The bundle stays a 32-bit Burn bundle (`InstallerPlatform=x86`), as WiX v3 bundles were; the chained
MSI is x64. Its VC++ redistributables are remote payloads verified by their Authenticode signer.
The bundle also builds `CapFrameXBootstrapper.BAFunctions` (native, always Win32, packages restored by
`/restore` or `nuget restore`): a BAFunctions DLL for WixStdBA that plans a newer installed CapFrameX
bundle as an upgrade instead of a downgrade. Without it Burn refuses to run an older setup
(`0x80070666`) although the MSI allows downgrades, which also blocks the in-app rollback. Only setups
that contain the DLL can downgrade; releases built before it still refuse.

### Run Tests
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

The category also holds `HotkeyWitnessIntegrationTest`, which drives the real global hotkey hook and
the hotkey witness with F24 presses injected through `SendInput` (see "Global hotkeys and the hotkey
witness"). It needs no administrator rights but an unlocked interactive desktop whose foreground
window is not elevated above the test process; otherwise it reports itself inconclusive. The presses
go to the foreground window, so do not type meanwhile.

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

### Measure CPU load
`scripts\Measure-CpuLoad.ps1` (elevated, no CapFrameX running) measures the CPU time and cycles of
CapFrameX.exe and its PresentMon process without capturing: `Idle`, `PresentMon` (game running,
renderer `Off`), and per renderer `-Hidden`, `-NoSensors`, `-Sensors` (optionally `-Design`). It runs
the app output in a portable sandbox under `temp\cpu-load`, one fresh start per scenario with vkcube
as target, primes the configuration once (the `NoSensors` overlay profile is saved by the app through
MCP), breaks CapFrameX's CPU down by thread name and compares with `-BaselineReport`. Keep it in step
with the settings it writes (`OverlayRenderer` and its mirror flags, `IsOverlayActive`,
`ActiveOverlayDesignProfileId`) and the endpoints it reads (`/api/version`, `/api/processes`,
`/api/metrics`, MCP `cfx_get_overlay_entries`/`cfx_set_overlay_entry`). Details: `scripts\CPU_LOAD_TEST.md`.

### MPO check for users
`scripts\MpoCheck\` (`Run-MpoCheck.cmd` → `MpoCheck.ps1`, README for users) needs no build: it reads the
D3DKMT plane caps of every display and records a fullscreen D3D11 test scene with PresentMon, alone
and with an overlay window at 10 and 60 Hz, then zips a report onto the desktop. PresentMon comes
from the CapFrameX installation; the script elevates unless the user is in Performance Log Users.
The overlay window mirrors the hook-free one (`OverlayWindow.cpp`/`GraphicsDevice.cpp` in the OSD
repo: the same extended styles, a BGRA8 flip-discard composition swapchain with premultiplied
alpha); keep it in step when those change. It presents from the script's process, so PresentMon
records its frames too: the analysis keeps the test scene's swapchain (`SwapChainAddress`) and
takes frame gaps from present time + `MsUntilDisplayed`, because a late-written composed row
carries deltas to an older frame. The scene renders at half the refresh rate so `MsUntilDisplayed`
measures the display path, not a full present queue. After the overlay appears (its swapchain's
first present), DWM may compose the game for a while before it returns it to its plane: on an
RX 9070 XT between none and about 8 s, varying from run to run. So each overlay stays visible for
at least 15 s, and the verdict tells "keeps its plane", "composed for N s, then back" and "still
composed at the end" apart. A GDI window over the game behaves differently: on the same PC it was
composed throughout.

### Frame generation trace for vendors
`scripts\FrameGenTrace\` (`Run-FrameGenTrace.cmd` → `FrameGenTrace.ps1`, README for users) records a
WPR trace of a running game for GPU vendors and the PresentMon team, written for AMD's FSR Frame
Generation with Driver-Assisted Frame Pacing (Adrenalin 26.10.1+), where PresentMon sees each frame
pair reach the screen at almost the same time while a camera shows even pacing. The profile it writes
(`FrameGenTrace.wprp`) enables every provider PresentMon reads, with the keywords of
`EnableProvidersListing` in `PresentMonTraceSession.cpp`, so the trace replays with `--etl_file`;
keep it in step when PresentMon adds providers. It also records DxgKrnl GPU scheduling, the HAGS log and
kernel thread scheduling, replays the trace with the installed CX-PresentMon (CapFrameX's arguments)
and summarizes the busiest swapchain, including the share of displayed frames within 1 ms of the
previous one. `-ExtraProviders` adds providers a vendor asks for, `-EtlFile` re-analyzes a trace.

### Capture helper for Windows 7
`tools\CapFrameX.CaptureHelper\` (README there) is a separate WPF app on .NET Framework 4.8, outside
`CapFrameX.sln`, for Windows 7, where neither CapFrameX (.NET 11) nor any PresentMon from 2.0.0 on
starts. It bundles PresentMon 1.10.0, one build per bitness (`-p:Platform=x86|x64`; `build.ps1` builds
and zips both), and runs it with `-output_stdout -qpc_time -no_track_display`. Captures are buffered as
in `CaptureManager` (an archive of the last 500 rows, every row of the target from the start request on,
cut 2.5 s after the end) and cut by `QPCTime` in `CaptureWindow`, which follows
`GetAdjustedCaptureData` and `DropFramesOfFirstStartTime`. `-no_track_display` is required, since with
display tracking 1.10.0 completes hardly any present on current Windows 11 builds. The target (the
selection in the process list) is filtered by the app, not by PresentMon: `-process_id` needs a restart
per target, after which rows arrived only 1 to 4 s later, and empties the list of other processes.
Before it starts PresentMon, the app ends the session of one a crashed helper left behind and waits for
it: with `-stop_existing_session` alone, the old instance's shutdown also ended the new session. Its
window rules and its Average, P1 and P0.2 (`FrametimeStatisticProvider`, MathNet's R-8 quantile over
1000 / frame time) follow the main app; keep them in step when `CaptureManager` or the metrics change.

## Architecture

### Solution Structure
The solution (`CapFrameX.sln`) contains ~40 projects mixing C# (`net11.0` / `net11.0-windows`,
plus one .NET Framework 4.7.2 installer-action project) and C++ native code.

### Layer Organization

**UI Layer (WPF + MVVM)**
- `CapFrameX` - Main shell application, entry point, DI container setup (DryIoc)
- `CapFrameX.View` - XAML views and UI controls
- `CapFrameX.ViewModel` - ViewModels for all views (30+ view models)
- `CapFrameX.MVVM` - MVVM infrastructure and base classes

**Core Services**
- `CapFrameX.PresentMonInterface` - Wrapper around Intel PresentMon for frametime capture
- `CapFrameX.Capture.Contracts` - Capture service interfaces
- `CapFrameX.Statistics.NetStandard` - Statistical calculations (percentiles, averages)
- `CapFrameX.Statistics.PlotBuilder` - Chart data generation
- `CapFrameX.Overlay` - Overlay management
- `CapFrameX.Sensor` / `CapFrameX.Sensor.Reporting` - Hardware sensor data collection

**Data Layer**
- `CapFrameX.Data` - File I/O, record management (JSON/CSV capture files)
- `CapFrameX.Data.Session` - Session state management
- `CapFrameX.Configuration` - AppSettings.json handling
- `CapFrameX.Contracts` - Interface definitions

**Native Interop (C++ DLLs)**
- `CapFrameX.RTSSInterface` - Rivatuner Statistics Server integration
- `CapFrameX.Hwinfo` - HWInfo64 sensor integration
- `CapFrameX.IGCL` - Intel Graphics Control Library
- `CapFrameX.ADLX` - AMD Display Library

**Webservice (ASP.NET Core, `net11.0`)**
- `CapFrameX.Webservice.Host` - API host
- `CapFrameX.Webservice.Implementation` - Business logic
- `CapFrameX.Webservice.Data` - DTOs, commands and queries; `net11.0`, and the only
  webservice project the desktop app references (through `CapFrameX.ViewModel`)

Data is served from Squidex (`SquidexService`), not from a database — the Entity Framework
persistence layer was dropped.

**Charting**
- `CapFrameX.Charts/Core40` - Vendored LiveCharts core
- `CapFrameX.Charts/WpfView` - Vendored LiveCharts WPF controls
- OxyPlot is consumed through NuGet packages rather than a repository project

### Key Dependencies
- Prism 9.x (MVVM framework)
- DryIoc (IoC container)
- MahApps.Metro + MaterialDesign (UI styling)
- System.Reactive (Rx)
- OxyPlot 2.2 NuGet packages (charting)
- Serilog (logging)

### Build Output
- Platform: x64
- Target framework: `net11.0-windows` from 1.9.3 on (1.9.0 to 1.9.2: `net10.0-windows`; SDK-style projects; legacy 1.8.x was .NET Framework 4.7.2)
- Main output: `source\CapFrameX\bin\x64\Release\net11.0-windows\`
- Installer output: `source\CapFrameXBootstrapper\bin\x64\Release\CapFrameXBootstrapper.exe`

## Hook-free OSD (external source)

The hook-free OSD lives in the **private** repo [CXWorld/CapFrameX.OSD](https://github.com/CXWorld/CapFrameX.OSD), checked out separately at `..\CapFrameX.OSD`, a sibling of this repository. Prebuilt binaries in `external/CapFrameX.OSD-prebuilt/` let the public repo build without private sources:

- `source/Directory.Build.props` detects the sibling checkout and selects source builds for Interop and Controls. Override its location with `CfxOsdSourceDir`; the legacy `CfxOsdSubmoduleDir` override remains supported. Without source, builds reference the prebuilt DLLs. Force the fallback with `/p:CfxOsdFromSource=false`, and add `/restore` when the previous build used the sources: the restored assets still list the private projects.
- The native renderer `cfx_osd_core.dll` is staged from the selected checkout's CMake output if built (`../CapFrameX.OSD/CapFrameX.OSD/build/bin/RelWithDebInfo`; with the checkout on its `release/2.0.0`, which is split into `CapFrameX.OSD.Shared`, `.Windows` and `.Linux`, `../CapFrameX.OSD/CapFrameX.OSD.Windows/native/build/bin/RelWithDebInfo`: `Directory.Build.props` finds either layout through `_CfxOsdManagedDir`, `_CfxOsdNativeTreeDir` and `_CfxOsdSharedNativeDir`), else from the prebuilt folder. Explicit prebuilt mode also applies to hooks and Vulkan payloads.
- `source/CapFrameX.OSD.Integration` (adapter mapping `IOverlayEntry` onto the OSD, references `CapFrameX.Contracts`) intentionally stays in this repo; everything CapFrameX-independent (native core, Interop, WPF editor controls) lives in the OSD repo.
- After OSD changes: update the DLLs in `external/CapFrameX.OSD-prebuilt/` (see its README) and record their source revision and hashes there. When the Vulkan layer code changed, also replace the installed layers (`C:\Program Files\CapFrameX\vulkan` and `vulkan\x86`): games load the registered copies, not the build output (the README's "Updating" section says which sources count).

### Hook-free visibility

The hook-free overlay is only visible while the capture process list has at least one entry.
`CaptureViewModel` publishes the list's size through `IProcessService.ProcessCountStream` — the PID
stream is no substitute, it stays 0 while several processes wait for a selection — and
`OsdOverlayBridge` folds it into its visibility (`_active && _hasProcesses && exist`). An empty list
is a soft-hide like any other, so the renderer keeps existing. The overlay hotkey is untouched: it
toggles `IsOverlayActive`, which hides a visible overlay at any time but cannot show one past the
gate; the toggled state takes effect once a process is detected. RTSS and the in-game hook are not
affected.

### Hook-free tile values and root repaints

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

### MPO warning

The hook-free window is a topmost window, so a game below it keeps independent flip only on an MPO
plane of its own. `MpoSupportProbe` (`CapFrameX.Overlay/MpoSupport.cs`) asks the display driver for
the planes of the hook-free display (`D3DKMTGetMultiPlaneOverlayCaps`, as `scripts\MpoCheck` does;
the counts include the base plane, so a game needs `min(MaxPlanes, MaxRGBPlanes)` ≥ 2) and reads
`OverlayTestMode` under `HKLM\SOFTWARE\Microsoft\Windows\Dwm` (5 switches MPO off). Without a plane,
or with MPO switched off, the Overlay tab shows a red warning under both hook-free choices (OSD
options and the Designs tab's output) whether or not hook-free is selected, and `CapFrameX.log`
records `MPO check for the hook-free display …` whenever the result changes. Caps the driver does not
report (remote session, basic display driver) do not warn. The caps can only rule MPO out: with
planes reported, DWM may still compose for a while (see "MPO check for users"), which the Present
Mode entry shows in the game. Tests: `MpoSupportTest`.

### Capture process list

`PresentMonProcessList` lists the processes PresentMon reports presents for: a data row lists its
process only while `ProcessHelper.IsProcessAlive` says it is alive, and a pass once per second drops
the exited ones. PresentMon can deliver rows after their process exited (on 2026-10-25 one nine
seconds after a test app closed, under the name `<unknown>`). Listed again, such a process stood
beside the game until the next pass, and with two entries the target selection of that time picked
none, so the in-game overlay hid. Only a new entry is checked, an exited one at most once per pass.
`IsProcessAlive` counts only a conclusive answer as exited (a PID Windows no longer knows, an exit
code); a process that denies the query is alive, so a protected process no longer drops out on every
pass. Tests: `PresentMonProcessListTest`, `ProcessHelperTest`.

Every entry also counts its presents, `MsGPUBusy` time, latest `PresentMode` and generated frames
(`FrameType`) in one bucket per pass; the columns are found by name in the header row, which is read
on the producer thread. `ICaptureService.GetProcessActivity` returns them over the last 3 completed
passes (`ActivityWindowSeconds`): presents/s, GPU busy share (capped at 1, null before the first
complete pass and without the column), idle seconds since the last present. `DominantPresentMode` is
the mode of most presents in the current and the previous pass (rows arrive in waves), a tie going to
the latest present, null without presents in them: one differing present does not decide it.

### Automatic capture target

While the user selected no process, the capture and every overlay renderer follow the process
`CaptureTargetResolver` (`CapFrameX.Data/CaptureTarget`, pure) picks; the selection always wins and
the automatic target never touches the ignore list (which is uploaded and needs a PresentMon restart).
`CaptureViewModel.UpdateAutoTarget` updates it with every list update: a single process is the target
without any rule (and stays it when a second one appears), the rules only run while at least two
processes are listed and the user selected none. A selection suspends them; clearing it resolves at
once. Rules in order, the first that names exactly one process decides:

1. a capture request (hotkey) takes the listed process in the foreground, unless it is idle (the
   tracker already knows it, nothing is queried at the request);
2. GPU dominance: at least 10 % busy and 3× every other candidate, all of them measured (an
   unmeasured process may be the game that just started);
3. the previous target (`_lastPublishedProcessId`), so a paused or minimized game keeps it;
4. the candidate that owned the foreground window last, unless idle (`ForegroundProcessTracker`: a
   `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` hook on the UI thread, installed only while the list has
   entries, which reads the foreground once at installation and polls nothing; only a frame window of
   class `ApplicationFrameWindow` has its child windows searched, for the UWP app drawing inside it);
5. the only process that presented within 2 s, when every candidate has statistics;
6. the only known game: a process list entry with a game name that is not ignored, or an executable in
   a game library folder (`IsGameLibraryPath`: Steam, Epic without its launcher, GOG, Xbox, Ubisoft,
   EA, Amazon; not WindowsApps);
7. the only process that presents like a game: `Hardware: …` present modes or generated frames;
8. processes of one executable: the first, as before.

Otherwise nothing decides (two games at once) and the user selects, as before. The thresholds are
preliminary: every change of the target or of the candidates while several are listed logs
`Capture target: … - <reason>: <detail>. Candidates: …` with each candidate's statistics, the material
to calibrate them; a capture request that changes the target logs `Capture request: …`. The status
reads "… auto-selected from N processes". The once-per-second list update rebuilds the ignore filter
and the known-game lookups only after `ProcessList.ProcessesUpdate` reported a change
(`RefreshProcessListCaches`, a generation counter bumped on the thread of the change); the
executable paths are read once per process. Tests: `CaptureTargetResolverTest`,
`ForegroundProcessTrackerTest`, `PresentMonProcessListTest` (`Activity_*`), `CaptureViewModelTest`.

### Remote API and the overlay hotkey

`/api/osd` and `/ws/osd` serve `IOverlayService.CurrentOverlayEntries`, and they keep working with
the overlay switched off (ALT+O). `IRemoteOverlayDemand` tracks the API clients: an HTTP read
holds a 30 s lease, a `/ws/osd` connection holds the demand until it disconnects. While it is
active, `OverlayService` runs the entry feed in `EntryFeedMode.RemoteOnly`: RTSS is released
and never fed, and the hook-free bridge and the hook metrics publisher ignore the updates. The
sensor poller treats it like an active overlay, so the hardware values in the API stay current.
The renderers follow `IsOverlayActive` alone. "Hide OSD on RTSS" (`HideOverlay`) is unrelated:
it keeps the overlay *on* and only suppresses the RTSS output.

### Embedded web server lifetime

`EmbeddedWebServerHost` (`CapFrameX.ApiInterface`) runs the server that `WebserverFactory` creates
from `App.OnStartup` to `ApplicationExit`: on the configured port, else on a free one
(`HttpListenerException`), and `Dispose` cancels its `RunAsync` before it disposes it. Its task never
faults. Before, `App` ran the server in a task nobody awaited, and disposing it while it waited for a
request ended that task with an `ObjectDisposedException` from `HttpListener.EndGetContext`; the
finalizer reported it minutes later through `TaskScheduler.UnobservedTaskException` as a fatal
"Unhandled exception" (crash reports of 1.7.1.6). Tests: `EmbeddedWebServerHostTest` (the
`HttpListenerMode.Microsoft` case is inconclusive unless http.sys lets the test listen on localhost).

### Who may use the embedded web server

The server listens on `http://*` and every request passes `RemoteAccessGuardModule` first
(`RemoteAccessPolicy`, pure):

- **Caller:** a loopback address (also IPv4-mapped), unless "Allow access from the network"
  (`WebserviceAllowRemoteAccess`, default off) is on; then also private, link-local, ULA and
  100.64/10 (Tailscale) addresses, never a public one. The policy reads the setting at every request,
  so the switch needs no restart.
- **Host header:** an IP address, `localhost` or this machine's name (NetBIOS and DNS host name, also
  with `.local`, the domain or a trailing dot). This stops DNS rebinding.
- **Origin:** a page on this machine, with network access one at a private address, or `http://absolute`,
  the origin OBS gives a browser source's local file. A request without Origin that a browser marks
  `Sec-Fetch-Site: cross-site` (a website's image or script tag) counts only with a Referer of such a
  page: `<img src="http://localhost:1337/api/osd">` on a website would otherwise hold the remote overlay
  demand and switch RTSS off. Tools send neither header.

An allowed origin gets CORS headers naming it; there is no `WithCors()` any more. A refusal is logged as
`Web server: refused …` once per minute and key (`RefusalLog`), with the count held back meanwhile: an OBS
source retries its WebSocket every few seconds. Until 2026-12-16 the server answered any caller with CORS
`*`: a website could read the sensors and the overlay through the WebSockets and drive `/mcp`.

`/mcp` also needs `Authorization: Bearer <McpAccessToken>` (generated when MCP is switched on, shown
under the switch; README "MCP Server") and an `application/json` body of at most 32 MiB, which a browser
cannot send without a preflight. MCP record ids take paths on a drive only (`McpRecordPath`: `C:\…`;
`\??\UNC\host\share` passed `Path.IsPathFullyQualified` and Windows opened it over SMB), and
`POST /api/capture`'s `RecordDirectory` has to lie below the capture root
(`CaptureController.IsAllowedRecordDirectory`): a UNC path made the elevated app authenticate to that
host. `cfx_set_config` cannot change the settings that decide access, paths the app opens or writes, or
the autostart. `scripts\Measure-CpuLoad.ps1` writes its own token into the sandbox and sends it. Tests:
`RemoteAccessTest`, `TileProfileMcpEndpointTest` (`RequestsWithoutTheTokenOrWithoutAJsonBodyAreRefused`).

### Overlay renderer selection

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
renderer switch. Tests: `CaptureManagerTest` (`AutoDisableOverlay_*`), `OverlayProfileRefreshTest`.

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

### Injectable hook copy

The hook is injected from a copy, `%LOCALAPPDATA%\CapFrameX\hook\<arch>\cfx_osd_hook_<tag>.dll`, so a
running game does not lock the staged DLL. Any process of the user can write there, and the elevated
CapFrameX injects into games that may run elevated, so `InjectableHookCopy` uses the copy only while its
SHA-256 equals the staged DLL's (otherwise it replaces it) and holds it open without write or delete
sharing until `LoadLibraryW` returned; a junction or link between LocalAppData and the copy is refused.
Until 2026-12-16 an existing file of that name was injected as it was. Test: `InjectableHookCopyTest`.

### Hook-free stand-in: Direct3D 9, anti-cheat and blacklist

Only the selected renderer draws: an in-game overlay that cannot run leaves the game without an
overlay (`Unavailable`). The exceptions are the processes the in-game renderer can never draw in
(`HookOverlayManager.IsHookFreeFallback`): Direct3D 9 games and the games the target policy refuses
for good (`HookTargetPolicy.RequestsHookFreeFallback`): an anti-cheat module (`AntiCheatMarkers`:
EasyAntiCheat, BattlEye, VAC), Ricochet, another kernel anti-cheat that denies the module scan (below),
and the injection blacklist (CS2 Trusted Mode, VALORANT's Vanguard, AoE II DE and AoM Retold, which
crash). The hook-free window injects nothing, and the policy always left it available. The transient
startup failures (`IsTransientStartupFailure`: `process identity check failed`, `module scan failed`,
`module scan returned no modules`, `module enumeration failed`) do not qualify: they often pass within
seconds of a start, and every switch would create or remove the hook-free window. The reasons are
matched by `AntiCheatReasonPrefix`, `RicochetReasonPrefix`, `KernelAntiCheatReasonPrefix` and
`BlacklistReasonSuffix`; keep the texts built from them.

A kernel anti-cheat hides its user-mode modules behind a denied scan (`module scan failed (5)`), which
alone stays transient. Denuvo Anti-Cheat did so for The Finals (`Discovery-d.exe`, 2026-12-21): the
status read `Unavailable` and nothing drew. So a denied scan while the driver service of a known kernel
anti-cheat runs is final (`HookTargetPolicy.GetDeniedScanReason`, after Ricochet's services, from the
same SCM driver list; `KernelAntiCheatDriverServices`): `Denuvo Anti-Cheat` (seen here; start type
manual, so it runs while a protected game runs), `BEDaisy` (BattlEye), `EasyAntiCheat_EOSSys`,
`EasyAntiCheatSys` and `FACEIT` (known names, never seen denying a scan here). The block reason starts
with `kernel anti-cheat <name>`. A driver left running after its game makes another game that denies
the scan get the hook-free window too, which beats no overlay. A kernel anti-cheat outside the list
still leaves its game without an overlay.

PresentMon reports `D3D9` for a Direct3D 9 game (Resident Evil 6 on 2026-10-28), and neither the
hook nor the Vulkan layer draws on it (`RuntimeRequestsHookFreeFallback`). PresentMon's `Other` does
not qualify: Vulkan titles that present outside DXGI report it too, and the layer draws for the
target PID whatever PresentMon reports, so an OpenGL game stays `Unavailable`.

Ricochet is Call of Duty's kernel anti-cheat. It denies
the module scan even to an elevated CapFrameX (`module scan failed (5)`), so `HookTargetPolicy`
recognizes it from outside: `Randgrid.sys` in the executable's folder or up to two folders above
(`FindRicochetDriver`; COD HQ from the Xbox app keeps it in `Content\`, beside `cod.exe` and above
`sp26\sp26-cod.exe`), or a denied scan while a kernel driver service `atvi-randgrid*` runs
(`atvi-randgrid_msstore` for the Store build, read without administrator rights). The path comes
from `QueryFullProcessImageName` with `PROCESS_QUERY_LIMITED_INFORMATION`, which Ricochet grants;
`MainModule` needs the module access it denies. The block reason starts with `Ricochet anti-cheat`.

In every case the in-game renderer stays selected: `HookOverlayManager.HookFreeFallbackStream`
(transient, the stored selection stays `InGame`, log `HookOverlay: the hook-free overlay stands in
for pid …`) feeds `OsdOverlayBridge` (`Exists`/`IsShown`, the usual soft-hides apply), and the status
reads `Blocked` with "…; the hook-free overlay is shown instead." The design publisher keeps its
telemetry for the in-game mode anyway, so the stand-in draws the active design. RTSS stays off.
Tests: `HookOverlayStatusEvaluatorTest` (`HookFreeFallback_*`), `RicochetDetectionTest`,
`KernelAntiCheatDetectionTest`.

The policy's evaluation (process, image path, Ricochet's driver, a module snapshot, for a denied
scan the driver services) ran on the PresentMon reader thread every 2 s for the whole session. Its
verdict cache (`HookTargetPolicyCache`) evaluates on the calling thread only when no verdict for the
PID exists, returns a stale one and refreshes it in the background, and reports every changed
background verdict (`HookTargetPolicy.VerdictChanged`, which `HookOverlayManager` applies and, for a
target that now passes, injects). The row paths (`HookOverlayManager.OnFrameRow`, `TryInjectAsync`,
`HookFrametimePublisher`) only read it (`TryGetVerdict`); right before `LoadLibrary` the injection
asks for a current one (`IsAllowedFresh`). Lifetimes (`HookTargetPolicySchedule`): a clean verdict
2 s during the first 30 s of a target, then 10 s; a final denial (`RequestsHookFreeFallback`) is
kept for the process; any other denial, a transient startup failure above all, 2 s. `Invalidate`
also discards a background evaluation still running for the PID. Tests: `HookTargetPolicyCacheTest`.

### Graphics API label (`<APP>`)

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

### Target runtime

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

### In-game chart source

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

### Frame generation in the frametime graphs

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

### Present mode entry

`OnlinePresentMode` ("Present Mode", an `OnlineMetric` text entry) shows PresentMon's `PresentMode` of
the target in every renderer, the remote API and tile designs (text source `metric/OnlinePresentMode`,
semantic key `presentMode`), shortened by `PresentModeLabel` (`HW: Legacy Copy`, `MPO: Independent
Flip`, `Composed: GPU Copy`, ...; unknown names pass through). Capture files and logs keep PresentMon's
names. No hook can provide it: DWM decides it after the present. `OnlineMetricService.GetOnlinePresentMode`
returns the mode of most of the target's presents within the last second, so a second swapchain or a
single composed frame does not make it flicker; a tie goes to the newest present, `Unknown` only shows
when nothing else was seen, and 2 s after the last present it is null (the entry reads "N/A"). The entry
is registered in `RealtimeMetricEntryDict`, so showing it makes the service evaluate rows, but it is
not one of the numeric `ONLINE_METRIC_NAMES`. Tests: `PresentModeEntryTest`, `OnlineMetricTelemetryTest`.

### Frame Warp entry

`OnlineFrameWarp` ("Reflex Frame Warp", group "Frame Warp", an `OnlineMetric` text entry behind "Present
Mode", hidden by default) shows whether PresentMon sees the warp markers of NVIDIA Reflex Frame Warp in the
target's frames, in every renderer, the remote API and tile designs (text source `metric/OnlineFrameWarp`,
semantic key `frameWarp`). The source is CX-PresentMon's column `PCLFrameWarpDetected`: 1 for a frame with
warp markers, 0 for a frame matched to PCL markers without them, NA for an unmatched one. It exists only in
a session with PC latency tracking (`--track_pc_latency --write_frame_warp`), so the entry follows
`UsePcLatency` like "PC Latency" (`CONFIG_GATED_ENTRIES`), and `ICaptureService.FrameWarpDetected_Index` is
-1 without it. `OnlineMetricService.GetOnlineFrameWarpDetected` looks at the target's presents within the
last second: one marker makes it "Detected", matched frames without one "Not detected" (`FrameWarpLabel`;
never "Off", because missing markers do not prove that the game's setting is off), unmatched frames alone,
or no present for 2 s, "N/A". A capture whose frames differ reads "Mixed" instead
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

### Upscaler and frame generation versions, frame generation factor

`UpscalerVersion` ("Upscaler version") and `FrameGenerationVersion` ("Frame generation version",
issue 481) name what the target runs, as "FSR 3.1.5", "DLSS 310.7.130", "DLSS RR 310.7.130" or
"XeSS 2.0.2", and `FrameGenerationFactor` ("Frame generation factor") how many frames reach the
display per rendered one ("2x", "3x", "4x"), in the classic rows, tile designs (semantic keys
`upscalerVersion`, `frameGenerationVersion`, `frameGenerationFactor`) and the remote API. Only what
is proven to run is named, never what is merely loaded or set: games load the libraries of
every technique they ship. The proof comes from the in-game renderer, the hook in a Direct3D game
and the Vulkan layer in a Vulkan game (see "Vulkan games" below), so the entries are renderer-gated
like `FrameGenerationTechnology` and `FrameGenerationStatus` and read "N/A" with RTSS and the
hook-free window. Unlike those two, which the hook's and the layer's OSD substitute in their classic rows,
CapFrameX fills in these values: `OverlayEntryProvider` asks `IUpscalingTechnologyVersionService`
(`UpscalingTechnologyVersionService`, `CapFrameX.OSD.Integration`) for the target PID, for a shown
row and for `GetTelemetryValues`; the texts come from `UpscalingVersionText` (pure).

- **FSR** is a property of the context a game dispatches, not of its library: the
  `amd_fidelityfx_upscaler_dx12.dll` of S.T.A.L.K.E.R. 2 has file version 4.0.2 and creates an
  FSR 3.1.5 context on an RTX 5090 (2026-11-21), and a driver may put a newer provider behind an
  older library. The hook observes `ffxDispatch` and asks the library for the provider of that
  context (OSD repo CLAUDE.md, "FidelityFX provider versions"); `HookFidelityFxVersionProbe` reads
  the result from `Local\CfxOsdHookFidelityFxV1_<pid>` (136 bytes, a publication counter that is odd
  while written; the name is taken as printable ASCII only). A version counts while its last dispatch
  is at most 3 s old on the hook's clock (`HookStatusProbe.CurrentTickCount`, see "Tick counts since
  .NET 11"). A library from before the provider query (`amd_fidelityfx_dx12.dll` 1.0.x) only names
  its default version, shown as "FSR 3.1.2 (DLL)": an override by the game or a provider of the
  driver is not visible there.
- **The DLSS and XeSS upscalers** are their library, so the version is the file version; the proof
  is the evaluation the game asks for with every frame. The hook observes the evaluation exports of
  `nvngx_dlss.dll` (Super Resolution and DLAA, "DLSS"), `nvngx_dlssd.dll` (Ray Reconstruction, which
  upscales in its place, "DLSS RR") and `libxess.dll` / `libxess_dx11.dll`, also of a DLSS library
  the NGX updater downloaded (OSD repo CLAUDE.md, "DLSS and XeSS upscaler use"), and publishes the
  time of the last evaluation with the file version of the library that ran it.
  `HookUpscalerUseProbe` reads `Local\CfxOsdHookUpscalerUseV1_<pid>` (72 bytes, same header and
  publication counter; both probes copy their block through `HookSideChannel`). Three components
  are shown, and a library without a version resource names nothing. NGX loads Ray Reconstruction
  beside Super Resolution, so only the evaluated one counts.
- **Which upscaler** (`UpscalingVersionText.Upscaler`): the one that ran last among those inside
  the 3 s window, so the text follows a switch in the game's settings. Upscalers whose last
  evaluations lie within 1 s of each other run at the same time, which only something that answers
  one upscaler's interface with another one produces; then a fixed order decides (DLSS RR, DLSS,
  XeSS, FSR), so the text does not alternate with every refresh.
- **Frame generation** needs the hook's telemetry to report the technique as on (`FgActivity` 2,
  heartbeat at most 3 s old). FSR then takes the version of its frame generation context from the
  same mapping. DLSS and XeSS are their library: `FrameGenerationRuntimeModuleVersions` finds
  `libxess_fg.dll` and `nvngx_dlssg.dll` among the target's modules (`HookModuleScanner`) and reads
  the file version, three components. NGX loads a downloaded or overridden DLSS-G as `<id>.bin`
  from `…\NVIDIA\NGX\models\dlssg…`, so that path counts too, and either one must carry
  "NVIDIA DLSS-G" in its file description: a replacement that maps DLSS-G onto another technique
  has the name but not the version. XeSS-FG may run in the Intel driver instead: the SDK asks the
  driver's `igxess_fg.dll` (in the driver store) whether it runs the context and then hands every
  call to it, and that copy stays loaded; when the SDK keeps the context, it unloads the driver's
  copy in the same millisecond (OSD repo CLAUDE.md, "XeSS-FG in the driver's runtime"). So a loaded
  `igxess_fg.dll` names the version, before every library of the game whatever their versions:
  driver 32.0.101.9175 runs the 1.3.1.78 SDK's context with its 1.3.3.93 (Dying Light: The Beast,
  CapFrameX.Test's `cfx_d3d12`, 2026-11-22), so the entry reads "XeSS 1.3.3", not "XeSS 1.3.1" as
  before; 32.0.101.8724 leaves the context to the SDK. The file descriptions are the same, so only
  the module name tells them apart, and the log line `Frame generation runtimes of pid …` names the
  module of each version. The scan runs in the background, only while that technique is on, again
  after 2 s while its library is missing and after 30 s otherwise; the caller gets the last finished
  scan.
- **The frame generation factor** is measured, because nothing says it for every technique: the
  NVIDIA app overrides the factor a game asks for, a dynamic factor changes by itself, and
  PresentMon names generated frames only where the runtime or the driver reports them. Its
  `FrameType` reads "Intel XeSS-FG" for XeSS-FG on any card, "AMD AFMF" for AFMF and, on a Radeon,
  "AMD FSR-FG" for FSR frame generation: 2602 of the 5203 frames of The Last Caretaker with FSR 4
  on an RX 9070 XT (2026-12-12). CX-PresentMon builds before named those frames "AMD FSR FG" or
  "Unknown" (Mafia: The Old Country and Resident Evil Requiem on 2026-10-31), which
  `PresentMonProcessList.IsGeneratedFrame` still counts as generated. DLSS frame generation and,
  on a GeForce, FSR frame generation stay `Application`: all 2.9 million frames of the 130 capture
  files of the RTX 5090 PC (2026-11-21). The hook counts the frames that reach the display (native
  Presents) and the frames the game renders, and publishes both about four times per second
  (`Local\CfxOsdHookFrameCountsV1_<pid>`, 80 bytes, `HookFrameCountsProbe`; OSD repo CLAUDE.md,
  "Frame generation factor"). `FrameGenerationFactorTracker` (pure) divides the differences of two
  publications about 2 s apart (at least 900 ms; publications are kept 10 s for a slow refresh).
  A rendered frame is the game's own Present to the runtime's swapchain where the hook counts it,
  else the call the game makes once per frame for its frame generation: a Streamline frame token
  for DLSS, the prepare dispatch for FSR, the frame constants for XeSS. A counter only counts for
  a span it ran through: one that started or stopped inside covers a part of the span and would
  yield too high a factor (hooks that arm, a context that is destroyed). The measurement ends
  when the telemetry reports frame generation as off and starts over after it; fewer than 8
  rendered frames, no publication for 1.5 s (the game presents nothing) and a factor below 0.75 or
  above 8.5 name nothing. The telemetry may not know the state: it learns it from a control call,
  and a game that switched XeSS-FG on before the hook attached never made one again. The hook then
  recognizes XeSS-FG and FSR frame generation from the same counters within about two seconds and
  reports them like a control call would, so the technology, status and version entries follow
  (OSD repo CLAUDE.md, "Frame generation recognized from the frame counts"). Until it does, and
  with a hook that does not, the measurement itself has to show generated frames (at least 1.5),
  and only the game's Present to the runtime or the FSR and XeSS calls count rendered frames,
  never Streamline frame tokens: a game asks for those without any frame generation, and a
  loading screen presents without asking. `UpscalingVersionText.FrameGenerationFactor` shows a whole
  factor within 6 % ("2x"), "1x" while frame generation is on but generates nothing (a visible
  cursor in Control Resonant), and one decimal in between ("2.5x": a dynamic factor, the seconds
  after a switch). The value needs regular calls: the measurement spans them, so the first value
  comes with the third refresh.
- **Vulkan games** never get the hook (`DXGI injection … suppressed (recent Vulkan presents)`), so
  until 2026-12-12 all five entries were empty or "N/A" there, also with frame generation on (Doom:
  The Dark Ages on an RX 9070 XT). The Vulkan layer now hosts the same observers (OSD repo
  CLAUDE.md, "Frame generation telemetry in the Vulkan layer"): once it activated for the target
  PID it patches the same exports of the FidelityFX Vulkan libraries (`amd_fidelityfx_loader_vk.dll`,
  which Doom imports, `amd_fidelityfx_vk.dll`, `amd_fidelityfx_framegeneration_vk.dll`,
  `amd_fidelityfx_upscaler_vk.dll`), of `sl.interposer.dll` and the Vulkan evaluation exports of the
  DLSS and XeSS upscaler libraries (`NVSDK_NGX_VULKAN_EvaluateFeature`, `xessVKExecute`), and counts
  every `vkQueuePresentKHR` as a displayed frame: the presenter of a frame generation presents the
  generated frames through the same call. It publishes the hook's three blocks under names of its
  own (`Local\CfxOsdVkFrameCountsV1_<pid>`, `…VkFidelityFxV1…`, `…VkUpscalerUseV1…`; a process may
  hold the hook too, and each host counts for itself) and, having no status block, the state in
  `Local\CfxOsdVkFrameGenerationV1_<pid>` (`FrameGenerationStateProbe`, 48 bytes: the side channels'
  header, the GetTickCount64 of the publication as heartbeat, technology, activity, the armed
  providers, the revision). `FrameGenerationTelemetryReader` picks the telemetry of a process: the
  layer's while its state is at most 3 s old, else the hook's while its heartbeat is. The layer
  comes first because it only publishes in a game that presents through Vulkan, where it sees every
  displayed frame and the game's Vulkan libraries. `UpscalingTechnologyVersionService` reads the
  frame counts and versions of the host that reported the state (`ETelemetryHost`; the factor
  starts over when the host changes), `OverlayTelemetryService` the tile values of the technology
  and the status, and the layer's OSD substitutes those two in its classic rows as the hook's does.
  The layer must contain this change: games load the registered copies under
  `C:\Program Files\CapFrameX\vulkan` (and `vulkan\x86`), which have to be replaced and the game
  restarted; an older layer publishes none of the blocks and the entries stay "N/A". OsdDebug.json
  `"vkNoFgTelemetry"` (or `CFX_VK_NO_FG_TELEMETRY=1`) keeps the observers out of a game.
  PresentMon is not used: the Doom captures of the RX 9070 XT hold only `Application` frames, and
  nobody recorded whether frame generation was on.
- **Not covered:** FSR 1, 2 and 3.0 linked into the game, DirectSR, the DLSS
  preset, driver-side frame generation (AFMF, Smooth Motion: nothing is presented in the game's
  process) and the factor of Streamline 1.x titles on the generic route (no frame tokens). A hook
  from before this change has none of the three mappings, so the prebuilt hooks must contain them.

No game ran with it yet. Checked on the RTX 5090 of the development PC (2026-11-21): a probe ran DLSS
Super Resolution (2.2.10 to 310.9.16), Ray Reconstruction and XeSS 2.0.2 through their SDKs with the
hook's unit armed; each was seen with the right version, and a library that was loaded but not
evaluated was not. The real frame generation of CapFrameX.Test counted 241, 360 and 480 displayed
frames per 120 rendered ones for DLSS 2x, 3x and 4x, 207 per 103 for FSR and 186 per 93 for XeSS,
and on the generic route, read from another process as CapFrameX reads it, 240 per 60 in every
second for DLSS 4x.
**DLSS frame generation must not be hooked at its own library**: with `nvngx_dlssg.dll` patched every
evaluation failed (OSD repo CLAUDE.md, "Never patch `nvngx_dlssg.dll`"), which is why its version
still comes from the module scan. The PC has no Radeon: whether a context behind the driver's FSR 4
upgrade reports 4.x is unverified.

The Vulkan path was first checked without a game (2026-12-12, RX 9070 XT): the built layers (x64 and
x86) in the Vulkan test host, which loads a stand-in FidelityFX library while it presents and
prepares one frame per three presents: the layer armed its hooks at the load, reported FSR frame
generation as on, counted 3.00 displayed frames per prepared one and named the provider of the
dispatched context, and the host exited cleanly (OSD CTest `vulkan_frame_generation_telemetry`).
The hooks arm with MinHook on the three FidelityFX libraries of Doom: The Dark Ages, calls through
the armed exports reach them, and they list FSR 3.1.6 for the upscaler and the frame generation
(file versions 4.1.2 and 4.0.2).
CapFrameX.Test's `tools\verify-osd-vulkan-frame-generation.ps1` runs the whole chain with the classes
of this repository: its Vulkan application calls stand-ins for FidelityFX, Streamline and the DLSS
and XeSS upscalers the way a game does, the staged layer observes them, and a harness that
references `CapFrameX.OSD.Integration` (`InternalsVisibleTo` `CapFrameX.VulkanFrameGenerationHarness`)
reads `FrameGenerationTelemetryReader` and `UpscalingTechnologyVersionService` every half second, as
the overlay refresh does. 21 cases per architecture passed on x64 and x86 (2026-12-13): FSR at 2x,
3x and 4x, recognized from the frame counters after a switch the layer could not see, a library
that loads late, one that is loaded and never called, the game switching on and off, DLSS through
Streamline, every upscaler, and the kill switch.

One game ran with it: Doom: The Dark Ages on the RX 9070 XT (2026-12-13, the installed layers
replaced with the build of OSD `c22c900`). `cfx_vklayer.log` of the run: the layer activated for
the game and logged `frame generation telemetry armed (vulkan layer)` 0.2 s later, with its hooks
on Streamline, FidelityFX and XeSS, whose libraries the game loads on a Radeon too. When the game
switched FSR frame generation on, `FSR-FG control ON accepted` followed, and the dispatched
contexts named provider 4.1.2 for the upscaler and 4.0.2 for the frame generation: the file
versions of the two libraries, not the 3.1.6 both list, which the entries had been expected to
read. The layer followed three more switches (off and on within 30 ms, off and on across a new
swapchain, off), every Vulkan verdict of CapFrameX was `Success`, and the maintainer saw the
frame generation recognized in the overlay. The run ended after seven minutes when the PC went
down hard (Kernel-Power 41 without a bugcheck code, no dump): every log stops mid-stream, the
game presented 180 frames per second up to the last line, and nothing in the logs names a cause,
so the layer is neither implicated nor cleared and the run has to be repeated. The maintainer
tested the layer's telemetry again before the 1.9.3 release and reported no errors (2026-12-15; the
runs are not recorded here). Unverified: the
factor in a game, that is whether every present of a frame generation passes the layer (the
stand-in application presents every frame itself, from one thread; in Doom the layer saw 120 to
136 presents per second with the frame generation on, and the rendered frames are in no log); a
real DLSS frame generation in a Vulkan game (a GeForce was not at hand) and its version; the
Vulkan evaluation exports of the real DLSS and XeSS libraries under an evaluation (the Direct3D
exports of the same libraries tolerate the patch, and the XeSS hooks armed in Doom, where FSR
upscaled); PresentMon's `FrameType` in a Vulkan game.

Tests: `HookFidelityFxVersionProbeTest`, `HookUpscalerUseProbeTest`,
`HookFrameCountsProbeTest`, `FrameGenerationFactorTrackerTest`, `UpscalingVersionTextTest`,
`FrameGenerationRuntimeModulesTest`, `UpscalingVersionEntryTest`, `FrameGenerationTelemetryTest`,
`UpscalingTechnologyVersionServiceTest`; native: `fidelityfx_provider_version`,
`upscaler_runtime_use`, `frame_generation_counts`, `frame_generation_telemetry`,
`vulkan_frame_generation_telemetry` (vk_layer); CapFrameX.Test:
`verify-osd-vulkan-frame-generation.ps1`.

### Online FPS metrics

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

### OLED pixel orbit

`OsdPixelOrbit` (`CapFrameX.Contracts/Configuration`) moves the CapFrameX renderers by one pixel per
interval along a serpentine walk over a (radius + 1)² square. Offsets are never negative, so the
configured margins stay the minimum distance to the screen edge. A design requests the orbit with a
top-level `pixelShift` object (`intervalSeconds` 10..3600, `radius` 1..32). The OSD editor
round-trips and edits it (Layout tab). `OverlayRuntimeDesign` reads it into `PixelShift` and removes
it from `TemplateJson`, so the renderers never see it. The global `OsdPixelOrbit*` options cover every
other design and the classic rows. The active design's request wins (`OverlayPixelOrbitResolver`).

Both placement paths add the offset on every OSD tick: `HookMetricsPublisher` for the hook and Vulkan
layer placement channel, `OsdOverlayBridge` for the hook-free window. Both publish only on change, so
a step is one move per interval, never an animation. Both read `Environment.TickCount64`, so they always
agree on the position. RTSS is not affected. The editor's import is a strict round trip: a Controls
build without this change rejects any design that contains `pixelShift`, so the prebuilt Controls DLL
must include it. Example design: `overlay-templates/OLED-Minimal.json`.

### Resolution-relative sizing

`IAppConfiguration.OsdScaleWithResolution` ("Scale with resolution", Overlay tab, default off) makes
the CapFrameX renderers keep a design's share of the screen: the native core builds the scene with
`OsdZoom` × target height / 1080 and scales the anchor margins by the same factor (whole percent,
0.5..3.0). Only the height counts; a wider aspect ratio just adds room beside the anchored panel. The
target is the game's back buffer for the in-game hook and the Vulkan layer, and the monitor for the
hook-free window. The hook and the layer receive the switch as metrics header bit5
(`HookMetricsChannel.FlagResolutionScale`, composed in `HookMetricsPublisher.BuildHeaderFlags`) and
measure the height themselves; `OsdOverlayBridge` passes `OsdHost.DesignReferenceHeight` through
`OsdHost.SetReferenceHeight`, which survives a renderer restart. The pixel orbit offset is part of
the margins, so its steps scale too. RTSS is not affected. Details: the OSD repo's CLAUDE.md.

### Full-width designs

A design with the top-level `"fullWidth": true` (`OsdDesignDocument.FullWidth`, the editor's Layout tab
"Span the full screen width", the MCP tile document's `fullWidth`) spans the target between the left
and right margin in every CapFrameX renderer: the native core arranges the scene at target width − 2 ×
margin and its canvases scale the x and the width of every tile by that over the design width, heights
and everything inside a tile keep their size (a chart gets longer, a right-aligned value moves with its
tile edge, a grid spreads its columns). Full width only stretches: a target narrower than the design at
the current zoom builds the whole design smaller, in whole percent, until it fits (at least 0.25 of its
own size), and stretches it by the rest. Until 2026-11-04 the tiles narrowed instead and cut off the
values that filled them: the Performance Strip at zoom 1.5 in a 1968 px wide window showed its current
frame rate without the first digit. Every anchor then places the panel at the left margin, so the
anchor only chooses the top or the bottom edge, unless the design names its own: `"edge": "top"` or
`"bottom"` (`OsdDesignDocument.Edge`, "Edge" below the full-width switch, MCP `edge`; "anchor", the
default, is not exported) wins over the anchored corner in every placement path (`Scene::placementAnchor`).
The orbit offsets stay distances from the edge the panel sits at. The target is the same as for
resolution-relative sizing, which still sets the zoom first; a new target width or margin (also a pixel
orbit step) rebuilds the scene. The renderers read both fields themselves, so CapFrameX passes them
through `TemplateJson` and needs no channel. The editor, its preview and the MCP render show the design
at its own width. RTSS is not affected. The prebuilt core, hooks, Vulkan layers and Controls must
contain this change: a Controls build without it rejects such designs, older renderers draw them at
their own width and the anchored corner. Example: the "Performance Strip" starter
(`overlay-templates/Performance-Strip.json`, catalog version 30, edge bottom), a frame time chart at the
left, average, 1% low and current FPS at the right and, across the whole width below them, the counted
frame rate (`framespersecond`), both charts with grid lines; authored at 1280 × scale 1.5 = 1920 px.
Catalog version 34 (2026-11-20) darkened both plots (`#000000CC` instead of `#00000059`) and drew their
outlines and grid lines in opaque white at 1.5 design units, two pixels at 1080p and 100 % (see "Counted
frame rates and grid lines"): the one-pixel lines were hard to see over bright scenes. It replaces
unmodified version-30 copies. Catalog version 35 (2026-11-21) took over the maintainer's own setup: both
charts draw their lines in green (`#00FF40FF`) and with a graph line width of their own, the frame times
1 and the counted frame rate 2 design units (1.5 and 3 px at 1080p). Copied from the saved profile, whose
values the editor had bound to this PC (`metric/OnlineAverage`, unit "FPS"), so they were mapped back to
the semantic keys `fps`, `fps1pctLow` and `fpsCurrent` with an empty unit. It replaces unmodified
version-30 and version-34 copies.
Its values carry the unit the binder adds ("FPS"), and a menu shows four-digit frame rates: more than
a tile may hold. Since 2026-11-06 a value wider than its tile shrinks with its unit until it fits, in
every design and every CapFrameX renderer, instead of being clipped (OSD repo CLAUDE.md, "Values wider
than their tile"); before, the strip read "|49.2 FPS" in Crysis Remastered.
Tests: OSD `design_test` (`fullWidthTests`, `countedFramerateTests`, `metricFitTests`), `PerformanceStripSpansTheScreenWidth`,
`FullWidthIsADocumentFieldTheRendererReads`.

### Counted frame rates and grid lines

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
"Full-width designs"). The prebuilt core, hooks, layers and Controls must contain this change: a
Controls build without it rejects designs that set it, older renderers draw one-pixel lines. Tests: OSD
`design_test` (`chartDataLineWidthTests`), the editor demo's `--verify`,
`AChartLineWidthIsATileFieldTheRendererDraws`, `EmptyChartWidthFieldsShowTheOnePixelTheRendererDraws`.

### Overlay fonts

Two sources, RTSS untouched. A tile design carries one font: the design font
(`OsdDesignDocument.FontFamily`, the editor's Style tab, `fontFamily` in the MCP tile document).
Text tiles have no font of their own; `Validate` rejects a `family` on them (`Editor_TileFontRemoved`),
only an icon names its glyph font. `FromJson` reads designs whose tiles drew fonts of their own as
saved and then gives the design the font most text tiles drew (a tie keeps the design font,
`UnifyTileFonts`); the GREENLINE, ICELINE and Turquoise Reference starters were regenerated so
(catalog version 22).
The classic layout takes `IAppConfiguration.OsdFontFamily` ("Overlay font", Overlay tab, default
Segoe UI, MCP `fontFamily` option); it never overrides a design. `OsdOverlayBridge` forwards it
through `OsdHost.SetFontFamily` (retained across renderer restarts); `HookMetricsPublisher` hands it
to `HookMetricsChannel.Publish`, which sets header bit6 (`FlagFontFamily`) and writes the name as
UTF-8 into the 128-byte field at `OffFontFamily` (0x18000), behind the records, so the version stays
5 and older hooks ignore it. `TruncateUtf8` keeps the name on a character boundary. The prebuilt
Controls must contain this change: a Controls build without it rejects designs whose theme font is
not Segoe UI. Details: the OSD repo's CLAUDE.md.

Every CapFrameX renderer and preview draws text with DirectWrite's natural rendering mode (the
native core's `TextRendering.h`, set in `Renderer::begin()`): outlines stay on the pixel grid
vertically. DirectWrite's own choice for grayscale text antialiased in both directions, which blurred
the horizontal strokes of small text (REDLINE's 7 px captions at design scale 0.65 and zoom 110 %);
edges are about 25 % sharper and text widths are unchanged. OsdDebug.json `"textRendering":
"symmetric"` restores the former look for A/B runs. The prebuilt core, hooks and Vulkan layers must
contain this change (2026-11-13); older ones draw as before. Details: the OSD repo's CLAUDE.md,
"Text rendering".

### Classic rows: RTSS parity

Issues 501 and 478 (2026-12): a row profile made for RTSS looks the same in the CapFrameX renderers.
The drawing is native (OSD repo CLAUDE.md, "Classic rows: RTSS parity (2026-12)"); CapFrameX adds the
settings and passes them on.

- **An empty group name shows no label**, as in RTSS, nor does one of spaces, which still merges its
  entries into one row while entries with an empty name keep rows of their own. Before, the core put the entry's description
  there. A panel whose rows all lack a label starts the values at its inner edge; mixed rows keep the
  shared value column. Nothing changes in CapFrameX: the group reaches the core empty. This also holds
  for the classic-row blocks of designs (the Hybrid starters) and the designer preview, because it is
  what the row profile means, not its style.
- **A graph without its row**: "OSD" unchecked and "Graph" checked, as RTSS shows it
  (`OverlayService.SelectRtssEntries`: `ShowOnOverlay || ShowGraph`). `OverlayEntryAdapter.IsGraphOnly`
  (enabled, `ShowGraph` and `ShowGraphIsEnabled`, so a graph saved for an entry that cannot draw one
  leaves nothing) passes it as `OsdEntry.GraphOnly`, the native `show_graph` 2; the hook channel writes
  `RShowGraph` 2. `OsdOverlayBridge.GetFrameFeedRequirements` subscribes to frames for it. Like the
  empty group, it reaches design blocks and the designer preview (`OverlayClassicPreviewFeed`).
- **Small unit, per entry** (`IOverlayEntry.UnitSuperscript`, "Small unit" in the Format options card
  of Overlay items; MCP `cfx_set_overlay_entry` `unitSuperscript`): checked, the CapFrameX renderers
  draw the unit at half the value size and raised; unchecked, at the value size on the baseline. New
  entries and profiles saved without the field read unchecked, so each renderer keeps the look it had:
  RTSS always draws the unit at half the value size (its size tag, as before), the CapFrameX renderers
  at the value size unless it is checked. The hook-free window takes it through `OsdEntry.UnitRaised`,
  the hook and the layer through the unit-style array below. It belongs
  to the value's format, so "Apply to multiple entries" → Format copies it (`CopyValueFormat`,
  `CopyFormatting`); the group-only `SetFormatForAllGroups` does not. In the CapFrameX renderers the
  top of a raised unit's capitals meets the top of the digits, and every unit of a column starts after
  the same gap: a whole space while the column has a baseline unit, as in 1.9.3, half of one when all
  its units are raised (OSD repo CLAUDE.md).
  "Small units" in the OSD options (`OverlayViewModel.SmallUnits`) shows and sets the choice of every
  entry of the profile at once: indeterminate while they differ, and a click then checks all. It stores
  nothing of its own; the profile is saved as after any other edit.
- **Graphs without a frame** (OSD options, `OsdFramelessGraphs`, default off; MCP `framelessGraphs`): the
  classic graphs lose background, border and inner margin, so they start and end where the rows do; the
  captions stay. It travels as bit3 (8) of the text style's flags, which cores and hooks from before ignore.
- **Bold text and the text outline** (Overlay tab, OSD options, below "Overlay font"; MCP
  `cfx_set_osd_options` `boldText`, `textOutline`, `textOutlineColor`, `textOutlineWidth`):
  `OsdBoldText` (default off; every text bold, the columns measured with it), `OsdTextOutline` (default
  off), `OsdTextOutlineColor` (`AARRGGBB` without '#', default `FF000000`; the UI picker shows only 8
  digits, so MCP stores 6 as `FF` + `RRGGBB`) and `OsdTextOutlineWidth` (physical pixels, default 1,
  limited to 1..2 where it is used, never zoomed). `ClassicTextStyle.From` turns them into the native
  `OsdTextStyle`; an invalid color is opaque black. The outline is always opaque, whatever alpha the
  setting holds: a translucent outline costs the core one Direct2D layer per text and frame, in the
  game too, and RTSS's outline is opaque. The text's own alpha still fades it. Without the outline
  nothing extra is drawn. At width 2 a raised unit is outlined 1 px wide: 2 px on half-size text blurs
  it into a blob (the core does it; the setting is unchanged). Bold and the outline apply to the
  classic layout of the CapFrameX renderers only; a design keeps its own style, as with the overlay
  font, and RTSS uses its own settings.

The hook-free window takes the style through `OsdHost.SetTextStyle` at start and whenever one of the
four settings changes (`ClassicTextStyle.SettingKeys`; retained across renderer restarts), and the entries
through `cfx_osd_update_entries_v3`, falling back to v2 (units on the baseline) on a core without it. The
hook and the Vulkan layer take both with every publication: `HookMetricsChannel.Publish` sets header bit7
(`FlagTextStyle`, 128) and writes 16 bytes at `OffTextStyle` (0x18080, behind the font field): `u32 flags`
(bit0 bold, bit1 outline, bit2 `TextStyleUnitStyles`: the array follows, bit3 graphs without a frame), `u32 outlineRgba`,
`i32 outlinePx`, `u32 0`, then 256 bytes at `OffUnitStyles` (0x18090), one per record index with bit0 =
raised, inside the same sequence window. The version stays 5.

Compatibility: a hook, layer or core from before this change ignores bit7 and reads `show_graph` 2 as
1, so a graph-only entry shows its row again, units stay on the baseline at the value size without
outline or bold, and an empty group still shows the description. A CapFrameX from before with a new
core never sends 2, bit7 or v3 entries, so its units stay on the baseline, but an empty group has no
label. In an installation both ship together; the mix occurs with hooks still resident in a running
game. The Vulkan layer changed in the release whose layer is version 3 (see "Vulkan titles"), so
shipped in 1.9.4 it needs no further raise of `implementation_version`; a later release raises it. The
installed layers must be replaced before a Vulkan game shows the style.

The pull request carries the prebuilt DLLs of `external/CapFrameX.OSD-prebuilt` built from the OSD
branch by its README's process (unsigned development binaries, recorded there with the OSD commit and
hashes), so CapFrameX builds without the private repo; Dev signs them at the release. Tests:
`ClassicTextStyleTest`, `OverlayTextStyleTest`, `OverlayUnitSuperscriptTest`, `OverlayEntryAdapterTest`
(`ToOsdEntries_Graph*`, `ToOsdEntries_PassesTheUnitStyleOfTheEntry`), `OsdOverlayBridgeGraphFeedTest`,
`OverlayClassicPreviewFeedTest` (`PreviewKeepsAGraphOnlyEntryGraphOnly`), `HookMetricsChannelTest`
(`Publish_TextStyle_*`, `Publish_UnitStyles_*`, `Publish_GraphOnlyEntry_*`), `HookMetricsPublisherTest`
(`EveryTickPublishesTheClassicTextStyleOfTheSettings`), `OverlayViewModelTextStyleTest`,
`OsdOptionsToolsTest` (`SetOsdOptions_*TextOutline*`, `*TextStyle*`, `SetOverlayEntry_UnitSuperscript*`).

### Tile styles

Every tile owns its colors; the design shares only `TileOpacity` and the font (the editor's Style
tab). `OsdTileStyle` (OSD Controls) is the one catalog: `PartsOf(tile)` lists the colors a tile
draws as it is set up (a bar: fill, label, value, track; a chart without its badge: line, captions,
area, outline; ...), `Resolve` the color the renderer draws for an unset one (the document's
`Accent`/`TileColor`/`TextColor` are only these defaults and no longer editable), `Set` changes one
color (a group's title keeps its color when the bars change), `CopyToSameKind` and `Reset` back
the Tile style buttons. The inspector's rows (`OsdTileStyleRow`, `TileStyle[field]`) are fixed XAML
rows bound to the catalog, so `DesignTextBindings` sees their text boxes.

Unset colors stay off the scene, so every saved design exports byte for byte as before; the native
widgets gained the keys they need (bar/gauge `labelColor`, `valueColor`, gauge `trackColor`, chart
`labelColor`, `valueColor`, `backgroundColor`, `borderColor`, heatmap `labelColor`), which older
hooks ignore. Designs saved before tile styles may hold label, value and unit colors on kinds that
never drew them (the hardware templates carry them on charts and groups): `MarkUndrawnColors`
reads per tile from the saved scene which colors were drawn, the others stay in the metadata and
off the scene until set (`OsdTileStyle.DrawnColor`), and the MCP tile document leaves them out.
`TileOpacity` (0..1, `editor.tileOpacity`, omitted at 1) scales the alpha of every tile background
at export (`DrawnBackground`); transparent tiles stay transparent. Tests: `OverlayTileStyleTest`.

### Bar tiles and container resizing

A bar tile is horizontal unless `OsdDesignTile.Orientation` is `"vertical"` (the inspector's Bar
section, MCP `orientation`). A horizontal bar draws its caption line over a track of `Thickness` px
(null: 8; the field a gauge uses for its arc, so a change of kind drops it, and `Orientation` too);
a thicker track makes the tile grow until both fit (`EnsureBarFits`). A vertical bar exports the
renderer's `orientation: vertical`, which spans the tile's width less a 2 px inset; its `height`
is the track, which fills the frame between the value above and the label below, one caption line
each (`VerticalBarCaption`, 12 × 1.3 + 4), and is `Height` in a grid. Unlike other top-level
tiles (64 px) it may be 8 px plus padding wide. Switching the direction turns a canvas frame
(`SetBarOrientation`). The renderer drew vertical bars for groups before, so only the Controls
changed: unchanged bars export byte for byte as before, older renderers draw the new fields, and a
Controls build without them rejects designs that use them, so the prebuilt Controls must contain them.

Resizing a container scales its contents by default, and then evenly: the canvas inside its padding
keeps its proportions, so a handle or a typed width or height takes the other side along (the
gesture in `UpdateResize`, a typed side in `OsdEditorState.ResizeContainerTile`). Before 2026-11-13 a
handle scaled one axis and the text by the smaller factor (`ScaleChild`, `min(sx, sy)`): a narrower
container shrank a metric's text, a wider one did not grow it, and narrower-then-wider left it small.
With "Scale contents when resizing" off (`OsdEditorState.ScaleContainerContents`, not saved) only the
frame changes
(`ResizeContainer(…, scaleChildren: false)`): a drag stops at the far edges of the contents, a typed
size that would cut off a child is refused (`Editor_186`). "Trim to contents" (`TrimContainer`)
shrinks the frame to the children's bounding box plus the padding on every side and moves it, so the
children keep their place on the screen. Tests: `OverlayBarAndContainerEditingTest`, which also
checks the renderer's pixels of both bar directions.

### Several selected tiles, containers from a selection, merged profiles

Ctrl+click in the preview or the layer list adds a tile of the level being edited to the selection or
takes it out (`OsdEditorState.ToggleSelection`; `SelectedTiles` in layer order, the public
`OsdEditorControl.SelectedElements`). `SelectedTile` stays the one tile the inspector edits, the tile
added last: every other selected tile shows a dashed outline in the preview and a mark in the layer
list, the resize handles hide, and a card over the inspector names the count. Selecting a tile the
plain way, Escape, another level and every edit that selects its result leave one tile selected. A
press with Ctrl still arms the drag, so Ctrl + drag duplicates as before; a copy dropped onto its
original's frame is refused, as a move always was (a Ctrl+click that moved the pointer a few pixels
would leave one behind). What works on all selected tiles: "Place into container" and Remove (the
Delete key), which keeps one tile in the design. Duplicate, the layer order and a drag take the one
tile.

"Place into container" (the Tiles tab and the selection card; `PlaceSelectionIntoContainer`,
`OsdDesignDocument.GroupIntoContainer`) puts the selected tiles, one is enough, into a new container
that is exactly their bounding box, transparent and without padding, so nothing moves or looks
different (the renderer's pixels are compared). The container takes the layer of the topmost tile, a
flow design becomes a canvas first, locked tiles and a row block that follows its rows stay out, and
a refused placement (four nested levels) restores the design and the selection.

"Merge…" in the profile toolbar (`OverlayDesignerControl.MergeProfileAsync`,
`OverlayDesignMergeDialog`) adds top-level tiles of another saved profile to the design being edited:
all of them merges two profiles, a container alone takes that container. `OsdEditorControl.MergeDesign`
runs it as one undoable edit that nothing saves, and selects the added tiles, ready for "Place into
container". `OsdDesignDocument.Merge` places copies below the design's tiles (after the gap, from the
left edge, in their arrangement) and grows the canvas. Sizes stay in design units, so the target's
scale applies, as do its font, corner radius and tile opacity: none of them has a per-tile value, and
scaling tiles would clip the texts whose size the theme sets. What a tile left to its design's
defaults becomes its own where the target's default differs (`AdoptDefaults`: every color the tile
draws, a value line's accent, the padding; the column span is clamped), so a merged tile is drawn pixel
for pixel as in its profile. A row block of the target that follows its rows moves below the added
tiles, because it has to stay the lowest tile of its columns. Roles and semantic keys of a starter
nobody opened bind to this PC's sources first, a flow design is laid out with the renderer's
measurements, and a merge the design cannot hold (64 tiles, 4096 px) is refused with its reason.

"Fit canvas to content" sits below both sizes of the canvas, the height and the width, not between
them, and fits both as one edit (`OnFitCanvas`): the height to the lowest tile plus two grid cells, as
before, and the width to the rightmost tile. The width lands on the next grid line, is at least 220
and never grows (a 523 px canvas whose tiles end there stays 523); tiles keep their places, so empty
space left of or above them stays. A full-width design then stretches by the screen width over the
fitted width. The prebuilt Controls must contain these changes: `CapFrameX.View`
calls `MergeDesign`, `SelectedElements` and `OsdLocalization.ValueLabel`. Tests:
`OverlaySelectionAndMergeTest`, `OverlayDesignerProfileHostTest` (`TheMergeDialog…`, `MergingAProfile…`,
`AMergeTheDesignCannotHold…`).

### Snapping and alignment guides

Until 2026-12-05 a dragged tile snapped to the grid only, so tiles whose edges are on no grid line had
to be aligned by typing coordinates (a user's report on X the same day). A moved tile now snaps to the
other tiles of its level before the grid rounds it (`OsdTileSnapping`, OSD Controls, pure): with its
edges to their edges, with its centre to their centres, to the edges and the centre of the canvas, at
the design's gap beside a neighbour of its row or column, and at the distance two neighbours already
keep (continued behind them or centred between them). A resized tile snaps with the moved edge and to
the width or height of another tile. The nearest match within 6 preview pixels wins, at any zoom of
the preview; an axis the pointer did not move on keeps its coordinate, and a match that would leave
the canvas does not count. Lines over the preview show what the tile aligns with (`OsdSnapGuideLayer`,
`Guides`): a dashed line from the first to the last tile on it, and a mark with end ticks for every
distance or size that equals another. The drop lands where the outline was, because the outline and
the drop ask the same method (`SnappedCanvasCandidate`).

"Snap to tiles" on the Layout tab (on by default) switches it off for the editor session; it is not
saved in the design, unlike "Snap to grid", so no design changes and the MCP tile document does not
know it. Alt held during a drag or resize places freely by the grid. The original of a copy
(Ctrl + drag) is a target, so a copy lines up with it; a moved tile is not its own. The arrow keys
move the selected tiles of a canvas by one design unit, with Shift by one grid cell, while the preview
has the keyboard focus, and a series of presses is one undo step. The prebuilt Controls must contain
this change. Tests: `OverlayTileSnappingTest`; OSD: the editor demo's `--verify`
(`SnappingVerification`), whose older gesture checks pass with the magnet on.

### Group readings and member labels

A group tile keeps the readings it was bound to. The group of a design made for another CPU (the
P-cores of the Panther Lake starter on a Raptor Lake PC, the same report) showed its members as
unavailable, Refresh found nothing to add, and only the design file or MCP could change it; the
members' labels ("P C1 T1") could not be renamed in the editor either. The inspector's "Choose
members" now has both:

- **Readings of this PC.** A picker of every source group of this PC and of each core type of a group
  that has several ("… · P cores"). Choosing one replaces the members
  (`OsdDesignDocument.ReplaceGroupReadings`): the key takes the core type (`device|family|unit|P`), so
  a later Refresh adds that type only; display, colors and width stay. Numbered members stay numbered
  (1 … n), others get the labels of a new group. A bar group with a bar width keeps its rows while its
  cells stay wide enough for their captions and wraps into more rows otherwise (sixteen P-core threads
  in the 120 px tile of four: four rows of four), and the tile grows and moves the tiles below it. A
  refused change leaves the design as it was. Refresh on such a group says where the picker is.
- **Member labels.** The pencil beside a member selects it for the one label field below the list,
  which names the reading it renames; "Number 1, 2, 3 …" labels the shown members in the order the
  group shows them, "Default labels" gives every member the short name of its reading again. The label
  field is a draft like every text of the inspector and follows its member through an undo.

The Panther Lake starter itself stays bound to its CPU; the FUSION and BLUELINE starters bind any CPU
of their family through roles. The prebuilt Controls must contain this change. Tests:
`OverlayGroupReadingsTest`; OSD: the editor demo's `--verify` (`SnappingVerification`).

### Heatmap tiles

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

### Run history tiles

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

### Capture Session starter

"Capture Session" (`overlay-templates/Capture-Session.json`, catalog version 36, listed after the
Performance Strip) is the metric-heavy design for benchmark sessions around the run history tile: a
column of dark cards (`#0A101AE6`, outlined in the brand blue at 35 %), 360 × 680 design units at
scale 1, in Bahnschrift. From the top: a header in the brand blue `#0271F9` with the CapFrameX banner
(`OsdLogoPresets`) and "CAPTURE SESSION"; the capture status and timer, the game and graphics API, and
cells for present mode, frame generation factor and upscaler version (the last two need the in-game
renderer and read "N/A" elsewhere); the current frame rate large in the first column and the current
frame time in the same size from the second column on, so both share their captions and baseline
(a smaller frame time sat higher; it spans the third column too, so "16.67 ms" keeps its size), and a
wider gap below them (first a small right-aligned frame time in the top right corner, which looked
lost), then average, 1% and 0.1% low,
P1, P0.2 and the average frame time; GPU and CPU busy time, PC latency,
animation error, stuttering and GPU busy deviation; a frame pacing chart with the stutter threshold
(× 2.5) over labelled grid lines; last the run history, which reserves three runs, the default of
`SelectedHistoryRuns`. Every cell is a metric with its caption on top (10 units, `#8EA2BD`) over its
white value; the frame rate statistics keep their empty unit through `valueScale` 1 when the binder
adopts the source's "FPS". It binds semantic keys only. The file was generated through the editor's
model (`OsdDesignDocument`), so it is stored as the editor saves it; change it in the designer. Its
frames leave room below every text: at 100 and 110 % zoom the session cells, 32 units high at first,
cut one pixel row off the descender of "Composed: Flip"; they are 36 high now.

The design made a gap visible: `OverlayService.SetCaptureTimerValue` keeps the classic entry's text
with its unit ("12 s"), which RTSS shows as it is, and `OverlayTelemetryService` read no number from it,
so a tile bound to `captureTimer` never showed a value. It now drops the source's unit before it reads
a classic number: the tile shows the seconds of a capture, the countdown before a delayed one ("-3 s")
and "0 s" between captures. Tests: `CaptureSessionShowsTheCaptureItsMetricsAndTheRunHistory`,
`CaptureSessionTilesDoNotCutOffTheirTexts` (renders it at 100, 110 and 150 % with and without more
room below every text), `TheCaptureTimerReadsTheSecondsOfTheTextTheOverlayServiceWrites`.

### Multi-line charts and stutter thresholds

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

### Generic hardware starters

APEX 3D, REDLINE and the FUSION starters (ARL, RPL, Ryzen) fit a CPU and GPU family, not one model:
they name the installed hardware with `gpuNameShort`/`cpuNameShort`, show no model-specific graphics
(`Resources/OverlayGraphics/SOURCES.md`) and bind every sensor portably. FUSION's P-CORES and E-CORES
tiles are roles of one core type, `role:cpu-loads|P` and `|E`. The runtime binder
(`OverlayRuntimeSourceBinder`) and the editor (`OsdDesignDocument.BindPresetSources`, which binds an
unmodified starter when the designer opens it) filter the family alike; keep them in sync, the parity
tests compare both. The editor keeps the type in the bound key (`device|family|unit|P`), so refreshing
the members adds that type only. The FUSION bar tiles fix the bar height but not the width (32 columns),
so their bars spread over the whole tile whatever the core count. Max clocks per core type come from `cpuPCoreClock`/`cpuECoreClock`
(sensors `CPU P Max`/`CPU E Max`). The former model-specific presets were renamed but keep their
profile IDs (`idPresetId`); `PreviousNames` lets an upgrade replace an unmodified copy under its old
name, unless another profile already has the new one. The prebuilt Controls must contain the
core-type roles: without them the designer leaves FUSION's P/E tiles unbound (the overlay binds them).

### Anime starters

CHERRY BLOSSOM, NEON NIGHT and LUNAR (`overlay-templates/Anime-*.json`, catalog version 24) embed
original artwork from `scripts/New-AnimeOverlayArt.py`: a banner and a character image whose head rises
above it (provenance: `Resources/OverlayGraphics/SOURCES.md`). The channel name is a text tile with the
placeholder `@channel_name`. Labels use CxLang's source spelling (`Framerate`, `1% Low`, `Frametime`,
`GPU Load`, ...), never hand-written translations; tile labels keep their text and do not follow the
overlay language. A design saved through the editor or MCP is bound to the PC (`sensor:`/`metric/`
keys): map them back to semantic keys before shipping it as a starter.

### DUOLINE starters

Five starters (`overlay-templates/DUOLINE-*.json`, catalog version 25) share one vertical layout in the
colors of a GPU and CPU vendor: Radeon + Ryzen, GeForce RTX + Ryzen, Radeon + Intel Core, GeForce RTX +
Intel Core, Arc + Intel Core. Each device has a block under a header bar in its vendor's color that names
the installed model (`gpuNameShort`/`cpuNameShort`), the GPU above the CPU, with usage, temperature,
clock, power and VRAM/RAM (label left, value right). Below them sit the frame time graph, the current
FPS and the frame time. Both header names carry the dark color as their value color, and the design's
text color is dark too: until 2026-11-21 the native metric drew every text reading in the theme's
subtext (the design's text color) and ignored its value color. The files are stored as the editor saves them;
`DuolineStarterShowsTheGpuAboveTheCpuInTheColorsOfTheirVendors` checks layout and colors.

### AQUALINE starter

"AQUALINE - GeForce RTX" (`overlay-templates/AQUALINE-GeForce-RTX.json`, catalog version 32) was rebuilt from a
picture of an overlay the owner supplied on 2026-11-15; its origin is not recorded. A design adapted
from another author's work needs a description and a credit like GREENLINE's (`About` in
`OverlayDesignStarterCatalog`). Three outlined cards stand below each other: the frame rate (the
current FPS large over "FPS", 1% low and average beside it, the frame time above its graph), then the
GPU and the CPU, each with an icon, the installed model (`gpuNameShort`/`cpuNameShort`), usage,
temperature and power over clock and memory in GB. It binds semantic keys only. Captions are text
tiles, not the labels of the metrics: the renderer draws a text tile semibold like a value, a metric's
label in the regular weight. The lines between the readings are image tiles, an 8 x 1 px PNG with one
opaque column stretched to its frame, because a tile cannot be narrower than 8 px. The frame rate and
the CPU carry Segoe MDL2 Assets glyphs; the speedometer (`EC4A`) is not in the editor's icon list, which
keeps a glyph it does not know. The GPU card shows NVIDIA's eye as in the picture, so the design suits
GeForce cards although it binds on any GPU: an image tile with a PNG of
`Resources/OverlayGraphics/NVIDIA/NVIDIA-Eye.svg`, the eye mark of our `NVIDIA.svg`, in the design's cyan
(provenance: `SOURCES.md`). An image tile has no tint, so another accent color needs another PNG. The
picture raises the units beside the values and shades the cards from top to bottom;
the renderer centres a unit beside its value and fills a tile with one color. Sizes and positions
follow the picture at 0.597 design units per pixel, within about one unit. A canvas tile draws its text
from its top and clips at its frame, and a value's baseline sits about 1.03 x its font size below that
top. The large frame rate first stood in a frame as high as its font: the game showed its digits cut off
at the bottom (2026-11-15, 110 % zoom), and the names lost their descenders. Every value now keeps at
least 4 units below its baseline, a name 7; catalog version 33 replaces unmodified version-32 copies.
Tests:
`AqualineStarterShowsTheFrameRateTheGpuAndTheCpuOnOutlinedCards`, and
`AqualineTilesDoNotCutOffTheirTexts`, which renders the design with and without more room below every
text and compares the pixels.

### BLACKWELL THERMALS starters

Four starters show the temperatures of an RTX 50 card on a drawing of its board: one reading on each
GDDR7 module, hot spot and core temperature on the die, then the hottest module (`vramTemp`), the
hottest minus the coolest (`vramTempSpread`), board power and fan. Each fits one board layout:

- `Blackwell-Thermals-RTX-5090.json` (catalog version 27): the RTX 5090 Founders Edition (GB202,
  16 modules: four above the package, five on each side, two below; from a labelled photo of the
  board). Pin 1 at the top left, partitions A to H counter-clockwise from the bottom right.
- `Blackwell-Thermals-RTX-5080.json`, "RTX 5080 & 5070 Ti" (catalog version 28): an MSI Gaming Trio
  board (GB203, 8 modules: two above, four on the right, two below, the power stages on the left).
- `Blackwell-Thermals-RTX-5070.json` (catalog version 28): an ASUS TUF board (GB205, 6 modules) with
  the same layout; the two places above the package stay empty.
- `Blackwell-Thermals-RTX-5060.json`, "RTX 5060 & 5060 Ti 8 GB" (catalog version 28): an ASUS PRIME
  board (GB206, 4 modules: two above, two on the right, the power stages on the left).

Every module carries NVIDIA's name: its memory partition, counter-clockwise from the corner opposite the
gold pin-1 mark of the package, and module 0 or 1 (on the 5090, module 1 of each partition comes first
counter-clockwise; the other boards follow the same rule). The GB203 and GB205 boards turn the package
by 90 degrees to the right (the die marking runs top to bottom), so pin 1 sits at the top right and
partition A at the bottom left. The GB205's six modules then leave partition D empty, the places above
the package, which the ASUS board leaves unpopulated; with the package unturned the empty places would be
below it. The GB206 board keeps the package upright like the 5090: A on the right, B above. Only the
5090's letters come from a labelled photo; the others are derived this way. The PawnIO module
(`ioctl_read_memory_temperatures` in `Nvidia.p`) reports register group p, module m as `GPU Memory
Temperature #(2p + m + 1)`, so `vramChipTemp1` is A0, `vramChipTemp2` A1, and so on (an RTX 5070 reported
#1 to #6). That group p is partition p follows NVIDIA's numbering and was not verified on a board. With
topology bit `0x00400000` (clear on the RTX 5090) the module reads two values per module place, as
`#(4p + 2m + s + 1)`; presumably a clamshell card such as the 16 GB RTX 5060 Ti (four more modules on
the back), which no log has shown yet, so it has no starter and the 8 GB one would misplace its values.
A starter on another card leaves the places it does not have empty and shows its readings at the places
of its own board. The boards are rendered by `scripts/New-BlackwellBoardArt.py` (`gb202`, `gb203`,
`gb205`, `gb206`), whose chip and die geometry the tiles repeat; it uses flat fills only, because Edge
dithers gradients and the noise tripled the PNG. LHM scans the per-module readings (`NvidiaThermal`, up
to 48) only while one of them or the spread is in use. `GPU Memory Temperature Spread` (LHM, NVIDIA
only, `NvidiaThermal.GetMemoryTemperatureSpread`) comes from the same read, is null below two modules
and moves in 2 K steps like the modules: a module with poor thermal pad contact stays above the others
whatever the load. `OverlaySemanticKeys` maps `gpuHotSpot`, `vramTemp` (NVIDIA "GPU Memory Junction",
AMD and Intel "GPU Memory"), `vramTempSpread` and `vramChipTemp1`..`48`. Tests:
`BlackwellThermalsShowsEveryMemoryModuleAroundTheGpuOnItsBoard`,
`GpuThermalsHaveRolesOfTheirOwnUpToEveryMemoryModule`, `NvidiaThermalTest`.

### BLUELINE starters

"BLUELINE - Core Ultra X9", "X7" and "X5" (`overlay-templates/BLUELINE-Core-Ultra-X9.json`, `-X7`, `-X5`;
catalog version 37, listed in this order) are one design for the Core Ultra Series 4 desktop CPUs (Nova
Lake) and differ only in the badge at their top left and in their name. The design was made before the
launch, from the leaked configurations: up to 8 P- (Coyote Cove), 16 E- (Arctic Wolf) and 4 LP-E cores on
one compute tile (6+12+4 and 4+8+4 below it), 16+32+4 on the dual compute tile flagship, no
Hyper-Threading. It binds semantic keys and roles only: the badge shows a tier, the header beside it the
installed CPU (`cpuNameShort`), the GPU bar the installed GPU (`gpuNameShort`).

The badge is an image tile of 160 x 180 design units with a 320 x 360 PNG of
`Resources/OverlayGraphics/Intel/Intel-Core-Ultra-X9-Series-4.svg` (`-X7`, `-X5`; `SOURCES.md`). An image
tile draws its picture square, so the picture itself carries the rounded corners of the tiles (radius 12,
24 px in the PNG); the tile adds a thin outline. Beside it, down to its lower edge, stand the "NOVA LAKE"
header and the current frame rate, its 1% low and the frame time. The badge sets the colors, all measured
in it: the blue of its upper pattern rows (`#3244E3`; their mean `#1226B0` fills the header) is the accent
and the P-cores, the violet of its lower rows (`#9A41D4`; mean `#522D9A`, the GPU bar) the E-cores and the
stutter threshold, the pale blue of "Series 4" (`#AAE0FE`) the LP-E cores and, at 70 %, the captions, the
lettering's white (`#F2FDFF`) the values and its light blue (`#B7EEFF`) the frame time line. The tiles are
a near-black navy (`#04061E`). Derived, not pixels of the badge: the title of the P-cores (`#777AFF`, the
color of the glow gradient behind the lettering) and the tints of the clock values.

"BLUELINE - Core 9", "Core 7" and "Core 5" (`overlay-templates/BLUELINE-Core-9.json`, `-7`, `-5`; catalog
version 37, listed after the X designs) are the same design, tile for tile, around the badges of the Core
9, 7 and 5 of Series 4 (`Intel-Core-9-Series-4.svg`, `-7-`, `-5-`) and in their colors. The light blue of
the brightest rectangles at the badge's upper left (`#3ABDF3`) is the accent and the P-cores, the lavender
the numerals end in (`#D0B7FE`) the E-cores, the stutter threshold and the captions of the GPU bar, the
near-white "Series 4" begins with (`#EFFDFE`) the LP-E cores and the values, the pale blue it ends in
(`#ABDEFD`), at 70 %, the captions, the middle of the numerals (`#BDF0FF`) the frame time line. The mean of
the rectangles at the lower left (`#0A7ACC`) fills the header, the background's darkest blue (`#0040A3`)
the GPU bar and the chart's tile. Each is a color all three badges show: `#D3B1FE`, where the 9 ends, is
7 levels from every pixel of the 7. The tiles are the darkest blue darkened (`#00183D`, the frame rate
`#002257`), which no badge shows: tiles in `#0040A3` itself read as one blue area with the badge. The header
reads "NOVA LAKE" as in the X designs: the maintainer confirmed on 2026-12-05 that it applies to the Core 9,
7 and 5 of Series 4 too.

Each core type has a load card of its own (`role:cpu-loads|P`, `|E`, `|LPE`), as wide as the single-tile
flagship's cores need; `GroupColumns` 8, 16 and 4 wrap a dual-tile CPU into two even rows. Below them a
table shows every core's clock as a number (`role:cpu-clocks|…`): a row per core type, eight cells of a
fixed width (`GroupBarWidth` 54) over a flat line. Binding gives a group its source's unit, so a cell reads
"5650 MHz", which no narrower cell or card column holds; a vertical bar that flat shows no level, so the
line is one color. Loads and clocks each sit in a full-width container because a growing tile moves only
the tiles below it that it overlaps: a container moves every tile below alike. On a CPU without LP-E cores
the LP-E card and clock row stay empty.

Until catalog version 37 there was one such design, "BLUELINE - Nova Lake" (version 29): no picture, a
blue header with a rail per core type, azure, cyan and ice blue cards. The X9 design keeps its profile ID
(`idPresetId` `BLUELINE-Nova-Lake`) and names it in `PreviousNames`, so the upgrade turns an unmodified
copy into "BLUELINE - Core Ultra X9" and leaves an edited or renamed one alone; X7 and X5 are added. On
2026-12-05 a fresh version-36 library and a copy of the development PC's library both upgraded so. The
six files were built from the former design's tile document through the editor's model
(`OverlayTileDocument`, `OsdDesignDocument`), so they are stored as the editor saves them; change them in
the designer, all six alike. Tests: `BluelineStarterShowsItsBadgeAndTheLoadAndClockOfEveryCore`,
`BluelineStartersDifferOnlyInTheirBadgeAndName`, `BluelineSeriesShareTheirLayoutAndDifferInTheirColors`,
`BluelineCoreUltraX9KeepsTheProfileOfBluelineNovaLake`, `BluelineStarterShowsEveryCoreOfAnyNovaLakeCpu`, and
`BluelineTilesDoNotCutOffTheirTexts`, which renders every metric and text alone with and without more room
below it: the tiles fill their frames and stand a gap apart, so the frames cannot grow in place as in the
AQUALINE test.

### Hybrid starters

Hybrid Benchmark, Hybrid Compact and Hybrid Thread Deck (`StarterDesigns/hybrid-*.json`) embed the
linked row profile, whose length only the user knows. Their row block follows its rows
(`classicRowsAutoHeight`, the editor's "Height follows the rows"): widget height 0 and no panel
`frameHeight`, so the renderer measures every row and graph and nothing is clipped. It grows
downward, so it is the last tile, below the headlines, the frametime strip or the thread loads; the
editor rejects a tile below it and such a block inside a container. Its editor frame height only
reserves room, and `OverlayRuntimeSourceBinder.GrowFrame` takes that reservation from the editor
metadata when a group above it grows (16 threads already grow Hybrid Thread Deck's loads), as the
editor does. Hybrid Thread Deck draws its thread loads in its cyan accent on the neutral panel
(catalog version 26, which replaces unmodified version-1 copies). The files are the gallery presets
applied as the editor applies them (native measured canvas conversion, no host sources). Tests:
`OverlayHybridStarterTest`.

### CapFrameX logo tiles

The palette's "CapFrameX banner" and "CapFrameX logo" (`OsdLogoPresets`, OSD Controls) are image tiles
in the brand blue `#0271F9` that draw the white and lime mark with fit `contain` and no padding. The
banner spans the whole overlay at its ratio of 5:1 (`BannerAspectRatio`): every column of a grid with
`Height` = width / 5, the full width of a canvas. The logo is a square: one grid column, or 96 x 96. In a
container both shrink to its height. A frame of another ratio (the overlay widened later, a resized
tile) shows more blue beside the logo instead of distorting it; the tile color stays editable, so the
logo also sits on a dark tile. The transparent PNGs (1280 x 256, 512 x 512) are rendered from the masters
in `Icons/CX_Concepts/Production` by `source/CapFrameX/Icons/New-OverlayLogoTiles.ps1` into the OSD
Controls' `Resources/Logos`, so the prebuilt Controls must contain them. Tests: `OverlayLogoTileTest`.

### Sharing tile designs (import mapping)

`OverlayDesignProfileTransfer` (`CapFrameX.View/OverlayDesignAuthoring`) exports a design as saved
(validated, UTF-8 without BOM, through a temporary file) and imports at most
`OsdDesignDocument.MaximumJsonLength`; `OverlayDesignImportMapper` adapts the import to this PC and the
designer shows what changed before it asks for the name. A design without `sensor:`/`sensor-id:` keys is
**generic**: its semantic keys and roles bind through `BindPresetSources` as a starter's do, without
restrictions. A design with hardware keys maps every device its sensor IDs name
(`OverlaySensorSources.TryParseSensorId`): onto the same model if this PC has it (the card the design
already reads, also beside an identical twin), else a GPU onto a GPU and a CPU onto a CPU **of the same
vendor**. Of several candidates the one reporting most of the design's readings of that device wins; a
tie is `AmbiguousDevice` and never guessed. Memory, drives and other devices only map onto the same
model. A reading maps onto the sensor of the same type and name, else onto the first sensor of its
semantic rule (`OverlaySemanticKeys`: "GPU TBP" or "GPU Power"). CPU core readings and core groups map
onto **the same core types only**, per family as `OverlaySensorSources.TryGetCoreReading` reads the LHM
names: a group rebinds to this CPU's members of the core types it showed (enabled members), so its size
follows the CPU; labels and hidden members carry over by sensor name, and a single type stays in the key
(`|P`). Unmatched keys keep their value, so the design works again on its own hardware, and are listed
in `OverlayDesignImportResult.Unresolved` with the reason. Semantic keys and roles inside a hardware
design bind as in a generic one. A foreign device's kind and vendor come from a group's device key, else
from its sensor names and device name (`InferDeviceKind` checks CPU names first: APUs name their
Radeon). No GPU semantic key is assigned while two GPUs report the reading (iGPU beside a card), so
generic GPU tiles stay empty there and the import reports them. `CapFrameX.Test/Integration/OverlayDesignTransferTest`
exports and imports between 13 simulated PCs (`OverlayDesignTransferHardware`, catalogs built by the real
`OverlayTelemetryService`): all pairs against an independent oracle of these rules, every starter bound
on every PC, round trips and focused cases.

### Hook-free stall diagnostics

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

### Vulkan titles: implicit layer instead of injection

Vulkan games present through the driver's ICD, so the DXGI Present hook never fires. They are served by an implicit loader layer (`VK_LAYER_CAPFRAMEX_overlay`) staged one folder per bitness — `vulkan\cfx_osd_vklayer.dll` and `vulkan\x86\cfx_osd_vklayer.dll`, mirroring the hook's `hook\` / `hook\x86\` split. Both manifests are byte-identical; `library_path` inside them is relative, so only the folder decides which DLL the loader picks up. The x86 layer comes from its own CMake tree in the OSD repo (`vk_layer`, `cmake -B build-x86 -A Win32`).

The current installer defaults to `C:\Program Files\CapFrameX`: the x64 layer and its `cfx_osd_vklayer.json` manifest go in `C:\Program Files\CapFrameX\vulkan`, and the x86 pair goes in `C:\Program Files\CapFrameX\vulkan\x86`. `Program Files (x86)\CapFrameX` is the legacy install location. Before updating a runtime layer, inspect the manifest paths in both HKLM registry views; development registrations may point at build outputs, and updating those outputs does not update the installed DLLs.

The layer's version is the manifest's `implementation_version`, which the Info tab (`VulkanLayerRegistrationProbe`) and `vulkaninfo` show; the DLL carries none. It rises by one for every release whose layer differs from the previous release's: 1 up to 1.9.2, 2 in 1.9.3, 3 from the release after it on. Raise it in the OSD repo's `vk_layer/cfx_osd_vklayer.json` and in both prebuilt copies of that file, which stay byte-identical. Up to 1.9.2 the manifest was named `cfx_osd_vklayer_v1.json`; nothing read the suffix, the loader identifies the layer by the name inside. The installer's purge (`PurgeVulkanLayers`), the Info tab (`VulkanLayerRegistrationProbe.IsCapFrameXManifestName`) and both registration scripts recognize a registration of either name by the prefix `cfx_osd_vklayer`, so an update from 1.9.2 and a rollback to it end with one registration per view. A changed manifest name or path needs new GUIDs for the two registry components in `Product.wxs`, whose key paths are the value names.

Registration is bitness-scoped and this is load-bearing: the loader identifies a layer by the NAME in its manifest, so a manifest reachable by processes that cannot load its DLL **shadows** the correct registration and disables the layer for that bitness. `CapFrameXInstaller` therefore ships one component per bitness — `Bitness="always64"` for the 64-bit view, `Bitness="always32"` for `WOW6432Node`. The 32-bit one is anchored to `TARGETDIR`, not `INSTALLFOLDER`, because ICE80 rejects a 32-bit component in a directory below `ProgramFiles64Folder`.

**Never register the layer in HKCU** (the OSD repo's `register_layer.cmd` uses HKLM only and purges HKCU leftovers). HKCU is user-controlled, so the loader ignores it for targets started elevated — e.g. a game launched from a Visual Studio that debugs the admin-only `CapFrameX.exe` — and it is not split by bitness, so it also triggers the shadowing above. Both failure modes are silent and look exactly like "this game has no Vulkan": `VulkanActivityProbe` finds no renderer-state mapping, `VulkanLayerModuleProbe` finds no layer module, and `HookOverlayManager` correctly concludes DXGI and injects the hook into a Vulkan title — where the in-game arbiter denies its renderer lease and the status parks on `Initializing` until it turns `Unavailable`.

On an `_SRGB` swapchain the layer up to 1.9.3 showed the panel washed out: the attachment encodes what
the shader writes, and the panel is encoded already. Layer version 3 (2026-12-18) decodes it first.
Measured with the OSD repo's `cfx_vk_host --srgb --bright --screenshot` on an Intel Arc B390: 99.2 % of
the panel's pixels differed by more than 24 of 255 from the same panel on a UNORM swapchain, now 0.6 %.
Version 3 also keeps the text moving in every window of a process with several swapchains, makes an
image's view at its first composite (deferred swapchain memory) and lets the compute route wait for the
game's frame before its first barrier. All four come from the 2.0 line. On 1.9 one game ran with them,
Doom: The Dark Ages on that PC (2026-12-18, about four minutes, on the compute route, with FSR frame
generation, no failure); it uses no `_SRGB` swapchain. To test a layer in a game without registering it,
start the game with `VK_ADD_IMPLICIT_LAYER_PATH` naming the folder of its DLL and manifest.
Measurements: `external/CapFrameX.OSD-prebuilt/README.md`, entry of 2026-12-18; rules: the OSD repo's
CLAUDE.md, "Vulkan overlay layer".

### Portable version: layer registration at startup

Portable extraction writes no registry values. In portable mode `App` schedules
`PortableVulkanLayerPrompt` at `ApplicationIdle`; it asks `PortableVulkanLayerCheck` (CapFrameX.Overlay)
whether games of both bitnesses load the layers of the app's own `vulkan` folder: every registration
the loader of that bitness reads (`VulkanLayerRegistrationProbe.VisibleTo`) must be in its HKLM view
and name the own manifest or a DLL with the same SHA-256, so an installed CapFrameX of the same build
needs nothing. Otherwise it offers `Install` (nothing registered) or `Update` and, on Yes, runs
`vulkan\Register-CapFrameXVulkanLayer.ps1` (source in `CapFrameX.OSD.Integration`, Windows PowerShell
5.1, started by `VulkanLayerRegistrationScript` without UAC since CapFrameX is elevated): it enables the
own manifests per view, disables every other enabled CapFrameX registration (DWORD 1, so an installer
repair restores it) and removes HKCU entries, then CapFrameX checks again and publishes
`AppMessages.VulkanLayerRegistrationChanged`, which makes the Info tab read the layer status again:
it is the startup page, so no navigation refreshes it while the prompt runs. A No stores
`DeclinedPortableVulkanLayerSignature`, a hash over the own layers and the visible registrations, so the
prompt returns only once one of them changes. The MSI excludes the script; CI requires it in the app
output; release signing signs it like every `.ps1`. Keep its registration rules in step with the
probe and the installer's purge. What gets registered is never the app's own `vulkan` folder but a copy
in `%ProgramData%\CapFrameX\VulkanLayer\<content hash>` (`PortableVulkanLayerCopy`), and the script of
the copy registers it: every Vulkan process, elevated ones and those of other users included, loads a
registered layer, and the script runs elevated, while the portable version may run from Downloads or the
Desktop, where any program of the user can replace files. The copy takes over `%ProgramData%\CapFrameX`
and `VulkanLayer` (owner Administrators, a protected ACL: Administrators and SYSTEM change, users and app
containers read), replaces a folder that is no exact copy, compares every file by SHA-256, refuses links
and checks the result with `AdministratorOnlyPath`; copies of older builds are removed once no game holds
them. Until 2026-12-16 the app folder itself was registered. Tests: `PortableVulkanLayerCheckTest` (runs
the script with `-ValidateOnly`), `PortableVulkanLayerCopyTest`, `AdministratorOnlyPathTest`.

## In-game hook compatibility probing

The profile catalog (`HookCompatibilityProfileCatalog.LoadProfiles`, read once at startup) merges the
embedded `HookCompatibilityProfiles.xml`, the editable copy next to the executable and the user file
`HookCompatibilityProfiles.xml` in the configuration folder (created empty if missing). A later source
replaces the whole profile per executable name; an invalid or unreadable file is logged and ignored as a
whole. User-facing documentation: README "Custom in-game compatibility profiles" and "Learned compatibility
profiles". The catalog is only a starting point. For every injection `HookOverlayManager` plans a
**stage ladder** (`HookCompatibilityStagePlanner`), judges the injected hook's status against per-stage time
budgets (`HookCompatibilityProbeSession` + `HookCompatibilityVerdictClassifier`) and persists the outcome in
`%appdata%\CapFrameX\Configuration\HookCompatibilityProfiles.learned.json` (`HookLearnedProfileStore`;
keyed by executable name + evidence signature, bound to the hook build hash so a hook update re-verifies).
Learning is mandatory: `_autoCompatibility` is a constant `true`, legacy `HookOverlayAutoCompatibility=false`
settings are ignored. All of it is pure and unit-tested; the manager only executes the session's actions.

- **Stages**: vendor-aware (flags None) → vendor-aware + XeSS-FG native queue → generic D3D12 (RTSS model)
  → generic without FidelityFX lifecycle hooks, each optionally with early injection (gate `d3d12.dll`, or
  `sl.interposer.dll` for Streamline-only evidence). Generic stages exist only when `d3d12.dll` is loaded.
  The module is only a hint: a D3D11 title may load it for other work, so the generic route also draws
  D3D11 swapchains with the D3D11 renderer, as RTSS does (see "Generic route on a D3D11 title" below).
  A stage with early injection on a launch the hook joins late runs its routing without it
  (`HookCompatibilityStagePlanner.Plan`, the reason ends "...without early injection"): that verdict
  neither verifies nor exhausts the early stage, which NoQueue, NoPresent and EarlyInjectionRequired
  still reach. Early-injection targets come from `LearnedStartStage`, the stage Plan starts an entry
  with, so an entry of an older hook build keeps its target after a hook update. Targets are per
  executable, entries per signature: an early attach whose thin signature matches neither an entry
  nor an early signature plans from the entry that registered the target
  (`SelectEarlyInjectionEntry`). Which runtimes are resident when the gate module maps varies
  (Metro 2033 Redux: DLSS-G or not); planned from scratch, the session described no early injection
  and its verified outcome erased the entry's `earlyInjectionModule` (2026-10-25). The early path's
  probe also finds targets that were running before CapFrameX watched for them (CapFrameX started
  next to the game, or the renderer was switched on): `ResolveEarlyPathAttachMode` makes those a late
  attach, from the process start time against the target's `WatchedSinceUtc` and
  `_hookEnabledAtUtc` (an unreadable start time counts as late). The log then reads "injected …
  into the already running pid … through the early path" instead of "EARLY injected".
- **Sessions survive a target switch**: the manager observes only the selected PID, and a resident
  hook gets no second plan. `HookProbeSessionShelf` parks the session of a process that stops being
  the target with its re-plan count, and every session planned for a process that is not selected
  (`WaitsForSelection`): an early injection while another process or none is selected. A game
  running before CapFrameX started is often minimized by the start and presents again minutes
  later; observed from the injection, that wait failed its stage at the first sample (Metro on
  2026-10-25: `RendererStalled` 0.13 s after the selection). `OnProcessId` takes a session back
  when its process is selected; exited
  processes and failed injections drop theirs. `HookCompatibilityProbeSession.ResumeAfterParking`
  counts the unobserved interval as a pause (phase clocks restart, the first-Present wait keeps
  its count, fresh status handshake and live-apply grace), and the fallback reason comes back
  with the session. Log: `resumed the compatibility probe of pid … after another process was the
  overlay target`, or `… starts now that the process is the overlay target; it was injected
  before` for a session that was never observed. Before, a second candidate (on 2026-10-25 the
  test suite's testhost) cost the verdict, the learning and the live escalation for the rest of
  the game's process life.
- **Evidence** (`HookTargetEvidenceProbe`, ToolHelp scan *with paths*): Streamline / DLSS-G / XeSS-FG /
  FSR-FG modules, a `dxgi.dll` outside System32/SysWOW64 (OptiScaler), duplicate FidelityFX loader copies.
  Late attach with FG evidence starts on generic; loader duplicates or a dxgi proxy start on generic-without-FFX;
  a catalog entry is always stage 1 and the ladder continues after it. A learned stage (pending, verified,
  or from an older hook build) starts the ladder when the ladder holds it or when it comes after the
  catalog's stage, never before a catalog/user profile (`ResolveLearnedStart`). A stage without early
  injection was learned by a launch the hook joined late and carries no timing of its own: under a
  catalog profile it runs with the catalog's injection timing. A verified entry is the start stage; the
  rest of the ladder stays. Until 2026-12-12 only a stage on the ladder counted, and the ladder of an
  early attach may be planned before the game loaded what puts the stage on it. The Last Caretaker
  (profile generic + early injection) had the stage without the FidelityFX lifecycle hooks learned
  and still started on the profile's stage, drawing through the FidelityFX proxy until frame
  generation moved it again. The entry had also lost its early injection: a CapFrameX started next to
  the running game runs an early stage without it and stored that stage (18:02 `… + no FidelityFX
  lifecycle hooks + early injection`, 18:04 the same without, 18:36 the next launch `[catalog]`). A
  late launch now keeps the early injection of an entry that holds the same routing
  (`HookLearnedProfileEntry.StageToRecord`, applied in `RecordStageOutcome`); for a title without a
  profile the entry's early stage is also what registers its early-injection target. Tests:
  `HookCompatibilityStagePlannerTest` (`Plan_ALearnedRoutingAfterTheCatalog…`,
  `Plan_ALearnedRoutingBeforeTheCatalog…`, `StageToRecord_ALateLaunchKeepsTheEarlyInjection…`).
  Exhaustion belongs to the observed run: it runs without an overlay and the entry is marked
  exhausted, but the next launch probes again. There is no reset in the UI: delete
  `HookCompatibilityProfiles.learned.json` while CapFrameX is closed (the store loads once and rewrites it).
- **Verdicts** read status block V2 (`HookStatusProbe`: install phase + FidelityFX module/export detail,
  present coverage, queue state, decline reason, FG telemetry): success confirmed after 2 s, install hung
  after 6 s, no queue after 5 s, stage budget 20 s; idle/dormant samples pause the clocks.
  A hook that is armed but has seen no Present is only judged while PresentMon still delivers frame
  rows of the target (within 3 s, `HookCompatibilityVerdictClassifier.IsTargetPresenting`, fed by
  `HookOverlayManager.OnFrameRow`): a title that is still loading (Metro 2033 Redux presents its
  first frame 42 s after the hook is armed) gives the hook nothing to see, so the verdict is
  `Inconclusive` and both the 15 s first-Present wait and the stage budget stand still. The wait
  keeps what it already counted (`HookCompatibilityProbeSession.UpdateClocks` moves its start
  along), so NoPresent still precedes the budget when the title presents and the hook sees nothing.
  A verified route that pauses, hides or loses its draw progress (a resize, a swapchain replacement)
  leaves `Learned` and is confirmed again within the session (`Reconfirmation` actions). The stored entry
  keeps `verified` until a real failure revokes it, because an unverified entry is not reused on the next
  launch and quitting a game passes through exactly such a moment. A reconfirmation that changes nothing
  is not written (`HookLearnedProfileEntry.RecordsVerifiedOutcome`) and logs its verdict at Debug.
  A generic stage verifies with present coverage of the generic route, or with confirmed render
  progress through a FidelityFX proxy (`FidelityFxProxyRouteSource`, the route the render progress
  block names): while a FidelityFX replacement swapchain owns presentation, the hook draws only
  through that proxy on its creation queue, by design. Until 2026-12-12 such draws never counted: The
  Last Caretaker with FSR-FG, injected early, drew for two minutes without a verdict, and the first
  `ResizeBuffers` after the stage budget restarted the render progress check and failed the stage
  with `RendererStalled` (the hook log shows `native D3D12 FidelityFX session … submitted overlay`
  until CapFrameX hid it). Test: `HookFrameGenerationSwitchTest`
  (`DrawsThroughTheFidelityFxProxy_VerifyAGenericStage`).
  That proof only holds while the proxy passes every frame through. With FSR frame generation on
  (`FgTechnology` FSR, `FgActivity` active) the proxy's Present is still the application's: the
  hook draws once per rendered frame, into the frame the runtime generates from, and what the
  generated frames show of it is up to the game's integration. In The Last Caretaker (FSR 4 frame
  generation, same day) the overlay flickered while the hook drew steadily (`frame counts in 2.0 s:
  displayed 320, proxy presents 160`). Such draws
  (`HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration`) verify no stage and, after 2 s
  (`ProbeBeforeFrameGenerationMs`: a context rebuild switches the frame generation off and on
  within milliseconds), end one with `DrawsBeforeFrameGeneration`, a verified one too. The next
  stage is the one without the FidelityFX lifecycle hooks of the same injection timing, whatever
  the stage: only it draws on the Presents of the runtime (in `cfxhook.log` a process under flags
  `0xC` keeps `generic D3D12 profile Present coverage` at every attempt submitted after
  `FidelityFX frame-generation control ON accepted`, on the runtime's presenter thread). The
  session starts that clock only while the hook can
  take the stage live (`StageAfterFrameGeneration`); otherwise the draws stay, because a restart or
  no overlay would be worse. A ladder planned before the game loaded FidelityFX lacks the stage (an
  early attach: one launch of the game planned with `[FSR-FG, d3d12]`, another with `[d3d12]` and
  one stage), so the session adds it (`HookCompatibilityStagePlanner.WithFidelityFxFreeStage`): a
  draw through a FidelityFX proxy proves the runtime better than a module list. Tests:
  `HookFrameGenerationSwitchTest` (`DrawsThroughTheFidelityFxProxy_MoveToTheRuntimesPresents…`,
  `…_StayWithoutAStageTheHookCanTakeLive`), `HookCompatibilityStagePlannerTest`
  (`ResolveEscalation_DrawsBeforeFrameGeneration…`, `WithFidelityFxFreeStage_…`),
  `HookCompatibilityVerdictClassifierTest` (`Classify_DrawsBeforeARunningFrameGeneration…`).
- **Generic route on a D3D11 title**: Metro 2033 Redux imports `amd_fidelityfx_dx12.dll` (evidence
  `FSR-FG`) and presents D3D11. On a Radeon with FSR selected it also had `d3d12.dll` loaded, so a
  late attach starts on the generic route. The hook picks the renderer per swapchain like RTSS: under
  the generic route a native swapchain that exposes an `ID3D11Device` keeps the D3D11 renderer (OSD
  `PresentTakesD3D12OnlyRoute`, log `generic D3D11 profile Present draw #1 submitted`), so the stage
  succeeds in the running game. Both renderers record the device in the status block's `Api` before
  anything can fail (`OverlayD3D11OnPresent`, and `OverlayD3D12OnPresent` before its queue lookup).
  The queue rules are D3D12's: with `Api = D3D11` neither the NoQueue window runs nor the queue verdicts
  apply, and `HookCompatibilityProbeSession.HasRenderedD3D12` (the QueueRecovery rule's "has
  rendered") counts D3D12 draws only, so a
  D3D11 splash in a D3D12 title neither uses up the game swapchain's queue window nor turns its NoQueue
  into a rebinding. 5 s of Presents without a queue then split by `Api`: `D3D12` is `NoQueue` (a D3D12
  swapchain whose queue the hook missed, the case early injection exists for); no device at all is
  `NoD3D12Swapchain`, which only a hook from before 2026-10-25 produces (it skipped D3D11 under the
  route). That verdict moves to the first untried stage without the generic route, in ladder order
  (vendor-aware, then vendor-aware + early injection), and takes a restart. Tests: CapFrameX.Test's
  `verify-osd-generic-d3d11.ps1` (hook, x64/x86) and `verify-osd-generic-d3d11-learning.ps1` (real app).
- **Escalation** runs **live** for every bit the hook advertises in `liveReloadCapabilities` (`0xE`: the
  XeSS-FG queue bit, the generic route, the FidelityFX lifecycle switch). `HookCompatibilityChannel` always
  creates the 64-byte V2 mapping (`Local\CfxOsdHookCompatibilityV2_{pid}`, plus the 16-byte V1 one for older
  hooks when flags ≠ None) and `TryPublishStage` rewrites it with a bumped sequence; the hook polls it per
  present, releases its renderer and rebuilds on the new route. The two routing bits only ever turn *on* —
  they neutralize hooks that are already installed, which cannot be undone — so dropping one, early injection
  and the injection delay still need a fresh process: `ScheduleRestart` sets status `RestartPending`, the
  session runs without an overlay, the next stage is persisted as pending and applied on the next
  launch. The session waits up to 3 s for the hook to echo the flags in `AppliedFlags` before it judges the
  new stage; no echo → restart. A stage that stood down or stalled (`ForeignPresenter`, `RendererStalled`)
  continues on the next routing of the same injection timing, vendor-aware → generic → generic without
  the FidelityFX lifecycle hooks, which the hook takes live; only a late stage then falls back to early
  injection. A late launch under an early stage also gets the late run of every early stage after it
  (`HookCompatibilityStagePlanner.Plan`). Until 2026-12-12 an early stage ended the ladder there, and a
  profile with early injection left only early stages after its late run: The Last Caretaker with
  FSR-FG (profile generic + early injection, a FidelityFX replacement swapchain owning presentation)
  asked for a game restart for the very stage that had already run early in that process, while the
  lifecycle switch, the stage meant for that case, was never tried. The hook's `ForeignPresenter` stays
  set until a draw succeeds, a routing bit changes or the runtime gives presentation back, so a
  CapFrameX started next to the game judges its first stage at the first sample by what the resident
  hook saw under the same flags. Tests: `HookCompatibilityStagePlannerTest`
  (`Plan_LateAttachOffersTheLaterRoutesOfAnEarlyProfileWithoutEarlyInjection`,
  `ResolveEscalation_AnEarlyStageThatStoodDownContinuesOnTheLaterEarlyRoutes`),
  `HookCompatibilityProbeSessionTest` (`ForeignPresenterUnderAnEarlyProfileRunLate_…`).
- **A frame-generation switch inside the running game** is the case the ladder alone cannot see: the probe
  settled minutes earlier, and a new runtime taking over presentation stands the hook down for good.
  `TryRearmProbeOnEvidenceChange` re-scans the target's modules while the overlay is down (after
  `ProbeRearmStandDownMs`, then 2, 4, 8, 16 and every 30 s while the stand-down lasts,
  `NextEvidenceRescanIntervalMs`; a provider that takes over presentation loads at the switch, which
  the first scans see; at most `MaxProbeRearmsPerProcess` times) and re-plans through
  `HookCompatibilityStagePlanner.Replan` when the evidence signature really changed. `Replan` keeps the
  stage the hook is running in the ladder and never starts below it, so what the re-probe learns
  describes what is actually in effect. The re-probe lifts the old session's fallback: the fallback
  hides the hook, a hidden hook yields only inconclusive samples, and until 2026-12-12 the new stage
  was therefore never judged and the overlay stayed off until CapFrameX restarted.
- **Status polling**: the timer runs at 1 s and at 250 ms while a session probes or reconfirms. A
  paused target (overlay hidden, hook idle or dormant, no Presents) answers `Inconclusive`, and every
  pause of a learned route turns into a reconfirmation, so such a session is polled at 1 s until it
  resumes (`HookCompatibilityProbeSession.EffectivePollIntervalMs`, applied after every observation).
  Name and path of the target are read once (`TryReadTargetIdentity`; `MainModule` enumerates the
  game's modules) and forgotten with the target.
- **Log lines**: `HookOverlay: compatibility plan for pid …` (evidence, signature, start stage, reason),
  `… compatibility stage k/n (…) … ended with <verdict>: …`, `… learned profile for '<exe>' (…) is now …`.

## Tile profile authoring over MCP

`TileProfileTools` (`CapFrameX.Mcp`, the `cfx_*_tile_*` tools) lets MCP clients create, edit, render
and activate tile overlay profiles. The tools only shape arguments and results; the work happens in
`IOverlayDesignAuthoringService` (`CapFrameX.Contracts/Overlay`), implemented by
`OverlayDesignAuthoringService` in `CapFrameX.View/OverlayDesignAuthoring` because it needs the OSD
Controls assembly. Clients exchange the **tile document** of `OverlayTileDocument`: the editor's
document settings plus its tile model exactly as `OsdDesignDocument` stores it in each widget's
`editor` metadata. Building one runs `OsdDesignDocument.Validate`, and the store canonicalizes with
`OsdDesignDocument.FromJson(json).ToJson()` like the editor, so every profile written over MCP opens in
the editor unchanged. `OverlayTileDocumentTest` round-trips every starter profile and gallery template
through the tile document; keep it passing. Defaults for omitted fields may only touch fields the
editor always serializes; defaulting an optional (`WhenWritingNull`) field would change designs on
unrelated edits.

- **UI thread**: every operation runs on the app dispatcher, which owns the designer window and the
  native bitmap preview (`OverlayDesignPreviewRenderer`, the editor's renderer).
- **Design files** (`cfx_import_tile_profile`, `ImportProfileAsync`): the other format, the file the
  designer's Export writes. It goes through `OverlayDesignProfileTransfer.ImportJson`, the editor's
  Import (`OsdDesignDocument.FromJson`, which accepts only exactly what the editor exports, then
  `OverlayDesignImportMapper` unless `adaptToThisMachine` is false), into a new profile (the file's
  name unless one is given) or a saved one (`replaceProfile`, which keeps id and name). The result
  carries `OverlayDesignImportSummary`: generic or mapped, the devices and the unresolved readings,
  which the designer's dialog lists. Without the telemetry catalog the design is kept as it came, as
  in the designer. The file is compared exactly, so the MCP module reads requests and JSON sent as text
  with `DateParseHandling.None` (`McpModule.RequestSettings`, `McpToolRegistry.ParseVerbatim`): until
  2026-12-15 a string that looked like a date became a `DateTime` and came back in another format, in
  every tool argument. Tests: `OverlayDesignAuthoringServiceTest` (`DesignFiles…`, `OnlyWhole…`,
  `SensorsOfAnotherMachine…`), `TileProfileToolsTest`, `TileProfileMcpEndpointTest`.
- **Editor guard**: unsaved changes or a pending prompt in the open designer refuse every library
  write (the store's stale-writer check would otherwise fail the user's next save). After a write the
  designer reloads on the changed profile (`OverlayDesignerControl.ReloadLibraryAsync`, a no-op while
  it has edits), and `IOverlayDesignService.RefreshProfiles` lets an active design update on screen.
- **Binding**: semantic keys and template roles bind to this machine's sources through
  `BindPresetSources`, as when the editor applies a template; `groupKey` set to an
  `OsdSourceGroup` key fills a group's members, and a key that ends in a CPU core type
  (`device|family|unit|P`, as the editor's reading picker stores it) takes the members of that type
  alone. The source catalog names a reading's `coreType` and a family's `coreTypes` (only when it has
  several, as the picker). Omitted canvas frames are laid out by column. A column's width is rounded
  down to a thousandth (`NaturalWidth`): rounded up, three columns of 154.667 and their gaps were
  0.001 wider than a canvas of 480 with a gap of 8, and nothing was placed in the last column (until
  2026-12-12; `EveryColumnIsUsedWhenAColumnIsNoRoundNumberOfUnitsWide`).
- **Edit operations** (`OverlayTileDocument.ApplyOperations`, names in `OperationNames`): `setDocument`,
  `addTile`, `updateTile`, `removeTile`, `moveTile`, `duplicateTile` and `resetColors` change the tile
  document's JSON. The editor's commands run on its model (`ModelOperations`, since 2026-12-12): the
  document as it stands becomes an `OsdDesignDocument` (`FromJson`: laid out, bound, validated, so the
  design has to be valid at that point), the model method runs, and `ToJson` makes it the document
  again. They are `placeIntoContainer` (`GroupIntoContainer`), `trimContainer`, `resizeContainer` (one
  side given takes the other along, as a typed size in the editor), `mergeProfile` (`Merge`; the other
  profile comes from `OverlayTileEditContext.LoadProfile`, bound and measured as `MergeDesign` does),
  `addPreset` (`stutterCharts`, `cfxBanner`, `cfxLogo`; the Ryzen badges are internal to the Controls),
  `copyStyle`, `setGroupReadings` (`ReplaceGroupReadings`), `numberGroupMembers`,
  `resetGroupMemberLabels`, `fitGroupToContent`, `setBarOrientation` and `enableCanvas`
  (`EnableMeasuredCanvas`, the editor's measured conversion, which creating from a template uses too).
  Two deliberate differences from the editor: a locked tile is no obstacle, as for every MCP edit, and
  `setBarOrientation` lets a top-level canvas grow first, because a canvas fitted to its tiles would
  cut the turned bar short. A new operation needs its name in `OperationNames`, in the schema and the
  description of `cfx_edit_tile_profile` and a `- name:` entry in the guide; `TileProfileToolsTest` and
  `OverlayTileDocumentTest` compare all four. Not covered: import and export of design files, images
  from a file path or an SVG, undo, and aligning or distributing tiles.
- **Guide**: `cfx_get_tile_design_guide` returns `OverlayTileDesignGuide`. Update it when the
  Controls assembly adds widget kinds, fields or ranges; the field list at its end is generated.
- **MCP infrastructure**: a tool may return `McpToolResult` for several content blocks (the render
  tool sends an image plus text); `McpParameterSchemaAttribute` replaces a parameter's generated
  schema; `JObject`/`JArray` parameters also accept their JSON as a string.

## Global hotkeys and the hotkey witness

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
Tests"), which writes its verdicts per press to the test output.

## Update service

`IUpdateService` (`CapFrameX.Updater/UpdateService.cs`) fetches a JSON manifest from the CapFrameX
update server, compares it against the running assembly version and, once the user confirms,
downloads the installer package into the updates folder. The catalog URI comes from the
`UpdateCatalogUri` key in `App.config`; **while it is empty the whole feature stays inert** and no
update UI appears. The wire format is documented by `CapFrameX.Updater/update-manifest.sample.json`.

The installer replaces the files of the running app, so the instance that downloaded the package
never starts it. `UpdateInstaller.TryStartPendingUpdate` runs in `App.OnStartup`
**before the bootstrapper builds the container** — it reads the `pending-update.json` marker,
re-verifies the package against its SHA-256, starts it and returns true, at which point `App` sets
`_skipShutdownSequence` (nothing has been started yet, so the shutdown sequence in `ApplicationExit`
would only throw) and exits. The marker is deleted *before* the installer is launched so a failing
or cancelled install cannot loop forever; with no marker present, leftover packages are deleted.

That start happens right after the download: a finished download, which the user always asked for,
makes `UpdateViewModel` call `IUpdateService.StartInstallAfterExit` and shut the app down. It starts
a new instance with `--install-update-after <pid>` (`UpdateRestart`), which waits for the old
process at the very top of `OnStartup` — before the single-instance mutex, which `ApplicationExit`
disposes first — ends it after 30 s because the ADLX teardown can deadlock, and then takes the path
above. Only a process running the same executable is awaited or ended. A capture that is running or
still being written (`CaptureManager.IsCapturing`, `LockCaptureService`, `DelayCountdownRunning`)
defers the restart; if the new instance cannot be started, the package stays staged for the next start.
A package is only ever executed when it is an `.exe`/`.msi` and its name resolves inside the updates
folder — the manifest is remote input.

The catalog's SHA-256 comes from the same server as the package, so it cannot tell a genuine release
from one a compromised server announces. `PackageSignature` (Authenticode via `WinVerifyTrust`, no
revocation check) closes that gap twice: on the `.part` download before it is staged, and again in
`TryStartPendingUpdate`, where checksum, signature and `Process.Start` share one read handle that
denies writers — the updates folder is user-writable while the installer runs elevated. Accepted are
the maintainer's Certum code signing certificate through a trusted chain, pinned by subject CN and
the Certum issuer organization rather than by thumbprint so a renewal keeps working, and the pinned
self-signed release certificate (`DAA75711…`, the 1.9.1.0 beta). **A signing certificate with a
different subject name must first be added to `PackageSignature.PublisherNames` in a release signed
with the old certificate**; otherwise installed clients reject every later update.

The signature covers the package, not the command line it is started with. Installer arguments come
from the catalog and wait in the user-writable marker, so the catalog parser and
`TryStartPendingUpdate` both accept only `PackageIntegrity.AllowedInstallerArguments` (`/passive`,
`/quiet`, `/qn`, `/qb`, `/norestart`, `LAUNCHAPP=0|1`); with `TRANSFORMS=` or `/l*v` a signed MSI
would still run foreign code or write files elevated. One package outside the list rejects the whole
catalog, so **a new argument has to ship in the allowlist before any release uses it**.

The marker lies in a folder any process of the user can write, so it proves no rollback the user chose:
any program could stage a genuine older release with `AllowDowngrade`, or name it as a newer version, and
have the elevated start install it silently. So the version that counts is the package's: the file version
of the `.exe`'s version resource, which its signature covers, read while the handle denies writers. A
package whose version differs from the marker's, or that has none, is discarded, as is every package while
the running version is unknown. `TryStartPendingUpdate` asks before it starts an older version, also right
after a rollback the update dialog started, and before every `.msi`, whose version it cannot read this way
(`PendingInstallQuestion`; `App.ConfirmPendingInstall`, a topmost Win32 message box, because no window exists
yet and a start by the autostart task may not own the foreground). Tests: `UpdateInstallerTest`, whose signed
package is `benchlab-service\BL_Service.exe` (version 2.4.0.0); the installer start is a recorder there.
The download checks the same (`PackageIntegrity.CheckVersion`) right after the signature and reports a
mismatch in the update dialog (`UpdateService_PackageVersionMismatch`), instead of a restart that discards
the package. **A release's catalog version must equal the setup's file version**: Burn writes the bundle
version into it (the 1.9.3.2 setup reads 1.9.3.2), and a catalog entry that differs is never installed.

Version comparison is normalized to `Major.Minor.Build`: assembly versions carry a fourth component
that manifests do not, and `Version` sorts an unset component below zero, so `1.9.1` would otherwise
look older than `1.9.1.0`.

One shared `UpdateViewModel` singleton backs all three surfaces: the indicator on the right of the
status bar (`StateView`), the UPDATE tab in the options popup (`ColorbarView`), and the embedded
dialog. The dialog's `DialogHost` sits in `Shell.xaml`, not in the options popup — a `DialogHost`
nested inside a WPF `Popup` does not reliably render its overlay (same caveat as `ControlView.xaml`).

## PMD time axis

A capture file stores PMD power without times: value i belongs to i × `SampleTime` after the first
frame. No PMD device delivers exactly one sample per `SampleTime`: a measured Powenetics unit sends
979 instead of 1000 packets/s (no losses, the device is simply slower), and BENCHLAB pipe requests
take longer than `MonitoringInterval`. Storing samples as they came compressed a 600 s capture by
12 s. So every PMD sample carries its time in ms on the QPC clock — the clock of `CPUStartQPCTime`
— in `PoweneticsChannel.TimeStamp` / `SensorSample.TimeStamp`, and `CaptureManager.AddPmdData` puts
the samples onto the file's grid with `PmdTimeSeriesResampler` (time-weighted, keeps the average).
`CaptureManager` subscribes before it takes the capture start time and cuts the window by time, so
PMD data covers the first frame and the 2.5 s after the stop are dropped.

Powenetics packets have a 16-bit packet number but no time, and `SerialPortStream` hands the data
over only about every 106 ms (about 104 packets per read, also with blocking reads). Arrival times are
therefore upper bounds. `PoweneticsPacketClock` takes the rate from a least-squares fit of packet
index against arrival time and the offset from the lower envelope of the arrivals (the last packet of
a read arrives right after it was sent); it counts lost packets across the 16-bit wrap and restarts
on implausible jumps. The first ~6 s after connecting use plain arrival times while the rate is
learned. `PoweneticsService` bins by time (`DownSamplingSize` is a length in ms, bins aligned to
multiples of it) instead of by packet count; a bin's `TimeStamp` is its start. `PmdThroughput` and
the "Sample Rate" display show the raw device packet rate. Unit tests: `CapFrameX.Test/PMD/PmdTimingTest`
simulates the measured device including the batched delivery.

## RTSS frame times in captures

`CaptureRTSSFrameTimes` (no UI, default off, set in `AppSettings.json`) makes `CaptureManager` read the
frames of the last second from RTSS once per second of a capture (`IRTSSService.GetFrameTimesInterval`)
into the session's `RTSSFrameTimes`. RTSS keeps 1024 frame times per application entry
(`dwStatFrameTimeBuf`, µs); `dwStatFrameTimeBufPos` is the slot it writes next. `RTSSFrameTimeRing::Collect`
walks back from the newest frame at most once around the ring and stops at a slot RTSS has not
written. Until 2026-11-18 the walk started at the oldest slot, took every frame twice above about
1024 FPS and never ended on a ring of zeros, and the wrapper threw `IndexOutOfRangeException` for a
process RTSS has no frames of (RTSS not running, the game not hooked). The heartbeat runs on the
thread pool, so every capture start ended the app (crash reports of 1.8.6.2, Quake Live). The wrapper
now returns an empty array, and the heartbeat logs a failed read once per capture and goes on. Tests:
`RtssFrameTimesTest` (the ring through `RTSSCSharpWrapper.CollectRingFrameTimes`, internal to
CapFrameX.Test), `CaptureManagerTest` (`CaptureWithRTSSFrameTimes_SurvivesAFailingRead`).

## RTSS shared memory bounds

`RTSSSharedMemoryV2` is a session-local name: while RTSS is not running, any process of the session
can create it. Every function in `RTSSCoreControl.cpp` that opens it reads the header only when the
committed view (`RTSSSharedMemoryView::Size`, `VirtualQuery`) holds the header fields up to `dwBusy`
(`RTSSHeaderSize`; not `sizeof(RTSS_SHARED_MEMORY)`, which includes this SDK's OSD and application arrays
and so the size of the whole section, which an RTSS built against another SDK need not match). Every
walk reads the array offset, count and entry size once (`RTSSSharedMemoryView::Array`) and uses an entry
only when its whole stride lies inside the view and holds the fields it reads; owner names are read
bounded, and every path unmaps the view and closes the handle. Until 2026-12-16 the walks trusted the
header and wrote the OSD text and the owner wherever it pointed, inside the elevated process. Tests:
`RtssSharedMemoryViewTest` (the bounds, through `RTSSCSharpWrapper.IsSharedMemoryEntryInView`) and
`RtssSharedMemoryTest`, which creates its own `RTSSSharedMemoryV2` (reserved only; committed with an OSD
slot inside the view; committed with offsets outside it) and is inconclusive while RTSS runs.

The hook's and the Vulkan layer's mappings have session-local names too (`Local\Cfx…_<pid>`), and a section
created with `SEC_RESERVE` maps without an error while a read of its pages faults. The probes that map them
through P/Invoke (`HookStatusProbe`, `VulkanActivityProbe`, `HookSideChannel`) read only after
`CommittedMemory.Holds` found the bytes they read committed; `MemoryMappedFile` commits a reserved view
itself. Test: `HookSharedMemoryBoundsTest`.

## FrameView sensor import

FrameView logs carry hardware sensor columns and repeat the latest reading in every frame row (on an
RTX 5090 with a Core Ultra 9 285K: the GPU values about every 0.5 s, the CPU power about every 0.2 s).
`FrameViewSensorColumnMapper` (`CapFrameX.Data`) maps them by normalized header onto LibreHardwareMonitor
names ("GPU Core", "CPU Total", "CPU Package", "Charge Level", "Discharge Rate", ...);
`ConvertPresentDataLinesToSessionRun` puts them onto 250 ms cells from the first frame
(`RecordManager.EmbeddedSensorInterval`) with `PmdTimeSeriesResampler`, each measured in its middle,
and fills `BetweenMeasureTime` (the first interval is the gap to the first frame), which aggregation and
cut need for a time axis. A cell without a reading stays NaN: the mask uses the same spans as the
resampler's cells. PCAT is added ahead of the driver power (`IsMeasurement`), so `GpuPower` takes it
whatever the column order. Of several GPUs only the one with the highest mean load is named "GPU Core" and
"GPU Memory" (`SelectPrimaryGpu`), the others "GPU1 Core", ..., which the analysis does not read: on a
Ryzen with integrated graphics FrameView logs the iGPU as GPU0 and the card as GPU1. The
drain rate is negated into the positive "Discharge Rate". E-core and P-core power are imported but never
count as CPU power. A CSV without sensor columns (PresentMon, and every live capture, whose rows take the
same path) keeps the per-frame MeasureTime and no BetweenMeasureTime. Aggregated runs are chained by their
intervals like native captures, so each seam can move the next run by up to half an interval and a frame
against its frames. Tests: `FrameViewSensorColumnMapperTest`, `RecordManagerCacheTest`
(`ConvertPresentData_*`) and `Integration/FrameViewSensorImportTest`, which follows a complete log
through analysis, sensor tab, FPS/W, save, aggregation and cut, once per scenario (a derived class):
S.T.A.L.K.E.R. 2 on an RTX 5090 (`FrameViewSensorImportNvidiaTest`) and Mafia: The Old Country on an
RX 9070 XT beside the 9800X3D's iGPU (`FrameViewSensorImportAmdTest`). Its AMDPwr ("GPU Power") belongs
to the iGPU, not the card: 79 W at full load against 292 W GPU TBP in a native capture, and NA with the
iGPU off in the BIOS. The import keeps FrameView's values as reported.

## Languages

`CxLang` (`CapFrameX.Contracts/Localization`) loads every embedded `Localization\<code>.json` and
lists it in the settings: en, de, es, ko, ru and, since pull request 484 (2026-11-21, 1.9.3), zh
(Simplified Chinese, culture `zh-CN`). The interface and the overlay language are separate settings,
both `en` by default; only the message about a start from a temporary folder, shown before any
setting exists, takes the language of Windows by its two-letter code, so every Chinese Windows reads
it in Simplified Chinese. A new catalog needs no code (README "Adding a new language"), and
`LocalizationCatalogTest` checks every catalog it finds. What does not follow by itself:

- **The tile designer.** `OsdLocalization` (OSD Controls) reads `Editor.<code>.json` and
  `Templates.<code>.json`, embedded in `CapFrameX.OSD.Controls.dll`, for a fixed list of languages
  (`LoadCatalogs`); any other language shows English. A new language needs both catalogs in the OSD
  repo (`CapFrameX.OSD.Controls\Localization`), its code in that list and a prebuilt Controls that
  contains them. The catalogs are plain JSON read into a dictionary in the type's static initializer:
  a comment or a trailing comma would take the whole designer down, and only
  `OverlayDesignerLocalizationTest` checks them (the keys and placeholders of the English catalogs,
  no key twice).
  `external/CapFrameX.OSD-prebuilt/Localization` holds copies of the en, ko and zh catalogs for
  translators; they change only together with the Controls DLL. A contributor cannot add designer
  catalogs through a pull request here: the Chinese ones came as a .zip attached to the pull request.
- **Tests that name the languages.** `OverlayDesignerLocalizationTest` (`Languages`, the loops over
  the translated languages, the rows of `TranslatedSidebarTabsFitAtTheMinimumEditorWidth`) and
  `OverlayTileStyleTest` list the designer's languages.
- **RTSS.** RTSS takes its text in the Windows ANSI code page. `RtssTextFormatter` shows a label the
  code page cannot represent in English, label by label, so Chinese reaches RTSS only on a Windows
  with code page 936 or UTF-8. `EveryChineseOverlayTextFitsTheCodePageOfASimplifiedChineseWindows`
  keeps the overlay labels and phrase replacements of `zh.json` inside GBK;
  `RtssOutput_ChineseNeedsTheSimplifiedChineseCodePage` covers the fallback.

Metric names (`EMetric_*` and the matching `DataView_*` and `ReportView_*` entries) have to stay
short in every language: the metric selections of the Aggregation and Comparison pages are 120 and
125 px wide, those of the Capture page are narrow too, and a closed box shows about seven Chinese
characters. `zh.json` shows technical terms as "中文 (English)" elsewhere, but not in these names, and
its GPU and CPU Active metrics start with "GPU 活动" and "CPU 活动" so they differ within the visible
part.

## Screenshot file names

The colour bar's screenshot button names a screenshot `CX_<time>_<page>.png`, on the Analysis page
`CX_<time>_<game>_<comment>.png`. A long comment made the path longer than MAX_PATH, and GDI+'s
`Image.Save(string)` refused it ("A generic error occurred in GDI+"): the Analysis page saved nothing
while the other pages kept working (a user's log of 1.9.3.2: 40 failures, every path 260 to 299
characters long). `ScreenshotFile` (`CapFrameX.View`) cuts the description so that the path fits 259
characters and the name 255, keeping at least `CX_<time>`, and writes the PNG through a `FileStream`,
which also takes a folder that alone is longer. Tests: `ScreenshotFileTest`.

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

## Text field styles

`CapFrameX.View/Styles/CxTextFields.xaml` (merged in `App.xaml`) replaces MDIX's implicit `TextBox`
and `ComboBox` styles with `CxTextBox` / `CxFloatingHintTextBox` / `CxComboBox`. They differ from
the MDIX originals by `VerticalContentAlignment="Bottom"` only, which anchors the text to the
underline instead of centring it in the box — without it every field that is forced taller than its
natural height (the settings UI pins all of them to 40-45px) drifts off its baseline, TextBox and
ComboBox by different amounts. **Use the `Cx*` keys, not the `MaterialDesign*` ones**, whenever a
view sets a text field style explicitly or bases a local style on one; anything that just relies on
the implicit style is already covered.

## Tab headers

Every view with tabs (Analysis, Comparison, Capture, Overlay, PMD, Synchronization) merges
`CapFrameX.View/Styles/CxTabHeaders.xaml` and sets two implicit styles from it: `CxTabControl` for
the `TabControl` and `CxTabHeaderItem` for its `TabItem`s. `CxTabControl` only switches MDIX's
`HorizontalContentAlignment` from `Stretch` to `Left`. With `Stretch`, MDIX hosts the headers in a
uniform grid that spreads them over the whole control, which turned every header into a wide bar
once the localization removed the fixed `TabItem` widths. A header is as wide as its text, has no
`MinWidth` and stops at `MaxWidth` 200: a longer translation ends in an ellipsis, and
`TrimmedTextToolTip` (`CapFrameX.View/Controls`) shows the full text as the tool tip, but only while
it is cut off. **Do not give a `TabItem` a `Width` or `MinWidth` to make a translation fit.** Tab
content starts at the left edge of the headers.

## Smallest supported display: 1920x1080 at 150 %

Every page has to work in the work area of a 1080p display at 150 % scaling: 1280x672 DIP. With
the record list at its default 400, the data region is about 875x570 in a maximized window and
860x560 in a restored one. Until 2026-11-14 the shell's minimum of 1488x768 laid every page out
wider and taller than that screen, cutting off the right edge (settings cog, columns) and the
status bar. The shell's minimum is now 1224x600 (record list 400 + splitter + data region 800 +
frame), `FitRestoreBoundsToWorkArea` (`Shell.xaml.cs`) shrinks a saved or default window size to
the work area of its monitor, and the record list may grow until the data region reaches 800
(`AddValueConverter` offset -821). The pages follow these rules:

- Fixed widths only where their sum fits 860 (Capture: 232 + 232 + 320); otherwise star columns
  with the former width as `MaxWidth`, centred by the panel's `MaxWidth` (Sensor, Cloud).
- The analysis toolbar is a WPF `ToolBar` (`AnalysisToolBar`, one item per switch): it stays one
  line, and whatever does not fit moves from the end into its "⋮" overflow menu, which opens upwards
  (`ToolBarOverflowPlacement.OpensUpward`, `CapFrameX.View/Controls`), since below it would cover the
  status bar and the taskbar. The comparison toolbar and the PMD status bars are `WrapPanel`s in
  `Auto` rows: they take a second line instead of cutting off their last items, in every language.
- A row of tiles wraps into an even layout through `WidthToColumnsConverter`
  (`CapFrameX.MVVM/Converter`), bound to the grid's own `ActualWidth` (Info: GPU tiles 4 → 2x2).
- Pages taller than 560 scroll (Info, Capture, Cloud, PMD Analysis panel, Overlay cards, settings
  popup pages including Help); the overlay designer window keeps its editor at 1104x760 inside a
  scroll viewer (`OverlayDesignerControl.xaml`), since the OSD editor's own minimum is 1080x560.
- The page buttons of the colour bar are as wide as their labels.

Check a layout change at this size, maximized and restored, before it ships. Tests:
`WidthToColumnsConverterTest`, `ToolBarOverflowPlacementTest`.

## Overlay editor section headers

MDIX indents every expander header by 24 px (`ExpanderAssist.HorizontalHeaderPadding`, default
`24,12,24,12`). The property is inherited, so `OverlayDesignerControl.xaml` sets `0,12,0,12` once
on the `OsdEditorControl`: every section header of the editor starts where its fields start and
keeps its chevron at the right edge, like the combo boxes. The OSD Controls stay free of MDIX; do
not align these headers with margins. Test: `InspectorSectionHeadersStartWhereTheFieldsStart`.

## Overlay editor slider halos

MDIX draws a halo around a slider's thumb while the pointer is over it or it has the focus: 48 px
around the 18 px thumb, so 15 px past either end of the slider. A scroll area cuts off what leaves it,
and the inspector's ended 6 px right of its fields and at their left edge: at 100 % tile opacity the
halo had a flat right side, at a minimum a flat left one. Every inspector tab's `ScrollViewer` now
reaches the card's edges (margin -12 against the card's padding of 12) and its content keeps 15 px
beside the fields (`OsdEditorControl.xaml`). The fields keep their width and move 3 px to the right;
the scroll bar sits at the card's edge. Do not inset the sliders instead: their tracks end where the
fields end. Keep the three numbers in step when the card's padding or the theme's halo changes. Test:
`OverlayInspectorSliderTest`, which moves every slider of the inspector to both ends in the app's theme.

## Settings that cannot be saved, starts from a temporary folder

A failed write of `AppSettings.json` does not end the app. `JsonSettingsStorage` tries a save four
times; after the last attempt `.Catch` ends that save with `false`, so `WaitForPendingSaveAsync`
(awaited by the window close) completes, and publishes the error on `SaveFailures`, which replays
the latest one to a late subscriber. Before 2026-11-10 the error reached a `Subscribe()` without an
error handler, and Rx threw it on the thread pool: crash reports of the portable version in
`OneDrive\Documents`, where Controlled folder access denied every write (creating a file failed as
"Could not find file"), and in a deleted WinRAR folder. `App` shows the first failure of a session
(`Appxaml_SettingsNotSaved*`, one text for the portable and one for the installed version); the
settings stay in memory and the next change tries again.

An archive program that runs `CapFrameX.exe` from an archive extracts the archive to a temporary
folder and deletes it once it considers the program finished. WinRAR (`%TEMP%\Rar$EXa…`) did so 3 s
after the start while CapFrameX was running: the configuration and captures folders went with it,
and every DLL not loaded yet (`System.Management`, `RAMSPDToolkit-NDD`). `TemporaryFolderStart`
(`CapFrameX.Configuration`) recognizes a folder below `Path.GetTempPath()` (unless TEMP names a
drive root) or below any `\AppData\Local\Temp\`. `App.OnStartup` then explains it
(`Appxaml_TemporaryFolder*`, in the configured language, else in the one of Windows) and exits before
anything is written. Tests: `JsonSettingsStorageSaveFailureTest`, `TemporaryFolderStartTest`.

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
load (crash reports of 1.8.6.2); `SoundManager.GetSoundFilePath` now builds absolute paths. Tests:
`SoundManagerTest`.

## Record list folders

The folder tree of the record list (`RecordFolderTree`, `CapFrameX.View/Controls`) holds the capture
root (`CaptureRootDirectory`) and every folder below it; the observed folder (`ObservedDirectory`) is
the selected one. The root's default is the placeholder `MyDocuments\CapFrameX\Captures`, which
follows the documents folder and the portable mode (`IPathService.ResolveDocumentsPlaceholder`). The
observed folder becomes a full path with the first folder selected in the tree
(`RecordDirectoryObserver.ObserveDirectory`). So the two stop fitting when the settings move to another
PC, user or installation, when the documents folder moves (OneDrive backup), and when the observed
folder is deleted or renamed outside CapFrameX.

`ControlView.BuildTreeView` builds the tree once. Before, `ControlViewModel.EnsureRootDirectory`
replaces a root that is gone by the default captures folder; after, the root replaces an observed
folder the tree does not hold (`ObserveRootDirectory`, a warning in `CapFrameX.log`; the setting takes
the root as it is written, so the placeholder stays one). From 1.8.0 beta (2026-01-12) to 2026-11-20
the method called itself until it found the observed folder and, while the root existed, changed
nothing in between: the stack overflowed a few seconds after every start (issue 485). No crash
report shows it, because a `StackOverflowException` cannot be caught; the Application event log
records exception code `0xc00000fd`. Paths are compared by the folder they name
(`RecordFolderPath`, `CapFrameX.Data`: case, a trailing separator, `/`, `..`). "Observe download
folder" of the Cloud page is the one case in which the root follows: a download folder outside the root
becomes the root (`MoveRootToObservedDirectoryOutside`), as it did up to 1.7.x. Tests:
`RecordFolderPathTest`, `RecordFolderTreeTest`, `ControlViewModelFolderTest`.

## Opening links

The app runs elevated, and `Process.Start` with `UseShellExecute` hands that on to the browser, or to
whatever program a value under `HKCU\Software\Classes` names. So every link goes through `LinkLauncher.Open`
(`CapFrameX.ViewModel`), which has the desktop's Explorer open it, https only, and folders through
`FolderLauncher`. The login throws when no page opened, because it would wait for its redirect forever.
Test: `LinkLauncherTest`.

## PawnIO modules

The sensors reach ring 0 through the signed PawnIO driver (`PawnIO.sys` 2.2.0 in
`source/LibreHardwareMonitorLib/PawnIo/`) and the modules in `Resources/PawnIO/`: the signed binaries of a
release of [namazso/PawnIO.Modules](https://github.com/namazso/PawnIO.Modules). The official driver
loads only modules signed with the release key, so a change of a module waits for a release. Testing an
own build needs the unrestricted driver, and the one of PawnIO 2.2.0 was built without its flag (the
maintainer, 2026-12-01): take 2.0.1 or build it with `PAWNIO_UNRESTRICTED`. The embedded modules are
release **0.2.12** (2026-11-17), byte for byte; only `IntelMSR.bin` differs from 0.2.11. To update,
download the release's `release_<x>.zip`, compare its SHA-256 with the digest GitHub lists, replace the
`.bin` files and record the release here. CapFrameX loads AMDFamily0F/10/17, IntelMCHBAR, IntelMSR,
IntelOOBMSM, Nvidia, RyzenSMU, the four SMBus modules of the DIMMs (`PawnIoMemoryModuleSet`: I801,
PIIX4, NCT6793, IntelSkylakeIMC) and, with the motherboard group (off in CapFrameX), LpcIO and
LpcACPIEC; the others are embedded but never loaded.

`PawnIo.Execute`, and so `IntelMsr.ReadMsr`, returns zeros and no error when the module is not loaded
(no administrator rights) or refuses a call (an MSR off its allow-list, a #GP). Where 0 is a valid
value, read through `ExecuteHr`, for MSRs `IntelMsr.TryReadMsr`.

### DIMMs: BlackSharp.Hardware.Memory over PawnIO

The DIMMs (`MemoryGroup`, `DimmMemory`) come from `BlackSharp.Hardware.Memory` (1.0.4, 2026-12-10), the
successor of RAMSPDToolkit, whose author stopped it with 1.6.4 (README of 2026-12-10). The library
depends on `BlackSharp.Driver`, which carries a kernel driver of its own (HAWK, attestation-signed,
embedded in `BlackSharp.Driver.dll`) and installs it in `DriverDevice.TryOpen`. CapFrameX never calls
that: it hands the library an `IMemorySMBusTransport` over the PawnIO SMBus modules (`PawnIo/Memory`,
adapted from LibreHardwareMonitor's `KernelDriver/PawnIo/Memory` of its pull request 2666). The modules
load in the order I801, PIIX4 port 0, PIIX4 port 1, NCT6793, Skylake IMC; that is the order of the
controllers and so of the slot numbers (controller position × 8 + SPD address − 0x50). Every transfer
holds the system-wide SMBus mutex (`Access_SMBUS.HTP.Method`, `DriverHardwareAccessMutexes`).

Discovery reads the SPD of every module once (`MemoryHardwareProvider.DiscoverMemoryHardware`), without
PMIC telemetry, which needs writes to select the ADC channels, and without a first temperature. After
that only the temperatures are read, by `DimmTemperatureReader`: one word per module and
`TemperatureRefreshInterval` (2 s, the phases spread over the modules), MR49/MR50 of the SPD5118 hub on
DDR5, register 5 of the JC-42.4 sensor on DDR3 and DDR4. The library's own refresh writes the page
register MR11 before every DDR5 temperature, a second transfer, although the hub registers do not depend
on the page. The identifiers are those of the RAMSPDToolkit versions: `/memory/dimm/<slot>`, the
temperature's index is the slot, the capacity's 15 on DDR5 and 18 otherwise, the name
"<vendor> - <part number> (#<slot>)". The library would write its errors to
`%LOCALAPPDATA%\BlackSharp\Logs`; `MemoryGroup` switches its log off and writes the controllers and
modules to CapFrameX.log (`Memory: …`).

DDR4 modules share one SPD page (EE1004): a write to SPA0 (0x36) or SPA1 (0x37) switches every module on the
bus. The library selects the page for every SPD read and never selects page 0 again, and the part number lies
on page 1, so every discovery leaves page 1 selected. Its memory type detection reads byte 2 without selecting
a page; on page 1 that is byte 258, and nothing was found. The library recovers (it recognizes upper-page data,
reads the page from the Read Page Address 0x36, which does not acknowledge on page 1, and selects page 0) only
through `IMemorySMBusReceiveByteTransport`, which the PawnIO transport lacked until 2026-12-17: only the first
start after a power cycle found DDR4 modules, every later one logged "no DIMM found on the SMBus
controllers". `TryReceiveByte` is an `ioctl_smbus_xfer` with protocol 1 (`I2C_SMBUS_BYTE`, read, no command
byte), which the i801 and PIIX4 modules support and NCT6793 refuses. The page stays selected until the next
power cycle, and another program that reads the SPD without selecting a page would read the upper half, so
`MemoryGroup.Discover` selects page 0 again after the discovery on every controller with DDR4 modules
(`PawnIoMemorySMBusTransport.SelectFirstSpdPage`, a write to SPA0). DDR5 selects its page through the hub
register MR11 and was never affected. Tests: `PawnIoMemorySMBusTransportTest`
(simulated i801 and AMD PIIX4 buses with two DDR4 modules, the NCT6798 beside the i801; PIIX4 reads the SPD
without block reads; `IPawnIoModuleDevice` is the seam, and
`MemoryGroup.CreateProvider` the discovery options the group uses).

Checked on the development PC (9800X3D, 2 × G.Skill DDR5 in slots 1 and 3, 2026-12-12): the same names
and identifiers as with RAMSPDToolkit, 39 °C, a temperature read 0.6 to 0.7 ms (at most 1.2 ms), no
HAWK service and no BlackSharp log folder. The discovery takes 634 ms instead of about 0.4 s: the library
reads the whole SPD at discovery, and PIIX4 transfers at most a word, so a DDR5 module costs 512 reads.

Vendor names come from the library's JEP106 table, generated from JEP106BP and kept internal:
`JedecManufacturerTable` binds it by name and adds the seven entries the table lacks against
RAMSPDToolkit's (JEP106BN), Silicon Power among them; all have long names. `ManufacturerBrandResolver`
resolves SMBIOS module IDs through the same table. A library update that renames the table or adds one
of the seven fails `JedecManufacturerTableTest`. Tests: `DimmMemoryTest`, `DimmTemperatureConversionTest`,
`JedecManufacturerTableTest`, `ManufacturerBrandResolverTest`.

### Intel performance limit reasons

`IntelCpu` shows the status bits of MSR_CORE_PERF_LIMIT_REASONS (0x64F, package scope) as eleven factor
sensors, 1 while the reason holds the cores below the frequency the OS asks for and 0 otherwise, like
the NVIDIA GPU limits: "CPU PROCHOT Limit", "CPU Thermal Limit", "CPU Residency State Limit", "CPU
Average Thermal Limit" (running average thermal limit), "CPU VR Thermal Limit", "CPU VR Current Limit"
(VR TDC), "CPU Electrical Limit" (EDP and other electrical limits), "CPU PL1 Limit", "CPU PL2 Limit"
(PL2/PL3), "CPU Max Turbo Limit" (multi-core turbo ratios) and "CPU Turbo Attenuation Limit"
(`IntelPerfLimitReasons`, pure). The layout is the Skylake one of the SDM, Vol. 4; `IsSupported` lists
the client processors from Skylake to Nova Lake by CPUID model, while Haswell and Broadwell (other
meanings of bits 4, 5, 8 and 9), the Atom SoCs (Goldmont: Max Turbo at bit 11) and the servers get no
sensors. The log bits (status + 16) stay set until software writes 0 to them, which the module does not
allow, so they are not read. IntelMSR allows the read from 0.2.12 on: with an older module, on a
processor without the register and without administrator rights the probe at the start fails
(`TryReadMsr`) and the sensors do not exist, instead of reading 0. They take the factor indices 0 to 10
(`FirstSensorIndex`: behind "Memory Gear" only if that ever sits below 11), are neither logged nor shown
by default, are read only while one of them is in use, and keep their whole name as overlay group
(`SensorOverlayEntryFactory.GetGroupName`; the GPU limits read "GPU PL" and "GPU TL"). Every language
has a phrase for each name. The ring's MSR_RING_PERF_LIMIT_REASONS (0x6B1) is readable from 0.2.12 on
too, but not shown. Checked on the Core Ultra X7 358H (Panther Lake, model 0xCC) of the development PC
on 2026-12-07, once per second for 30 s: with every logical processor busy "CPU PL2 Limit" alone read 1
while the package power stayed at 20.0 W and the cores fell from 4.5 to 2.5 GHz; at light load "CPU Max
Turbo Limit" came and went; without administrator rights no sensor was created. Tests:
`IntelPerfLimitReasonsTest`.

## Tick counts since .NET 11

On Windows, .NET 11 takes `Environment.TickCount` and `Environment.TickCount64` from
`QueryUnbiasedInterruptTime`, which leaves out the time the system was asleep; kernel32's
`GetTickCount`/`GetTickCount64` still count it. Under .NET 10 both were the same; on the development
PC on 2026-11-15 they were 16.8 days apart. `Environment.TickCount*` is fine for intervals measured
only in managed code. A value compared with a native tick needs the native clock: the hook's and the
Vulkan layer's shared-memory stamps (heartbeats, `LastVulkanPresentTickMs`) through
`HookStatusProbe.CurrentTickCount`, `KBDLLHOOKSTRUCT.time` and `GetMessageTime` through
`HotkeyLatency.NowTick`. With `Environment.TickCount*` there, the frame-generation tile values stay
empty after a standby (the hook heartbeat looks days old) and every hotkey latency is wrong.

## Configuration Files
- User settings: `%appdata%/CapFrameX/Configuration/AppSettings.json`
- Overlay config: `%appdata%/CapFrameX/Configuration/OverlayEntryConfiguration_(0/1/2).json`
- Record index: `%appdata%/CapFrameX/Configuration/RecordInfoIndex.json` — the metadata of the
  record files read so far, keyed by path, size and write time (`RecordInfoIndex`), so a record
  folder is listed without reading its files again. Deleting it costs one full read of the folder.
- Staged update packages: `%appdata%/CapFrameX/Updates` (portable mode: `<appdir>/Updates`)
- Build version: `version/Version.txt`
- Release channel (`release` or `beta`): `version/Channel.txt`

`version/Version.props` validates both values and generates the executable's version and
release-channel assembly metadata. The update UI uses only the catalog configured through
`UpdateCatalogUri`; the former GitHub `Version.txt` web check has been removed.

Versions have four significant components (`major.minor.patch.build`). The update catalog v2
groups every package into the Release or Beta channel and preserves the fourth component during
comparison, rollback and display. The MSI project maps patch/build monotonically into MSI's
three-component ProductVersion while the app and bootstrapper retain the full version.

## NuGet Package Issues
Pinned versions in `source/Directory.Packages.props`; leave them out of package updates:
- WiX `6.0.2` (see "Prerequisites").
- MaterialDesignThemes and MaterialDesignColors `5.2.1`: 5.4.0 caused rendering errors in the UI
  and was rolled back on 2026-11-03. Keep both packages on the same version.

If package conflicts occur, run in Package Manager Console:
```
Update-Package -reinstall
```
