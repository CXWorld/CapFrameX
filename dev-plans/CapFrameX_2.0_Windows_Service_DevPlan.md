# CapFrameX 2.0 Windows Service - Development Plan

Last updated: 2026-12-23

> **Requirement:** the Windows service **always runs with administrator rights**. It continues to use
> **PresentMon** (ETW) for presents and **PawnIO** for low-level hardware access.
>
> Structure, platform ports and the shared core are defined in
> `CapFrameX_2.0_Service_Architecture_DevPlan.md`. This plan covers the top-level folder
> `CapFrameX.Service.Windows/`.
>
> **Shared core:** API, contracts, capture state machine, records, analysis, database and the demand
> registry live in `CapFrameX.Service.Shared/` and are referenced, never copied. This folder holds
> only the elevated host (composition root) and the Windows implementations of the platform ports.
> `CapFrameX.Service.Windows.sln` includes the shared projects; nothing here references
> `CapFrameX.Service.Linux`.

## 1. What needs the elevation

| Component | Why elevated |
|---|---|
| PresentMon | real-time ETW session (`Microsoft-Windows-DxgKrnl`, DXGI, D3D9, Win32k providers) requires administrator or `Performance Log Users` + provider ACLs; CapFrameX has always used administrator |
| PawnIO | opening the PawnIO device and loading the signed modules (MSR, SMU, Super I/O, IMC, OOBMSM) |
| In-game hook injection | `OpenProcess` with `PROCESS_VM_WRITE \| PROCESS_CREATE_THREAD` on games that themselves run elevated or are started by elevated launchers |
| Vulkan layer / RTSS interplay, target detection of elevated games | process queries across integrity levels |

Consequence: there is no unelevated mode and no degraded start. If the process finds itself without
an elevated token it logs, reports nothing on the API and exits with a distinct exit code the host
turns into a "repair installation" prompt (section 2.3).

## 2. Process model

### 2.1 Elevated process in the interactive user session - not a session-0 Windows service
When this was written `Program.cs` called `UseWindowsService()`; `Service.Installer` still installs the API as an
auto-start `LocalSystem` service. "Runs with admin rights" is satisfied by that, but the model does
not fit what the service has to do once the 1.9.1 code is merged:

