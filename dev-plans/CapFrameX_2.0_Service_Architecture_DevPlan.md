# CapFrameX 2.0 Service Architecture - Development Plan

Last updated: 2026-12-17

> **Decisions this plan is built on (2026-09-20):**
> 1. There are **two services, implemented separately**: a Windows service and a Linux service.
> 2. The Windows service **always runs with administrator rights**; it keeps PresentMon and PawnIO.
> 3. The Linux service takes presents from the **Vulkan layer**; its telemetry source is to be
>    validated (`CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md`).
> 4. The Avalonia GUI in `capframex-linux/` is **removed**; the Angular frontend is the only UI.
> 5. Folder structure: `CapFrameX.UI`, `CapFrameX.Service.Windows`, `CapFrameX.Service.Linux`,
>    `CapFrameX.Service.Shared` (section 2).
> 6. The `CapFrameX.OSD` code - above all its Vulkan layer - is reused on Linux (OSD plan).
> 7. Lightweight modes and the on-demand policy from issue #396 (section 8).
>
> Companion plans: `CapFrameX_2.0_Windows_Service_DevPlan.md`,
> `CapFrameX_2.0_Linux_Service_DevPlan.md`, `CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md`,
> `CapFrameX_2.0_UI_Implementation_Plan.md`, `CapFrameX_2.0_Overlay_DevPlan.md`,
> `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md`.
>
> This plan resolves decisions D6 and D8 of the UI plan and replaces its section 6.4.
>
> **Diagram:** `dev-plans/architecture/cx2-client-service-architecture.html` - processes, the
> privilege boundary, data paths, the demand registry and the lightweight modes on one page (open in
> a browser; light and dark theme). Keep it in step with this plan when the architecture changes.

## 1. What "separate" means - and what it must not mean

There is **one frontend**. It talks to whichever service runs on the machine, so both services must
expose the **same API contract**, byte for byte: same routes, same DTOs, same event names, same
error shapes. Everything else may differ.

Two ways to get there:

| Approach | Verdict |
|---|---|
| **A. Two host executables with separate platform implementations over a shared, platform-neutral core** (contract, API endpoints, records, analysis, statistics, database, settings, capture state machine) | **Chosen.** Capture, telemetry, hotkeys, overlay, system info, privileges, packaging and process model are implemented twice, independently, in platform-specific assemblies. The contract cannot drift because both hosts map the same endpoint library. |
| B. Two fully independent code bases | Rejected. Roughly two thirds of the service is platform-neutral: record index, legacy-record reader, analysis adapter over `CapFrameX.Statistics.NetStandard`, comparison sets, settings, SSE/WebSocket framing, auth. Writing that twice reproduces the situation the repository is already in - `capframex-linux/src/app/CapFrameX.Core/Analysis/StatisticsCalculator.cs` and `CapFrameX.Statistics.NetStandard` are two independent implementations of "1% low" - and one frontend would show different numbers for the same file depending on the OS. |
| C. One executable with runtime OS switches / plug-in loading (the earlier wording of the UI plan, section 6.4) | Rejected with this decision. No `OperatingSystem.IsWindows()` branches in shared code, no provider discovery at run time. |

Rule: **composition is a compile-time property of the host project.** `CapFrameX.Service.Windows`
references only Windows assemblies, `CapFrameX.Service.Linux` only Linux assemblies (each plus
`CapFrameX.Service.Shared`). Shared code
never references a platform assembly and contains no OS checks (enforced by an architecture test,
section 6).

## 2. Repository layout

**Decision (2026-09-20):** the 2.0 code is split into top-level folders by deliverable:
`CapFrameX.UI`, `CapFrameX.Service.Windows`, `CapFrameX.Service.Linux` and
`CapFrameX.Service.Shared`. Today's `CapFrameX.Service/` and `capframex-linux/` folders are
dissolved into them.

The platform-neutral core of section 1 needs a home that neither service owns. It gets a fourth
folder, `CapFrameX.Service.Shared` - putting it inside one service folder would make the other
service depend on its sibling's tree, and copying it into both is approach B. **Confirmed
2026-09-20 (D9).**