| Needs the interactive session | Problem in session 0 |
|---|---|
| Hook compatibility channel `Local\CfxOsdHookCompatibilityV2_{pid}`, OSD shared memory, RTSS shared memory | `Local\` kernel objects are per session; a session-0 process does not see the game's objects without `Session\<n>\` paths and matching ACLs, per session, per fast-user-switch |
| Hook-free overlay (DirectComposition topmost window, `OsdHost`) | session 0 has no interactive desktop |
| Global hotkeys (`RegisterHotKey`, low-level keyboard hook) | bound to the desktop of the calling thread |
| Capture directory `Documents\CapFrameX\Captures`, `%appdata%\CapFrameX\Configuration`, portable mode | `LocalSystem` resolves these to the system profile; every path would need impersonation or explicit user resolution |
| Sounds, tray icon, toast notifications | no UI in session 0 |
| Injection into the user's game | cross-session injection works but adds a class of failures the current, verified injection path does not have |

A session-0 service plus a user-session agent would solve this with two processes and an extra IPC
hop for every frame-adjacent operation. **Recommendation:** one elevated process **in the user's
session**, which is exactly what CapFrameX 1.x is today (`requireAdministrator` manifest) minus the
UI.

**Decided 2026-09-20 - the Windows "service" is a console application that is started headless.**
It is not a Windows service in the SCM sense: no `ServiceInstall`, no `UseWindowsService()`, no
session 0. In this plan "service" names its role (the backend the frontend talks to), not the
Windows service mechanism.

- Project: `OutputType=Exe`, ASP.NET Core generic host, `requireAdministrator` manifest. The same
  shape as `CapFrameX.Service.Linux`, which is a console application too - one mental model, and
  `dotnet run` / F5 with log output on stdout and Ctrl+C shutdown work during development on both
  platforms.
- **Two ways in, decided by the launcher, not by the program.**
  - *Default:* the **frontend starts first** and starts the service (2.2). It is launched headless,
    so no console window appears, and the frontend supplies the session token it will then use.
  - *Standalone:* the service is started on its own - a shortcut, a terminal, a debugger - and
    then behaves like the console application it is: the console stays, logs go to it, Ctrl+C stops
    it. This is the diagnostic path, and it is the reason the project is `OutputType=Exe`.
  A frontend that starts later finds the already-running service through `GET /api/health` and
  picks up its token from the runtime file (2.4) instead of starting a second instance.
- **Headless start:** a console-subsystem process gets a console window whenever it is started
  without an attached console, so the window is suppressed by *how* it is launched, not by the
  program:
  - from the scheduled task (2.2): the task action is
    `conhost.exe --headless "<install dir>\service\CapFrameX.Service.Windows.exe" --background`, which runs a
    console application without creating a window. `conhost.exe` by its full path: a task takes the user's
    environment, where any program can set another `%SystemRoot%`. It passes the arguments on, but **not the exit
    code**, it always ends with 0 (tried on 2026-12-23), so the host cannot learn from the task why the
    service did not come up (2.3);
  - from code (tests, tools): `CreateProcess` with `CREATE_NO_WINDOW`.
  The program itself does not call `FreeConsole`/`ShowWindow` - hiding an already created window
  flickers. W1 verifies that no window flashes at logon and on demand start, including with
  Windows Terminal set as the default terminal; if that cannot be made reliable, switching the
  project to `OutputType=WinExe` is a one-line fallback that changes nothing else.
- A console application can still own UI-less Win32 resources: the tray icon and `RegisterHotKey`
  need a message loop. The hotkeys have a thread of their own without a window; the icon and the end of
  the session have one hidden window on another (`ServiceWindow`). It is a **top-level** window that is never
  shown, not a message-only one, as this plan said before: "TaskbarCreated" and `WM_ENDSESSION` go to
  top-level windows alone. And it is needed without an icon too: a console application that has loaded
  `user32.dll` gets no console signal at logoff and shutdown.
- Logging: a file always (`ServiceLogFile`: `%LOCALAPPDATA%\CapFrameX\Logs\CapFrameX.Service.log`, five of
  five megabytes, each line written at once); the console only when somebody reads it, which `--background` denies.
  Nobody may read a console the service writes to: the logger waits for its reader once its queue is full.
  The framework's own choice of loggers is taken out, the event log of Windows with it, where warnings stood
  under the source ".NET Runtime". A crash still gets its entry there, from the runtime.
  Stdout/stderr are not a channel to the host - everything goes through the API.
- **No token in a log.** The two streams carry it in their address. `Microsoft.AspNetCore` speaks from Warning on
  in both hosts, the category that writes addresses by its full name, so that no more general setting brings it
  back; and the file is searched for the token and for every other `access_token=` before a line is written.
- Shutdown: `POST /api/app/shutdown`, tray "Exit", Ctrl+C when run interactively, the console closed, logoff
  and shutdown - all through the generic host's graceful stop, so PresentMon, the OSD/hook and PawnIO are
  released in order (2.3).

### 2.2 Getting elevated without a UAC prompt on every start
The desktop host is a CEF application and must stay at medium integrity (Chromium's sandbox and
GPU process are not designed for an elevated browser process). So the host cannot simply be the
parent of the service.

- Adopted with the headless-console decision: the installer registers a **scheduled task**
  `CapFrameX Service`:
  principal = the installing user, **run level `Highest`**, triggers = "at log on" (optional,
  controlled by the autostart setting) + on demand, "allow start on demand" = true, no time limit,
  single instance (`IgnoreNew`), action = `conhost.exe --headless` + the service executable (2.1).
  The legacy app already uses this mechanism for its autostart (`ColorbarViewModel`,
  `TaskRunLevel.Highest`, `LogonTrigger`; creation in `InstallerCustomActions`), so it is proven on
  the user base.
- The frontend starts the service with `ITaskService::Run` on that task - this is the default
  path, and the only one a normal user ever sees. A user who is a member of
  Administrators can start their own highest-run-level task on demand **without a UAC prompt**; the
  one UAC prompt happens at install time.
- **Built on 2026-12-23** (`ServiceTask`, `Windows.Platform/Lifecycle`). Besides the above: normal priority, runs on
  battery, 20 s after the logon - what 1.9 learned. The service's own program registers and removes it:
  `--register-task` (keeps a chosen start at logon, so an update can call it), `--register-task --autostart=on|off`,
  `--remove-task` (only a task that starts this very program). Its manifest brings the one prompt. Exit code 5
  and a sentence say why not. No switch and no route takes a path.
- **Only from a folder that takes administrator rights to change** (`ProgramFolder`). On another, any program of the user could
  put itself in the service's place and would be administrator with the next start, without a prompt. Every folder from the drive
  down, and every file and folder of the installation, has to belong to SYSTEM, Administrators or TrustedInstaller and to be
  writable for nobody else; no links, a fixed drive.
  - **A difference to 1.9**, which registers its autostart from anywhere: a portable copy in a folder of the user's cannot start
    with Windows. The settings show the switch grey with the reason.
  - **For the installer (W2):** a second drive gives "Modify" to everybody in every new folder. An installation there gets
    the task only if the installer sets the folder's permissions itself, and every folder's on the way that it creates.
- **Half closed: the environment.** The folder is not enough. A task takes the variables of the user, which any of his programs can set
  in the registry without a prompt, and .NET looks at some of them before the program's first line. What gets in that way gives away by
  another door what the check of the folder keeps. 1.9's autostart has the same doors.
  - *Closed since 2026-12-23:* the DLL that `DOTNET_STARTUP_HOOKS` names. It ran in the service, tried without administrator rights;
    with `StartupHookSupport` off, in every build but Debug, it does not (`ServiceProgramTests`, on the built program).
  - *Open:* the variables of the profiler (`CORECLR_ENABLE_PROFILING`, `CORECLR_PROFILER_PATH`) and `DOTNET_ROOT`, which says where the
    .NET host itself is. Both are read before any setting of the program, so nothing in the service can close them. By .NET's
    documentation, not tried here.
  - *The full answer* is a small native program that the task starts instead of `conhost.exe`: it leaves the variables of .NET out,
    starts the service without a window and passes on its exit code. **It is the owner's decision**, before an installer registers the
    task. That the Task Scheduler hands the variables over is known of other tasks; `Test-ServiceTask.ps1 -ProbeEnvironment` shows it.
- The service executable additionally carries a `requireAdministrator` manifest, so a direct start
  (debugging, broken task) prompts instead of running unelevated.
- `Service.Installer`: the `ServiceInstall`/`ServiceControl` elements for the CapFrameX API are
  replaced by the task registration (custom action, removed again on uninstall). The Benchlab/PMD
  service keeps its own `LocalSystem` service - it is a separate vendor component.

### 2.3 Lifecycle
- Single instance: an open file in the runtime directory (`ServiceInstance`, both platforms), not a mutex named after the
  program. That directory is what two services must not share: the second would replace the token and the port of the first.
  So a portable copy runs beside an installed service, and two sessions of one user get one service. A second start
  ends with exit code 4 before it writes anything and says where the first one answers.
- The service owns the **tray icon** (it is the long-lived process; capture and overlay keep
  working with the UI closed). Tray actions: open UI (starts/activates the host), start/stop
  capture, overlay on/off, exit. Each goes the way of the API and the hotkeys (`ServiceMenu`, shared), and looking at the menu
  leases nothing and creates nothing. "Open" is grey until W3 brings something to open.
- Host start sequence: check `GET /api/health` -> if absent, run the task -> poll health with
  backoff (budget 5 s) -> on failure show a diagnostic page: task missing / task disabled / exit
  code "not elevated" / port in use, each with a repair action. **For W3:** the exit code does not come through
  `conhost.exe` (2.1). Without another starter the host has to read the last lines of the service's log.
- Exit: UI "Exit" asks the service to stop via API (`POST /api/app/shutdown`), which stops capture,
  terminates PresentMon, releases the OSD/hook, disposes PawnIO, then exits. Closing the window only
  closes the host.
- The end of the session: Windows gives a program five seconds and allows no console application to ask for more. The
  service asks to be told first (`SetProcessShutdownParameters`), before its PresentMon and the console host. A running
  capture is stopped, waits for the first frame from after the stop - a second at most, instead of the usual two and a half -
  and is written before anything it needs goes. Then everything as above; the answer to Windows waits for it, 4.8 s at most.
- Updates: keep the 1.9.1 model - `UpdateInstaller.TryStartPendingUpdate` runs at **service**
  start before anything is initialised; the installer replaces host, service and CEF runtime
  together, so the host is asked to close first.
- Standard (non-administrator) users are not supported, as in 1.x. Document it; do not build an
  over-the-shoulder elevation path.

### 2.4 Who owns the session token

The token authenticates the frontend to an elevated service, so both start orders have to end with
the frontend knowing it - without ever putting it on a command line, where any process could read
it from the process list.

- **Frontend starts the service** (default): the frontend generates the token and passes it in the
  child process environment (`CAPFRAMEX_SERVICE_TOKEN`). It never touches disk in this direction.
- **Service starts alone**: it generates its own token.

In both cases the service writes the token to `<runtime directory>/service.token` restricted to the
current user - Windows: an ACL with that user only, inheritance disabled; Linux: mode `0600` under
`$XDG_RUNTIME_DIR`. The file is rewritten on every start and deleted on shutdown, so a stale token
cannot authenticate anything. A frontend that did not start the service reads it there.

This is deliberately not a strong secret: any process of this user can read the file, exactly as it
could read the environment of a process it owns. Its job is to keep out *other* users and *web
pages*, which is what the privilege boundary of section 4 needs.

## 3. Components (all under `CapFrameX.Service.Windows/src/`)

| Project | Source | Work |
|---|---|---|
| `Windows.Capture` | today's `Service.Capture` (PresentMon 2.4.0, fixed column indices, `ValidLineLength = 27`) | re-base on the PresentMon integration of merged 1.9.1 (`CapFrameX.PresentMonInterface`): newer metrics (animation error, PC latency, frame type), process list handling, the hook-free feed diagnostics. Replace fixed column indices by header-based mapping. Implements `IFrameSource`; the column -> `FrameSample` mapping is the only place that knows PresentMon. |
| `Windows.Telemetry` | today's `Service.Monitoring` (LHM port, PawnIO modules as embedded resources, NVAPI/NVML, ADLX, IGCL) | implements `ITelemetrySource` incl. the well-known metric mapping; sensor configuration persisted through shared settings. PawnIO driver presence/version check at start -> capability `telemetry.lowlevel` with a precise reason (driver missing, blocked by HVCI policy, version too old). The three native DLLs (`CapFrameX.Hwinfo`, `.IGCL`, `.ADLX`) stay vcxproj and are staged next to the host. Honour the ADLX shutdown order that fixed the exit crash in 1.9.1. |
| `Windows.Input` | today's `Service.Input` (complete, 37 tests) | implements `IHotkeyBackend`; stage 2 of the hotkey modernisation (`RegisterHotKey`) lands here, not in the legacy app |
| `Windows.Overlay` | 1.9.1: `CapFrameX.OSD.Integration`, `HookOverlayManager`, compatibility probing, `OsdOverlayBridge`, Vulkan-layer registration checks; (today's `Service.Overlay`, the RTSS data provider, is `Windows.RtssDataProvider`) | implements `IOverlayBackend`. Moves as-is first; the learned-profile store, stage ladder and diagnostics keep their behaviour and log lines. Overlay plan O2-O3 builds on it. |
| `Windows.Pmd` | `CapFrameX.PMD`, Benchlab artefacts under `misc/` | capability `pmd`; serial access needs no elevation but lives here for one process model |
| `Windows.Platform` | new | `IAppPaths` (Known Folders, portable mode per `PORTABLE_MODE.md`), `ITrash`, `ISystemInfoProvider` (built 2026-12-23 in a project of its own, `Windows.SystemInfo`), `IPrivilegeInfo`, `IPlatformLifecycle` (mutex, tray, task registration) |

Placement rule: if a piece of code would work unchanged on Linux, it does not belong in this folder
but in `CapFrameX.Service.Shared` behind a port.

Reuse rule: legacy projects that target `netstandard2.0` or the services' framework are
**referenced**, not copied (`CapFrameX.Statistics.NetStandard`, `CapFrameX.Data.Session`,
`CapFrameX.OSD.Integration`). WPF-bound projects are not
referenced; where they have what the service needs, their files are compiled in from where they lie: the overlay's (5.1), and those of
`CapFrameX.SystemInfo.NetStandard`, which hangs on `CapFrameX.Contracts` and with it on WPF and a second LibreHardwareMonitorLib. The services therefore follow the .NET version of the legacy tree:
1.9.3 moved it to `net11.0`, and the services moved with the 1.9.3 merge.

## 4. The elevated service is a privilege boundary

An elevated process that takes commands over loopback from a medium-integrity client is a
confused-deputy risk: anything the API lets a caller do, any medium-integrity program of that user
can do **as administrator**. The token (below) is readable by those programs by design - it
authenticates "a program of this user", it cannot do more. So the defence is the shape of the API:

1. **No endpoint accepts an executable, DLL, driver or script path.** PresentMon, the hook DLLs,
   the Vulkan layer, PawnIO modules and updater packages are resolved from the installation
   directory only, and verified (Authenticode for binaries, the existing SHA-256 check for update
   packages) before use.
2. **File operations are limited to data roots** (capture directory, config directory, export
   target chosen through the host's native dialog). Paths from the client are canonicalised and
   must stay inside a root; no reparse-point traversal; delete = recycle bin and only for files the
   record index knows.
3. Changing a data root through the API is allowed, but the new root must not be inside
   `%WINDIR%`, `Program Files*` or another user's profile.
4. **No generic primitives**: no "run", no registry endpoint, no raw MSR/port endpoint - PawnIO is
   used by the telemetry code only; nothing exposes it.
5. Injection targets are chosen by the service's own detection logic; the API can select among
   detected candidates by pid, never inject into an arbitrary pid/path supplied by the client.
6. Kestrel binds `127.0.0.1` only; `Host` header must be `127.0.0.1:<port>`/`localhost:<port>`
   (DNS-rebinding), `Origin` must be the app scheme, token required on every route (UI plan 5.1).
7. Token hand-over: generated per service start, written to
   `%LOCALAPPDATA%\CapFrameX\run\service.token` with an ACL for the user only, deleted on exit. The
   host reads it and injects it into the page. Rotate on every start; never log it.
8. A threat-model review of the route list is a release gate for every milestone that adds mutating
   endpoints.

Follow-up to evaluate (not for M0-M2): a named pipe with an ACL as transport for the host's
requests instead of TCP, which removes the browser-reachable surface entirely.

## 4a. On-demand operation (issue #396)

The Windows service implements the on-demand policy of the architecture plan, section 8. Windows
specifics:
- **PresentMon** runs only while a frame-source lease exists (capture armed, an overlay module that
  shows frame metrics, a live view). No lease -> no PresentMon process, no ETW session.
- **PresentMon's trace session is ours alone** (since 2026-12-23): `CapFrameXService-<port>`, not the default "PresentMon" that 1.x
  uses. Under one name whoever starts ends the other's, in both directions. So a 1.x beside the service costs nobody their frames: both
  PresentMons run, the list and the capture of the service go on, and only its overlay stands aside (section 5.1). Where the session
  ends all the same, the source says so (`Availability`), a running capture ends with what it has, and PresentMon is started again after
  1, 5, 15, 60 and then every 300 seconds, from the first again after two steady minutes.
- **The end of the service** ends the open event and live streams with `ApplicationStopping`; the web server waits thirty seconds for every
  answer that is still being written. No `StopAsync` may give up on a cancelled token: it says that the host's patience is over, not that
  hotkeys and sessions may stay.
- **PawnIO**: the device is opened and modules are loaded on the first lease of a sensor that needs
  them and released after the grace period. Sensors served by NVAPI/ADLX/IGCL or plain Windows APIs
  do not touch PawnIO. The service is elevated regardless (requirement); what is on demand is the
  driver use, not the privilege.
- **Overlay stack**: `cfx_osd_core`, hook injection and the compatibility probing start with an
  active overlay profile, not with the service.
- Native wrappers (ADLX, IGCL, Hwinfo) load with their first sensor lease - and unload in the order
  that fixed the ADLX exit crash.
- Lightweight modes are UI configuration (UI plan section 4a); the lightest state - service + tray +
  hotkeys, no CEF host - is the default after logon autostart.

## 5. Work packages

| WP | Deliverable | Acceptance |
|---|---|---|
| W1 | **Built 2026-12-23**, the task and the icon not yet run on a PC (`tools/Test-ServiceTask.ps1`). `CapFrameX.Service.Windows` host as console application: manifest, elevation self-check, single instance, log file, tray + hotkey message loop, shutdown endpoint, session end, autostart as a setting; headless start via the task | starts elevated via the task without UAC and **without any visible window** (logon and on demand, Windows Terminal as default terminal included); unelevated start exits with the documented code |
| W2 | Installer: scheduled-task registration replaces `ServiceInstall`; uninstall removes it; upgrade from a build that installed the Windows service removes that service | clean install, upgrade and uninstall verified on Windows 11 |
| W3 | Host <-> service start sequence and diagnostic page (2.3) | every failure mode in 2.3 reproduced and shown with its repair action |
| W4 | Privilege-boundary rules of section 4 in `Service.Api` + tests (path canonicalisation, Host/Origin, token) | negative tests green; route review signed off |
| W5 | `Windows.Platform` ports | conformance suite green with real Windows ports |
| W6 | `Windows.Capture` re-based on merged 1.9.1 PresentMon integration, `IFrameSource` | integration tests against `vkcube` (the 1.9.1 `Integration` category, elevated) pass; metric capability flags correct |
| W7 | `Windows.Telemetry` as `ITelemetrySource`, PawnIO capability reporting, well-known metrics | sensor values match 1.9.4 on the same machine (the hardware code is a copy of `source/LibreHardwareMonitorLib`, in step with `release/1.9.4` since 2026-12-18; `tools/sync-hardware-copy.py check` says whether it still is); no exit crash (ADLX) |
| W8 | `Windows.Input` as `IHotkeyBackend` | capture start/stop by hotkey with the UI closed |
| W9 | `Windows.Overlay` (1.9's way into the game as the service's overlay backend, in slices: 5.1) | hook-free, DXGI hook and Vulkan layer paths verified in one title each; learned profiles keep working |

Order: W1-W5 belong to the UI plan's M0/M1 (W1 + W4 replace the generic "token auth" part of B1),
W6-W8 are M2, W9 is M3 together with the overlay plan.

### 5.1 W9: the overlay in the game (planned 2026-12-22)

**What exists.** The service already chooses the design, binds and composes its values, knows the target and
the hotkey, and stores size and position (`OverlayCoordinator`, `OverlaySession`). It hands all of it to
`IOverlayBackend`; on Windows that is `UnavailableOverlayBackend`. W9 is a backend, not a second overlay
service: nothing of 1.9's rows, tile store, source binder or telemetry service is needed.

| `IOverlayBackend` | 1.9's way into the game |
|---|---|
| `ApplyAsync(template)`, `PublishValuesAsync(values)` | `HookDesignChannel` (`Global\CfxOsdDesignV1`, 1 MiB each); hook-free: `OsdHost.ApplyDesignJson` |
| `SetTargetAsync(pid)` | the target of the design and metrics channels, once 1.9's `HookTargetPolicy` allows the process, and the renderer's (`IInGameRenderer`) |
| `SetVisibleAsync` | the renderer's switch, for the hook `HookVisibilityChannel`; a hide also withdraws design and target, since the Vulkan layer reads no visibility |
| `SetOptionsAsync` | `HookPlacementChannel`; zoom and scaling with the resolution in the flags of `HookMetricsChannel`, whose entries stay empty |
| `State` | `HookOverlayStatus`, mapped onto `OverlayDelivery` with its detail |

**The code is linked, not copied.** `Windows.Overlay` compiles 1.9's files from `source/` by `<Compile Include>`,
as the OSD repository does for its design model, so a fix of the 1.9 line arrives with its merge. Each slice links what it
uses: 59 files, 14,574 lines since W9.5, and no more for W9.6 (the five channels, the target policy, the Vulkan probes, the check of the layer's
registration, the manager with its injector, evidence, stage ladder and learned profiles, the status, what tells of the frame generation, how the hook-free window hides, its log and the displays, and what
`CxLang` names, with the English catalog alone), the Interop DLL and `CapFrameX.Extensions.NetStandard`. Two stand-ins of the service's own complete
them: an `IAppConfiguration` with the three members they read instead of 214, and a `HookProfileReportService` nobody has an instance of (2.0 uploads
no profile reports for now). Left out: `OsdOverlayBridge`, the metrics, frame time and design publishers and everything
about rows and designs; the backend replaces them. The linked files have no nullable annotations, so the project leaves them off and its own files
switch them on.

**Who draws is a part of its own** (`IInGameRenderer`: target, switch, status). The backend publishes; the renderer says where
and whether it may.

**One judge per game** (W9.3, `InGameRenderer`). The renderer is 1.9's `HookOverlayManager`, and nothing beside it decides what kind of game
the target is. The manager knows both ways already: DXGI gets the hook unless the layer presents there, "Vulkan" gets nothing injected and the layer's
routes tried. The layer needs nobody to do anything, so W9.2's renderer for it is gone; what the layer says is only put into words. One thing the
manager cannot see is told to it: PresentMon calls a Vulkan game "Other" where the driver presents without DXGI. Where the layer
saw a picture of that process lately, its frames reach the manager as "Vulkan" (`FrameRowFeed`). 1.9 reads "unsupported" there while its layer draws.

- *Frames* come once, see below. The manager takes them as rows of text; there is one per runtime, so nothing is allocated for a frame.
- *Lifetime.* The manager is made when a design becomes active and disposed when none is: process watcher, early injection, status timer and
  the visibility event with it. A second one in the same process works; it finds the hook in the game and goes on with it. Making it takes 7 ms without
  administrator rights. With them it subscribes to WMI as well: the first design of a service took 1.8 s to be accepted, beside the hardware detection, against 1.0 s before
  there was a manager; every call after that took 6 to 18 ms, the end of the design included.
- *Switched off is not ended.* A design that is active and hidden keeps the manager, as 1.9 does, so a game that starts meanwhile gets the hook at
  its start and not in the middle of a match, where its frames are read for something else (the capture hotkey does).
- *A game that runs already.* 1.9 leaves a game alone that ran before its renderer was switched on and has another overlay in it (Steam's, RTSS): that ended a game
  once with a lost graphics device. The manager compares with the moment it was switched on, which here would be every new design. `LateEntry` asks the same question
  instead, with three exceptions: games older than the service, games that have the hook already, and games that draw through the layer.
- *What it learns* lies in `OverlayHook` below the folder for settings, with the user's own `HookCompatibilityProfiles.xml`. The folder for settings is
  the same as 1.9's, and 1.9's learned file in it is neither read nor written. **For the owner:** taking it over once would be a copy of a few lines, since the format
  is the same. It would be worth little: an entry of another hook build is verified again anyway, a way that works is found within seconds, and only titles whose way
  needs the hook at their start cost one restart (1 of 17 entries on the development PC). Not done.
- *The injected copy* is 1.9's, folder included (`%LOCALAPPDATA%\CapFrameX\hook`). Each version removes the copies of the other there that no
  game holds, and makes its own again when it needs it.

| What the manager says | `OverlayDelivery` | Text |
|---|---|---|
| injecting, injected, initializing | `Waiting` | on its way into the game |
| probing | `Waiting` | tries ways to draw, "2 of 4" where there are several |
| restart pending | `Unreachable` | found no way yet, tries another one at the next start: restart the game while CapFrameX runs |
| injection failed, every way failed, hook error | `Failed` | the reason, without 1.9's process number and its word on what follows |
| a foreign presenter, nothing left to try | `Failed` | the frame generation, by name, shows the pictures itself |
| another overlay in a game that ran before (`LateEntry`) | `Unreachable` | names the module; restart the game |
| Direct3D 9 | the window above the game stands in | says so |
| the hook sleeps for 8 s | `Unreachable` | an older CapFrameX's overlay is in the game; restart it |

**The frames come once** (W9.4). The capture subscribes to the frames of the target (`CaptureOrchestrator`), and whoever needs them listens there: the
capture itself, the overlay's numbers, and since W9.4 the backend, by `IOverlayBackend.OnFrame` for as long as a design is active. Listening asks for nothing: PresentMon runs
because an overlay is shown, a capture hotkey is registered or a view is open, and never because a hidden overlay would like to hear of it. In the
backend a frame goes to the manager's rows and into the ring, without the backend's lock, which is held while a game is examined. On Linux nobody listens.

**Charts of display times** (W9.4). Hook and layer draw their charts from the presents they see; only PresentMon knows when a picture reached the
display. By 1.9's rule (`HookGraphSource`) a design with a chart, a line or a stutter threshold of `displaytimes` draws PresentMon's frames instead, all its
charts do, from the ring `Global\CfxOsdFrametimesV1` (`FrameRing` around 1.9's `HookFrametimeChannel`); the metrics header says so.

- *Delay.* PresentMon's frames come late and in waves, so the renderer plays them back with a delay. It is told 1.9's default of 2,500 ms; its own is 500 ms.
  1.9 has a setting for it, the service has none.
- *Through a hide* the ring stays, and gets the frames as long as they come for another reason. A chart that is shown again is full at once.
- *Another game* gets a ring of its own, also where the target changes while the overlay is hidden: a record does not say whose frame it is.
- *Every frame counts*, also both of a pair by frame generation, which begin at the same time. 1.9's bounds decide what is no frame; one that never
  reached the display has no display time.

**The window above the game** (W9.5, `HookFreeRenderer`). 1.9's hook-free overlay for a scene: `OsdHost` gets the template, the values and the frames the backend has
anyway. It is no `IInGameRenderer`, since nothing of it is in the game and none of the shared memory is used.

- *Who chooses.* The backend, in one place (`TakesWindow`): it alone knows the judgement of the target, what its pictures say and what the user
  wants. The window stands in where nothing of CapFrameX may ever be in the game (`RequestsHookFreeFallback`) or nothing can draw there (Direct3D 9, known with
  the first frames). Not for a reason that may pass: a window that comes and goes disturbs the game. Chosen in the
  settings, it is the way for every game.
- *One way at a time.* Where the window is the way, everything for the game is withdrawn, and with the window chosen the hook's manager does not exist.
- *Life.* Made when it is first to be seen above a target, kept through a hide, gone with the target or the design. It comes up on a thread of its own and hidden, and
  is shown with its first scene.
- *No repaint without a reason.* The scene goes to it once, values only when they changed, which is at most once per refresh, place and size only when
  they changed. A scene brings a place of its own, so the wanted one is set again behind it.
- *How it hides* follows the way of most of the game's pictures in this second and the one before (`DominantPresentMode`, `HookFreeHideMethods`). The log says which.
- *Charts* get the frames as long as they come, also while it is hidden, and are full when it is shown again.
- *Which display.* The one the game's largest window is on, looked at once per second, unless one is chosen. A chosen one that is not connected
  leaves it with the game until it is.
- *What it costs.* 1.9's check of the display's planes (MPO) is made for that display; without a plane for the game the state has a `Warning`, which the view shows.
- *Scaled displays.* The service's manifest says that it knows them. Without that Windows would have enlarged the window's picture.
- *Timing* (risk in section 6). The drawing thread was measured in the service's garbage collector mode and in 1.9's, beside PresentMon's rows of two programs at 500 frames
  per second: no stall in either, the longest gap 101 to 110 ms at a period of 100 ms. The service's mode (server) stops shorter and takes 30 to 40 MB more; it stays.

**The way as a setting** (W9.6). `delivery` (`inGame`, `hookFree`, `off`) and `display` stand beside size and position in the overlay section of `/api/settings` and
go the same way to the backend (`OverlayOptions`), so a change holds for a game that runs.

- *What there is* the backend says (`Ways`, `Displays`; `GET /api/overlay/ways`). The view offers that and asks for no platform; a way the backend does not have is
  refused by the API, and in settings from another PC it is the usual one.
- *Off* is the coordinator's, on every platform: the design stays chosen, and the backend, the frames, the sensors and the target are as without one.
- *The stand-in* stays what it is: with `inGame` chosen the window comes by itself where nothing can be in the game, on the display that is chosen for it.

**What only the game can tell** (W9.6, `GameTechnology`): `upscalerVersion`, `frameGenerationTechnology`, `-Status`, `-Version` and `-Factor`, read by 1.9's
`UpscalingTechnologyVersionService` from the memory of hook and layer. The backend names the keys it can read (`GameReadings`), so a design's key is unbound on Linux
and offered as unavailable in the editor. Only what ran within the last three seconds has a reading. With the window chosen there is none, since nothing is in the game.

**The walk that spares an OLED screen** (W9.6, `OverlayPixelShift`): a design's `pixelShift` is added to the user's margins by the coordinator, on 1.9's path
(`OsdPixelOrbit`), at every refresh. The backend hears of it only when it is another place, and takes it as it takes a changed setting: hook, layer and window alike, and
the layer of Linux. There is no global setting for it, as decided.

**The hook and its CapFrameX.** The hook draws only while the program it belongs to runs, and knew that program by one name, `CapFrameX.exe`. In the service's
games it would have slept for ever. Its test hosts did not show it: under the test names a process is its own host. OSD `50633ce` adds
`CapFrameX.Service.Windows.exe`; the prebuilt hooks are of that build since 2026-12-22.

- *1.9 leaves a hook in a game, the service takes over.* A hook from before `50633ce` never finds the service. A second one stays out of its way (one per process,
  by a mutex), so this game gets no overlay until it is restarted, and the status says so. A hook of the new build looks for its program every
  2 s and goes on, whichever file it came from.
- *The service leaves a hook, 1.9 takes over.* The event stays as it is and 1.9 switches it, publishes, and draws with the hook that is there; its own copy stays
  out of the way. When the service ends as well, the hook finds `CapFrameX.exe`.

**Rules the code of W9.1 follows** (`WindowsOverlayBackend`)

- *Order.* A show writes place, design and, last, the metrics header that names the process, then lets the renderer draw. A hide stops the
  renderer first and withdraws in the opposite order. A layer never finds itself the target of an overlay that is not there.
- *Another design* goes out with its first values, in one piece: with those of the design before, it would be drawn once without
  readings.
- *Heartbeat.* The design's readers drop it after 3 s without a write, and the service refreshes once per second. Nothing in the backend writes on its own, so a
  service that hangs takes its overlay out of the game.
- *One owner.* 1.9 is known by its mutex `CapFrameX`. While it runs, the backend is unavailable, writes nothing and
  opens nothing. When 1.9 starts beside a shown overlay, the backend closes its channels within a second and **does not hide**: the event is 1.9's as
  well, and 1.9 would keep its own overlay hidden until the user switches it. When 1.9 ends, what is wanted goes out again by itself, and a design that was
  remembered but could not be shown at the start of the service is tried every 5 s (`OverlayRestore`, also for a Linux daemon that starts later).
  1.9 lets go of the mutex a moment before it empties its channels, so every refresh writes the target and raises the switch again.
- *Who gets it.* 1.9's rules for the hook hold for the layer as well: nothing is published for a game with an anti-cheat, although the Vulkan loader has put
  the layer into it. A final refusal is `Failed` with its reason, one that may pass (`module scan failed`) is `Waiting`.
- *Whole at once.* Where the sensors are known, they are read once before a design goes out, for at most 500 ms (`OverlayHeadStart`, shared): no overlay is seen with gaps that close
  a moment later.
- *On demand.* Shared memory exists from the first moment something is to be seen until the design ends; the look at the target runs once per second
  while the overlay is wanted there, and not while it is hidden.

| Slice | Scope | Done when |
|---|---|---|
| **W9.1** Backend and channels (done 2026-12-22) | the project (the RTSS helper of that name is `Windows.RtssDataProvider` now), linked sources, `WindowsOverlayBackend` for scene, values, target, visibility, options and state. One owner: the `Global\` names are 1.9's, so while a 1.9 CapFrameX runs the backend is unavailable and says why | unit tests against mappings of their own names, never the live ones; a hide withdraws, a show publishes before it raises the visibility; a template over 1 MiB is an `OverlaySceneException` |
| **W9.2** Vulkan layer (done 2026-12-22) | the way without injection: registration check, layer and manifest staged with the service (`vulkan`, `vulkan\x86`), `VulkanActivityProbe` | a shipped design with live values in `vkcube` through the service (`tools\Test-OverlayInVkcube.ps1`, one confirmation) |
| **W9.3** DXGI hook (done 2026-12-22, the elevated run in a Direct3D 12 program included; open: a game each) | `HookOverlayManager` fed from `IFrameSource` (process and runtime of each frame, without an allocation per frame), hook DLLs staged, learned profiles in the service's folder | the hook's test host in D3D11 and D3D12, then one game each; a second start uses the learned stage |
| **W9.4** Frames for the charts (done 2026-12-22, with PresentMon's real frames in a Direct3D 12 program) | PresentMon's frames in `Global\CfxOsdFrametimesV1` for designs with display times or stutter lines (`HookGraphSource`'s rule) | the same chart as 1.9 draws for the same design |
| **W9.5** Hook-free window (done 2026-12-22, the elevated run with Direct3D 9 included; open: a game) | `OsdHost` in the service: display, refresh rate, the hide method by the target's present mode, the MPO check; the stand-in for Direct3D 9 and anti-cheat titles | shown, hidden and moved beside a game; the stand-in appears for a Direct3D 9 title |
| **W9.6** Choice and rest (done 2026-12-22, the elevated runs included; open: a game) | in-game, hook-free or off as a setting with its place in the view; upscaler and frame generation values; OLED orbit | the setting works while a game runs; the values read as in 1.9 |

**Order.** W9.2 before W9.3: it shows the whole chain in a game with the least risk, because nothing is injected.
W9.4 and W9.5 do not depend on each other.

**Rules.** Targets come from the service's own detection, never from a path or a process id of a client (section 4). The hook copy
keeps 1.9's checks (`InjectableHookCopy`). Everything starts with an active design and ends with it (section 4a). 1.9's log
lines stay, so a report reads the same in both versions.

**Runs without administrator rights.** `HookHostTests` (on request: `CAPFRAMEX_HOOK_HOSTS`) let the backend inject the hook into a plain Direct3D program of the OSD
repository (`cfx_present_host`). Layer and hook open names of their own (`Local\CfxOsd…V1_Test`) in a process with
`CFX_HOOK_TEST_LOCAL_DESIGN=1` and `CFX_HOOK_TEST_LOCAL_METRICS=1`. `VkcubeTests` (on request: `CAPFRAMEX_VKCUBE=1`) shows two shipped designs
in vkcube through the backend that way, with the staged layer, which `VK_ADD_IMPLICIT_LAYER_PATH` puts before a registered one. The loader
ignores that variable in an elevated process.

**Not there yet.** On Windows the layer does not say when it refuses a design (Linux: `Rejected`); 1.9 relies on the
check in its editor. Registering the layer is the installer's (W2); until then a Vulkan game that has not loaded it reads
`Unreachable` with what is wrong with the registration. A layer that an installed 1.x registered serves the service as well, but one older than the
service may refuse a newer design, and nobody says so; the installer has to settle whose layer is registered.

**Needs the owner.** The `Global\` names and the injection need administrator rights, so every run with a game starts with
one confirmation on the PC. Open: whether 2.0 keeps RTSS as an output. RTSS shows rows, and 2.0 has designs only; the slices
above leave it out.

## 6. Risks

| Risk | Mitigation |
|---|---|
| Scheduled task missing/disabled by policy or "cleaner" tools | start diagnostics + one-click repair (re-registration needs one UAC prompt); manifest as fallback |
| The task lets a program of the user become administrator without a prompt | the folder is checked and the startup hooks are off (2.2); **the profiler's variables and `DOTNET_ROOT` are still open** (2.2, "Half closed") |
| Elevated service becomes an elevation-of-privilege vector | section 4 as design rule, negative tests, route review gate |
| Moving the overlay stack out of the WPF process changes timing (render loop, GC pauses were tuned there) | move as-is first, keep the extended OSD logging, compare `HookFree OSD: ...` summaries before/after |
| PresentMon version skew between `Service.Capture` (2.4.0) and merged 1.9.1 | W6 starts from the 1.9.1 integration; header-based column mapping |
| Elevated process started at logon delays the desktop | on-demand policy (architecture plan section 8): start-up does configuration, token, listener, tray and hotkeys only; PresentMon, PawnIO and OSD load on first lease. Measured in W1 (Release, not elevated, no icon, nothing leased): the port answers after 2.2 s, for which 2.6 s of processor time go; 27 MB private working set, 106 MB in all, 38 MB private bytes; idle below 1 % of one core. W1 itself cost nothing of it. EF Core does load at the start, for the migrations. What would help most is code compiled ahead (ReadyToRun), at the packaging |