```
CapFrameX.UI/                                  the one frontend + its desktop shell
|-- src/                                       Angular workspace (UI plan section 3)
|-- host/                                      native CEF host, C++/CMake, builds for Windows and Linux (UI plan 6.2)
|-- e2e/                                       Playwright suite, shared screenshot baseline
`-- package.json, angular.json, ...

CapFrameX.Service.Shared/                      net11.0, no OS-specific API
|-- src/
|   |-- CapFrameX.Service.Contracts            DTOs, event types, capability ids  = THE contract
|   |-- CapFrameX.Service.Core                 domain model + platform ports (section 3)
|   |-- CapFrameX.Service.Application          CaptureOrchestrator, RecordLibrary, AnalysisService,
|   |                                          OverlayProfiles, SettingsService, SensorHub, DemandRegistry
|   |-- CapFrameX.Service.Records              legacy JSON/CSV readers + writer, indexer
|   |-- CapFrameX.Service.Analysis             adapter over CapFrameX.Statistics.NetStandard
|   |-- CapFrameX.Service.Data                 EF Core + SQLite
|   |-- CapFrameX.Service.OverlayEditor        editing sessions around the model of 1.9's designer
|   |-- CapFrameX.Service.OverlayAuthoring     the same model for a program that writes designs: tile documents and their edit operations
|   |-- CapFrameX.Service.Mcp                  the MCP server at /mcp and its tools, most of them 1.9's files
|   |-- CapFrameX.Service.Pmd                  what a power measurement device says over a serial port; the ports are the host's
|   `-- CapFrameX.Service.Api                  **class library**: AddCapFrameXApi() / MapCapFrameXApi(),
|                                              controllers, SSE, WebSocket, token auth, problem-details
`-- tests/                                     unit tests + API conformance suite (fake ports)

CapFrameX.Service.Windows/                     net11.0-windows
|-- CapFrameX.Service.Windows.sln              includes ../CapFrameX.Service.Shared/src/*
|-- src/
|   |-- CapFrameX.Service.Windows              console app, started headless + elevated - composition root
|   |-- CapFrameX.Service.Windows.Capture      PresentMon        (today: CapFrameX.Service/src/CapFrameX.Service.Capture)
|   |-- CapFrameX.Service.Windows.Telemetry    LHM port + PawnIO (today: ...Service.Monitoring)
|   |-- CapFrameX.Service.Windows.Input        hotkeys           (today: ...Service.Input)
|   |-- CapFrameX.Service.Windows.Overlay      the overlay backend: 1.9's Vulkan layer, hook and hook-free window, linked from source/
|   |-- CapFrameX.Service.Windows.RtssDataProvider  CapFrameXDataProvider for RTSS (was ...Service.Overlay)
|   |-- CapFrameX.Service.Windows.Pmd          serial ports of Windows, BENCHLAB through its maker's service
|   `-- CapFrameX.Service.Windows.Platform     paths, trash, system info, privilege, task registration
|-- installer/                                 WiX (today: ...Service.Installer)
|-- tools/                                     CapFrameX.DatabaseTool
`-- tests/                                     Capture, Telemetry, Input suites (moved), TestRenderer

CapFrameX.Service.Linux/                       net11.0, RID linux-x64 (linux-arm64 later)
|-- CapFrameX.Service.Linux.sln                includes ../CapFrameX.Service.Shared/src/*
|-- src/
|   |-- CapFrameX.Service.Linux                console app, user process - composition root
|   |-- CapFrameX.Service.Linux.Capture        client of capframex-daemon: the layer's frames as IFrameSource
|   |-- CapFrameX.Service.Linux.Telemetry      kernel interfaces + NVML, NVAPI planned (Linux plan 4.1)
|   |-- CapFrameX.Service.Linux.Input          hotkeys
|   |-- CapFrameX.Service.Linux.Overlay        layer overlay control
|   |-- CapFrameX.Service.Linux.Pmd            serial ports of Linux
|   `-- CapFrameX.Service.Linux.Platform       XDG paths, trash, system info
|-- native/
|   |-- layer/                                 the capture layer VK_LAYER_capframex_capture (since 2026-12-16; the overlay's layer is built from `CapFrameX.OSD.Linux` of the OSD repository and runs beside it)
|   |-- daemon/                                capframex-daemon: passes the layer's frames on to the service (since 2026-12-16)
|   |-- protocol/                              the one definition of what layer, daemon and service say to each other
|   `-- telemetry-helper/                      optional privileged helper (Linux plan section 5)
|-- tools/                                     cfx-telemetry-probe, capframex-ctl
|-- packaging/                                 .deb, AppImage, systemd units, layer manifests, Flatpak extension
`-- tests/
```

What stays where it is: `source/` (the 1.x WPF application and the libraries both generations use:
`CapFrameX.Statistics.NetStandard`, `CapFrameX.Data.Session`, `CapFrameX.SystemInfo.NetStandard`,
`CapFrameX.OSD.Integration`, the native `CapFrameX.ADLX` / `.IGCL` / `.Hwinfo` projects) - the
services reference these projects in place; nothing is copied. `external/` (OSD submodule and
prebuilt binaries), `version/`, `dev-plans/`, `benchlab-service/`, `pmcreader-plugin/` are unchanged.

Migration of what exists today:
- `CapFrameX.Service/src/CapFrameX.Service.{Contracts,Core,Application,Data,Api}` ->
  `CapFrameX.Service.Shared/src/`. `Service.Api` changes from a `Microsoft.NET.Sdk.Worker`
  executable to a library; its `Program.cs` moves into the two hosts; `Worker.cs` (template stub) is
  deleted; `UseWindowsService()` is removed (Windows plan, section 2).
- `Service.Capture`, `Service.Monitoring`, `Service.Input`, `Service.Overlay`, `Service.OverlayPlugin`,
  `Service.Installer`, `tools/`, the corresponding tests -> `CapFrameX.Service.Windows/`. They are
  Windows code today (PresentMon, PawnIO, Win32 hotkeys, RTSS); the move makes that explicit.
- `Service.Infrastructure` (`InMemoryEventBus`, named-pipe servers) is dissolved: the event path
  becomes `Application -> BridgeEventStream` (UI plan 5.1); the `CapFrameXSensorData` pipe server is
  Windows-only and moves to `Windows.Overlay`.
- `capframex-linux/src/layer` and `src/daemon` -> `CapFrameX.Service.Linux/native/layer` and
  `native/daemon` (done 2026-12-16, rewritten for protocol 2: they are the Linux frame source, not
  a stopgap; Linux plan section 3). The Linux build of the `CapFrameX.OSD` Vulkan layer draws
  the overlay beside the capture layer (OSD plan, section 5; measured together on 2026-12-18);
  `capframex-linux/src/app` (Avalonia) is salvaged and deleted (Linux plan, section 2); its two plan
  documents move to `dev-plans/archive/`. The `capframex-linux/` folder disappears.
- `CapFrameX.UI/src-tauri/` is removed once the CEF host in `CapFrameX.UI/host/` is accepted on both
  platforms (UI plan WP-H3). CEF is decided (D1, 2026-12-24); Linux has not been measured yet.
- Do all moves **after** the `release/1.9.1` merge, as mechanical commits without content changes
  (`git mv`), one per target folder, so history stays followable.
- CI: the Windows runner builds `CapFrameX.Service.Windows.sln` + UI; the Ubuntu runner builds
  `CapFrameX.Service.Linux.sln` + UI; both run the `CapFrameX.Service.Shared` tests.

## 3. Platform ports

Interfaces in `Service.Core`; each is implemented exactly once per platform. Shared code sees only
these.

| Port | Responsibility | Windows | Linux |
|---|---|---|---|
| `IFrameSource` | discover presenting processes; stream normalised `FrameSample`s per target; report which frame metrics the source can deliver | PresentMon (ETW) | the capture layer `VK_LAYER_capframex_capture` through `capframex-daemon`, over two Unix sockets (Linux plan 3.1); the `CapFrameX.OSD` Vulkan layer takes the capture layer's place when the overlay comes |
| `ITelemetrySource` | sensor catalogue, snapshot stream, well-known metric mapping (3.2) | LHM port + PawnIO, NVAPI, ADLX, IGCL | kernel interfaces + NVML; NVAPI beside it planned (Linux plan 4.1) |
| `IHotkeyBackend` | register/unregister hotkeys, report what is possible | Win32 | the in-layer hotkey, read by the capture layer while the game has the focus (Linux plan 6.1, built); the portal and X11 come later |
| `IOverlayPreviewRenderer` | a picture of an overlay design, without an overlay (OSD plan, section 6) | `cfx_osd_core.dll` | `libcfx_osd_core.so`; one shared project calls both |
| `IOverlayBackend` | apply overlay profile, show/hide, state | `CapFrameX.OSD`: hook-free window, DXGI hook, Vulkan layer; RTSS | `CapFrameX.OSD` Vulkan layer (same scene model and compositor) |
| `ISystemInfoProvider` | RAM, board, OS, resizable BAR, game mode and the like for `SessionInfo` and the designs, in parts as they come; CPU, GPU and driver are the names of the sensors' hardware (`SystemInformation`) | 1.9's `SystemInfo` | `/proc`, `/sys`, DMI, `os-release` |
| `IAppPaths` | config, data, capture, log, runtime directories; portable mode; how two paths are told apart (`PathComparer`) | Known Folders, case ignored | XDG, case counts |
| `ITrash` | move a record to the platform trash | `IFileOperation` | freedesktop trash spec |
| `IPrivilegeInfo` | what the process is allowed to do; reasons for unavailable capabilities | always elevated - verified at start | unprivileged; optional helper present? |
| `IPlatformInfo` | the platform's name, its description of itself, the process architecture, the extension its programs carry - all the shared core knows about the platform | `windows`, `.exe` | `linux`, none |
| `IInstallation` | where the service was installed and by what: kind (system, user, portable, unmanaged), packaging, program folder, folder of the shipped read-only files (3.4) | manifest of the installer; portable marker | manifest of the package |
| `ILegacyCaptureLocator` | where an earlier CapFrameX kept captures, for the first import's offer | CapFrameX 1.x settings in the roaming profile | none registered |
| `IUpdateInstaller` | where a newer version waits, whose it is, and who runs its setup (Windows service plan 2.5) | the setup, for an installation of the setup's own | `NoUpdateInstaller`: the package manager brings updates |
| `IPlatformLifecycle` | tray icon, start with the system (`GET`/`PUT /api/app/autostart`; the system keeps it, no setting beside it) | `Shell_NotifyIcon`, scheduled task | both not yet, and it says so: StatusNotifierItem, `systemd --user` / XDG autostart |

That there is one service per runtime directory needs no port: `ServiceInstance` keeps a file open there, the
same way on both platforms.

State on 2026-12-23: every port above exists in `Service.Core/Platform`. In the code `ITrash` is `IFileTrash`, and there is an `ISoundPlayer` for the
capture's announcements.

Because the service is the long-lived process on both platforms (capture must keep working with the
UI closed), **the tray icon and autostart belong to the service**, not to the desktop host. This
supersedes the tray/autostart rows of the host-bridge table in the UI plan (6.2); the host keeps
window control, dialogs, reveal-in-file-manager and external links.

### 3.1 Normalised frame model
`FrameSample` is the union of what both sources can deliver; every optional field is nullable and
the source declares availability once per target, so the frontend can explain a missing chart
instead of drawing zeros.

| Field | PresentMon (Windows) | Vulkan layer (Linux, protocol 2 of 2026-12-16) |
|---|---|---|
| process id, name, swap-chain id | yes | pid from the kernel, name and path from `/proc` (under Wine the Windows program); swap chain id per frame |
| time in seconds (monotonic, per capture) | `TimeInSeconds` | end of the swap chain's previous present, `CLOCK_MONOTONIC` |
| ms between presents | yes | start to start of two `vkQueuePresentKHR` calls |
| ms between display change | yes | only behind the layer's switch `CAPFRAMEX_LAYER_PRESENT_TIMING=1`, which enables `VK_EXT_present_timing` for the application: Wayland surfaces yes, X11 surfaces - and so Proton games - no (Linux plan 3.3) |
| ms until render complete / until displayed | yes | as above; without the switch the frame's two fields are 0 |
| GPU busy / GPU time | yes | **no** - candidates: Vulkan timestamp queries in the layer, DRM fdinfo engine time (telemetry plan) |
| CPU busy / CPU wait | yes | yes: from the previous present's end to this one's start, and the time in the present call |
| PC latency, input-to-display | yes (PresentMon 2.x) | no |
| animation error | yes (1.9.x metrics) | derivable when display times exist |
| dropped / present mode / tearing | yes | Vulkan's present mode of the swap chain (`FIFO`, `MAILBOX`, ...), sync interval and tearing derived from it; dropped: no |
| frame type (frame generation) | yes | no (FSR-FG on Proton presents through the same swap chain - to be examined) |
| graphics API | D3D9-12, Vulkan, OpenGL | Vulkan only - which covers DXVK and VKD3D-Proton, i.e. nearly all Proton titles; native OpenGL titles are not captured |

Capability ids per metric (`frames.displayChange`, `frames.gpuBusy`, `frames.pcLatency`, ...) are
part of `GET /api/capabilities` and of each record's metadata.

### 3.2 Well-known metrics
Sensor ids are platform-specific and stay so. On top of them the contract defines a small,
platform-neutral vocabulary - `cpu.load`, `cpu.load.core[i]`, `cpu.power`, `cpu.temp`, `cpu.clock`,
`gpu.load`, `gpu.power`, `gpu.temp`, `gpu.clock`, `gpu.vram.used`, `gpu.vram.total`, `ram.used`,
`ram.total`, `cpu.throttle`, `gpu.throttle`, ... Each `ITelemetrySource` maps its sensors onto the
vocabulary and marks what it cannot provide. Overlay presets (overlay plan 4.3), live stat tiles and
the per-record sensor summary bind to these keys, never to platform sensor ids. The Sensor view
shows the full platform catalogue.

### 3.3 Record format
One format on both platforms: the existing CapFrameX JSON record (`CapFrameX.Data.Session`,
`netstandard2.0`), written by `Service.Records`. Series a source cannot deliver stay empty.
`SessionInfo`/`SessionRun` record the source (`PresentMonRuntime` already exists; the Linux service
writes `CXVulkanLayer <version>` there) and the platform, so analysis can name the reason for a
missing metric. A record captured on Linux opens on Windows and vice versa - records are shared
between machines constantly (reviews, cloud upload).

The Avalonia app wrote a different format (CSV with `MsBetweenPresents,MsUntilRenderComplete,
MsUntilDisplayed,MsActualPresent` + JSON sidecar). `Service.Records` gets a read-only importer for
it so existing Linux captures are not lost; nothing writes that format any more.

### 3.4 Installation
Installers come later; what the service needs from them is fixed now, so that
no shared code has to know an installer. A package declares itself in a file `installation.json`
beside the binaries: `{ "kind": "system" | "user", "packaging": "msi" | "deb" | "pacman" | ...,
"resources": "<folder of the shipped read-only files, absolute or relative to the binaries>" }`.
The host reads it once into `IInstallation`; without it the installation is `unmanaged` (a build
output). Portable mode keeps its own marker, because it decides where the service writes, and wins
over the manifest. There is no second mechanism: an AppImage or an unpacked folder carries the same
file with `"kind": "user"`. Shared code looks for shipped files (the capture's sounds first) in
`IInstallation.ResourceDirectory`, never beside its own assembly: a Linux package keeps binaries
and shared files apart (`/usr/lib`, `/usr/share`). The kind and the packaging are also what later
tells a user where updates come from - the service's own updater, or the package manager.

## 4. One contract, enforced

- `Service.Api` is the only place where routes exist. Hosts call `AddCapFrameXApi()` and
  `MapCapFrameXApi()`; a host must not map additional public routes.
- The OpenAPI document is generated from `Service.Api` alone (UI plan 5.5) - there is one document,
  not one per platform.
- **Conformance suite** (`CapFrameX.Service.Shared/tests/CapFrameX.Service.Api.ConformanceTests`): the same xunit
  tests run against both composition roots with fake ports, in CI on both operating systems. They
  cover routes, status codes, auth, event framing and the rule that a capability reported
  `unavailable` answers its endpoints with `409` + problem-details instead of `404` or `500`.
- Platform-only features are **capabilities, not routes**: `/api/overlay/*` exists on both; RTSS and
  in-game hook settings are capability-gated sub-resources that a Linux service reports as
  `unavailable` with reason `not supported on this platform`.
- Architecture tests (NetArchTest or equivalent): nothing in `CapFrameX.Service.Shared` references
  an assembly of `CapFrameX.Service.Windows` or `CapFrameX.Service.Linux`; no `OperatingSystem.Is*`,
  no `RuntimeInformation`, no P/Invoke in the shared assemblies; the two service trees never
  reference each other. In place since 2026-12-16 for all seven shared assemblies
  (`SharedCoreBoundaryTests`, on the metadata: referenced types, platform attributes on the
  assembly, a type or a member, methods implemented by a native library). Until then the test
  covered Contracts, Core and Application only, and the API library asked the operating system in
  four places.

## 5. Shared behaviour both hosts get from the core

- **Capture state machine** (`CaptureOrchestrator`): idle -> armed -> delay -> capturing ->
  processing -> idle; run history and aggregation; one capture at a time; hotkey and API commands
  go through the same transitions. It consumes `IFrameSource` and `ITelemetrySource` only.
- **Online metrics** (live average, lows, stuttering): port of `OnlineMetricService` into
  `Application`, fed by `FrameSample`s - identical on both platforms.
- **SensorHub**: samples `ITelemetrySource` at the configured interval and fans out to
  SSE/WebSocket and to the overlay backend. It hands every read, stamped on the clock the frames
  are timed on, to whoever listens.
- **Capture sensor log** (`ICaptureSensorLog`, built 2026-12-17 as `CaptureSensorLog`): the
  capture's own consumer of the hub. It leases the sensors the user logs from the start of a
  capture to its stop, keeps their reads itself (the hub's history ends ten minutes back) and
  returns them on the run's time line, counted from the run's first frame, in 1.x's
  `SessionSensorData2`. Registered with the telemetry, so both hosts have it without code of
  their own.
- **Live stream**: WebSocket `/api/stream`, binary batches, 10-20 Hz (UI plan 5.6).
- **Auth**: token + Origin/Host validation in `Service.Api`. How the token reaches the frontend is
  platform-specific (Windows plan section 4, Linux plan section 5).

## 6. Work packages

| WP | Deliverable | Acceptance |
|---|---|---|
| A1 | Restructure per section 2 after the `release/1.9.1` merge: the four top-level folders, `git mv` moves, `Service.Api` as library, two host projects that start and serve `/api/health`, one solution per service | both hosts build and start on their OS; existing test suites still green |
| A2 | Ports of section 3 in `Service.Core` + fake implementations for tests | conformance suite runs against both hosts with fakes |
| A3 | Architecture tests (section 4) | a deliberate violation fails CI |
| A4 | `FrameSample`, metric capability ids, well-known metric vocabulary in `Service.Contracts` | documented in the OpenAPI output; reviewed against the PresentMon column set of the merged 1.9.1 code and the layer's `FrameDataPoint` |
| A5 | `Service.Records` writer for the shared JSON format + importer for the Avalonia CSV/JSON format | round-trip test on fixtures from both platforms |
| A6 | CI: Windows runner builds `CapFrameX.Service.Windows.sln`, Ubuntu runner builds `CapFrameX.Service.Linux.sln`, both run the shared tests | green on both |

A1-A3 replace work package B1's "host wiring" step of the UI plan in scope, not in order: they come
directly after the merge and before B2/B3, because every later backend package lands in `CapFrameX.Service.Shared`.

## 7. Risks

| Risk | Mitigation |
|---|---|
| "Separate" erodes into copy-paste between the two service folders | anything needed twice with identical behaviour moves to `CapFrameX.Service.Shared` behind a port; reviewed at each milestone |
| Shared core grows Windows assumptions unnoticed (paths, case-insensitivity, `\r\n`) | Ubuntu CI from the first commit; `IAppPaths`; architecture tests |
| Frame-metric gaps make Linux records look broken in the UI | per-metric capabilities in records and in the live API; the UI states the reason (UI plan 6.3) |
| Renaming projects right after a 364-commit merge causes conflicts | merge first, rename in one mechanical commit, no parallel feature branches during A1 |

## 8. On-demand policy and lightweight modes

Source: [issue #396](https://github.com/CXWorld/CapFrameX/issues/396) ("Make a light weight
version"). The maintainer's statements there are requirements for 2.0:

1. 2.0 introduces **lightweight modes**: one focused on the **in-game overlay**, one focused on
   **capture** (FrameView/FRAPS-like).
2. "Lightweight" means a **less feature-rich UI reduced to a core function** - it is UI configuration.
3. **No reduced or split code path**, no second app version to maintain.
4. CPU load is reduced by a strict **"evaluate on demand"** policy.
5. **Components/DLLs are loaded on demand.**

The two-process architecture already gives the lightest mode for free: the service with its tray icon
and hotkeys runs **without any UI process**; the CEF host is only started when the user wants to see
something. The modes themselves are frontend configuration (UI plan, section 4a). What the service
has to guarantee is points 4 and 5 - as rules of the shared core, identical on both platforms:

### 8.1 Demand registry
`DemandRegistry` (in `Service.Application`) is the single place that knows who currently needs what.
Consumers take **leases** on demand keys; everything expensive is driven by lease counts.

| Consumer | Leases it takes |
|---|---|
| overlay profile active + visible | the well-known metrics and frame metrics its modules bind to |
| capture armed | frame stream of the target; the sensor catalogue (the hardware is found, no value is read), so the first capture does not spend its first seconds on it |
| capture running | frame stream of the target, sensors selected for logging |
| UI view subscribed over WebSocket/SSE | what that view shows (live graph, sensor table, process list) - released automatically when the connection drops or the view unsubscribes |
| record library / analysis request | indexer, parsed-session cache - request-scoped |

| Demand | Activated only while leased |
|---|---|
| frame source | Windows: the PresentMon process and its ETW session; Linux: frame delivery from the layer for that pid (the layer stays passive otherwise - Linux plan section 7) |
| process list / target detection | process polling |
| telemetry | **per sensor**: `SensorHub` polls only sensors with a lease, updates only the hardware groups that contain one, at the slowest interval any lease-holder accepts; no lease -> no polling at all |
| low-level hardware access | Windows: PawnIO device opened and modules loaded on the first lease of a sensor that needs them, closed after a grace period; Linux: privileged helper contacted likewise |
| online metrics (averages, lows, stutter %) | computed only for leased metrics |
| overlay backend | OSD core / hook injection / layer overlay only with an active profile |
| PMD, RTSS bridge, update check | first use |
| record indexer | runs on first library demand, then stays on the file watcher (cheap); analysis caches are size- and time-bounded |

Releasing is delayed by a short grace period (seconds) so that switching views does not restart
PresentMon or re-open PawnIO.

### 8.2 Loading on demand
- Composition roots register platform modules as **lazy factories** (`Lazy<T>` / factory
  delegates); no platform module is constructed at start-up. .NET then loads the assembly on first
  use, so `Windows.Telemetry` (183 files, embedded PawnIO blobs), the OSD interop, EF Core and the
  analysis stack are not even mapped into an overlay-less, capture-less service.
- Native libraries (`cfx_osd_core`, ADLX/IGCL/Hwinfo wrappers, NVAPI/NVML, `libnvidia-ml.so.1`) are
  loaded by their module on first lease, never at process start.
- Start-up does exactly: configuration, token, API listener, tray, hotkey registration.
- Guard: an integration test starts each host, takes no lease, and asserts on the **loaded module
  list** (managed assemblies and native DLLs) and on the absence of child processes; a second test
  takes an overlay-only lease set and asserts that capture/records/analysis assemblies stay unloaded.

### 8.3 Budgets (measured per milestone, both platforms, logged in the dev log)
| State | Service CPU | Service RAM | Processes |
|---|---|---|---|
| idle, no leases | ~0 % (no timers faster than 1 s) | target < 60 MB | service only |
| overlay mode, UI closed | dominated by the demanded sensors; compare against 1.9.1 with the same overlay | measured | service (+ PresentMon on Windows when frame metrics are shown) |
| capture mode, UI closed | as overlay mode + capture buffers | measured | same |
| full UI open | + CEF host (its cost is the UI's, not the service's) | measured | + host and CEF subprocesses |

### 8.4 What is explicitly not done
No "lite" build, no feature flags at compile time, no second installer, no separate overlay-only
executable. One service per platform, one frontend; modes select what is *shown* and therefore what
is *demanded*.

Related points from the discussion in the issue: dropping the RTSS dependency is already met by the
OSD core's own delivery paths (overlay plan); dropping administrator rights on Windows is **not**
planned - the Windows service always runs elevated (Windows plan) - but with 8.1 PawnIO is not
touched unless a sensor that needs it is demanded.
