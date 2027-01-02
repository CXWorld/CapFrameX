# CapFrameX Service Redesign - Development Log

Last updated: 2026-05-21

This document records the implementation state and decisions for the CapFrameX backend redesign. It complements the broader CEF/Angular plan in `dev-plans/CEF_Angular_CapFrameX_Next_DevPlan.md`.

## Goals

- Move CapFrameX backend work into a modern service boundary.
- Keep frontend communication typed, observable, and testable without a desktop host.
- Support Windows and Linux at the service level where possible.
- Keep Windows-only capabilities such as PresentMon, PawnIO, RTSS, and vendor driver integrations isolated behind provider boundaries.
- Preserve proven legacy monitoring and capture behavior during migration.

## Architecture Direction

The service is split into a small host plus capability-specific modules:

- `CapFrameX.Service.Api`: ASP.NET Core host, localhost API, lifecycle and bridge endpoints.
- `CapFrameX.Service.Contracts`: DTOs shared between service and frontend bridge.
- `CapFrameX.Service.Core`: domain models and interfaces.
- `CapFrameX.Service.Application`: application orchestration.
- `CapFrameX.Service.Infrastructure`: infrastructure services and event bus.
- `CapFrameX.Service.Data`: SQLite/data access layer.
- `CapFrameX.Service.Input`: input abstraction.
- `CapFrameX.Service.Capture`: PresentMon capture integration; Windows-only capability.
- `CapFrameX.Service.Monitoring`: LibreHardwareMonitor-derived sensor stack; currently Windows-heavy because of PawnIO and vendor APIs.
- `CapFrameX.UI`: Angular frontend consuming the service through typed HTTP DTOs and event streaming.

Linux should not load or require PawnIO, PresentMon, RTSS, or Windows driver integrations. These should become optional Windows provider assemblies or Windows-only capability registrations.

## Frontend Bridge Status

Implemented baseline:

- Shared DTO project: `CapFrameX.Service.Contracts`.
- HTTP endpoints for app health/version, capabilities, capture status, and records.
- Server-sent event endpoint at `/api/events`.
- Bridge heartbeat service publishing `app.heartbeat`.
- Angular API client with typed DTOs.
- Angular `EventSource` bridge client for backend events.
- CORS/local-origin policy prepared for localhost, Tauri, and app-style schemes.

Current transport choice:

- HTTP for request/response calls.
- SSE for low-frequency backend events.
- WebSocket or another binary/streaming path should be evaluated before sending high-frequency frametime or sensor streams through Angular change detection.
- A future CEF host should keep native host actions narrow and allowlisted. The service bridge should remain testable without launching CEF.

## Monitoring Sync Status

On 2026-05-21, `source/LibreHardwareMonitorLib` was synchronized into `CapFrameX.Service/src/CapFrameX.Service.Monitoring`.

Transferred areas include:

- ADLX-based AMD GPU interop.
- Nvidia display handle mapping updates.
- Hardware simulation support.
- Intel IMC, OC mailbox, and OOBMSM wrappers.
- New PawnIO resource binaries present in the legacy tree.
- Updated package versions to match the legacy monitoring implementation.

Service-specific adaptations:

- Namespace mapped from `LibreHardwareMonitor` to `CapFrameX.Service.Monitoring`.
- Legacy `CapFrameX.Monitoring.Contracts.ISensorConfig` dependency mapped to a local service contract.
- Legacy `CapFrameX.Extensions` dependency mapped to local service extensions.
- `NativeMethods.txt` keeps SetupAPI entries required by CsWin32 for battery/device enumeration.
- `AnyCPU` builds map to `x64` so CsWin32 generation produces the expected Windows bindings.
- `IntelOOBMSM.bin` is conditionally embedded when the binary is added later.

Verification:

- `dotnet build CapFrameX.Service\src\CapFrameX.Service.Monitoring\CapFrameX.Service.Monitoring.csproj` succeeds.
- `dotnet build CapFrameX.Service\src\CapFrameX.Service.Api\CapFrameX.Service.Api.csproj` succeeds.
- The monitoring project still reports legacy warnings, mostly nullability, XML documentation, unused interop fields, and NuGet pruning warnings.

Known monitoring gap:

- `IntelOOBMSM.bin` is referenced by the new OOBMSM wrapper but is not yet present in the legacy tree. The service project is prepared to embed it once it is added.

## Ignore/Generated Output Policy

Generated frontend output should not be committed:

- `node_modules/`
- `.angular/`
- `/CapFrameX.UI/dist/`

The Angular production bundle can be regenerated with `npm run build` from `CapFrameX.UI`.

## Immediate Next Development Steps

1. Convert capability discovery from static placeholders to real provider registration.
2. Split Windows-only capture and monitoring providers from cross-platform service contracts.
3. Add a provider health/capability endpoint that reports unavailable features instead of failing service startup.
4. Add bridge contract generation or a stricter manual sync process for TypeScript DTOs.
5. Add integration tests for `/api/health`, `/api/app/version`, `/api/capabilities`, and `/api/events`.
6. Decide whether the next desktop host milestone uses CefSharp first or a custom CEF host.
7. Define the high-frequency streaming path for capture frames and sensors before wiring real live data to the Angular UI.

## 2026-09-20 - Implementation planning

- Scope: planning only, no code changes.
- Added `CapFrameX_2.0_UI_Implementation_Plan.md` (mockup-driven UI plan, backend slices, work
  packages M0/M1, decisions D1-D7) and `CapFrameX_2.0_Overlay_DevPlan.md` (tile-based overlay on
  `cfx_osd_core`, design basis TroyMetrics/Benchmark-Overlays, licensing constraints, core gap
  list G1-G15). The central UI mockup is stored in `dev-plans/mockups/`.
- The "Immediate Next Development Steps" above are superseded by section 8 of the UI plan; items
  1-3 (capability providers) move to milestone M2, items 4-5 are work packages B4 and B1.
- Findings recorded while surveying the code: `release/2.0.0` is 364 commits behind
  `release/1.9.1`; the API host has no authentication; `Service.Application` is empty and nothing
  from Data/Infrastructure/Capture/Monitoring is registered in `Program.cs`; no statistics code and
  no legacy record importer exist in the service; `CapFrameX.UI` cannot run `ng test` (missing
  `tsconfig.spec.json` and karma dependencies) and references missing `src/assets`/`favicon.ico`.

## 2026-09-20 - Requirement: frontend on Windows and Linux

- Scope: planning only, no code changes.
- Decision input: the Angular frontend and its desktop shell must run on both platforms. CefSharp is
  therefore out; recommended shell is a native C++ CEF host (CEF Views), verified by a spike on both
  platforms (WP-H1). Tauri stays in the tree as a documented fallback until the spike is accepted.
- UI plan section 6 now specifies: shell options, the host bridge per platform, capability-driven
  frontend rules (no platform checks in feature code, bundled font), service platform providers
  (`Service.Capture.Linux` as a client of the `capframex-linux` daemon, `Service.Monitoring.Linux`
  on hwmon/sysfs/NVML, hotkeys, system info), XDG paths through `IAppPaths`, CI on Windows + Ubuntu
  from M0, AppImage/.deb packaging.
- Overlay plan section 9: design, template schema, presets and editor are shared; renderers are not
  (`cfx_osd_core` on Windows, the Vulkan-layer overlay on Linux).
- New open decisions: D6 now includes the Windows elevation constraint (PresentMon needs
  elevation, the CEF host must not run elevated); D8 - retiring the Avalonia GUI.
- Milestone M1 (records + analysis) needs no platform provider and is accepted on both platforms.

## 2026-09-20 - Service architecture, folder split, OSD reuse, lightweight modes

- Scope: planning only, no code changes.
- Decisions taken: two separately implemented services; the Windows service always runs elevated
  and keeps PresentMon + PawnIO; the Linux service takes presents from the Vulkan layer; the
  Avalonia GUI is removed; top-level folders `CapFrameX.UI`, `CapFrameX.Service.Windows`,
  `CapFrameX.Service.Linux`; `CapFrameX.OSD` (above all its Vulkan layer) is reused on Linux;
  lightweight modes and the "evaluate on demand / load on demand" policy from issue #396 are
  requirements for 2.0.
- New plans: `CapFrameX_2.0_Service_Architecture_DevPlan.md` (shared core + two hosts, platform
  ports, one contract with a conformance suite, repository layout, demand registry),
  `CapFrameX_2.0_Windows_Service_DevPlan.md` (elevated user-session process via a highest-run-level
  scheduled task instead of a session-0 Windows service; privilege-boundary rules for the API),
  `CapFrameX_2.0_Linux_Service_DevPlan.md` (Avalonia salvage + removal, daemon absorbed by the
  service, hotkeys, packaging), `CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md` (kernel
  interfaces as primary source, NVML/RAPL/Super-I/O gaps, probe tool, validation phases V0-V4),
  `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md` (one OSD repository split into shared/windows/linux;
  portable rasteriser behind `Renderer`, POSIX IPC shim, capture ported into the OSD Vulkan layer).
- Findings: `vk_compositor.cpp`, `layer.cpp`, the shaders and the scene model of `CapFrameX.OSD`
  contain no Win32/Direct2D code; the Vulkan layer already consumes CPU-rasterised BGRA frames
  (`cfx_osd_create_cpu`), so Linux needs a different rasteriser and IPC shim, not a new renderer.
  The old Linux app writes CSV + JSON sidecar records, not the Windows JSON record - a read-only
  importer is planned. The legacy app already registers a `TaskRunLevel.Highest` scheduled task for
  autostart, which the Windows service model reuses.
- D9 confirmed the same day: the platform-neutral core lives in a fourth top-level folder,
  `CapFrameX.Service.Shared`.
- Windows process model decided the same day: the service is a console application started
  headless (scheduled task with highest run level, `conhost.exe --headless`), not an SCM Windows
  service.
- Open: rasteriser choice after OSD spike X1, telemetry helper decision
  after validation phase V3.
- The earlier entry's Linux notes (`Service.Capture.Linux` as client of the daemon inside one
  service, Tauri/CefGlue fallbacks) are superseded where they conflict with the above.

## 2026-09-20 - Implementation started: restructure, ports, first TDD slices

Scope: first code of the 2.0 service work. Windows written test-first, Linux written against the
shared ports with its pure parts under test on any platform.

- **Structure (A1)**: `CapFrameX.Service/` dissolved with `git mv` into `CapFrameX.Service.Shared`
  (Contracts, Core, Application, Data, Api + Data.Tests), `CapFrameX.Service.Windows`
  (Capture, Telemetry = ex-Monitoring, Input, Overlay, Ipc = ex-Infrastructure, installer, tools,
  tests, native) and `CapFrameX.Service.Linux` (new). Renamed projects keep their old
  `RootNamespace`/`AssemblyName`, so namespaces and embedded resource names are unchanged.
  One solution per service, classic `.sln`.
- **Contracts/ports (A2, A4)**: `FrameSample`, `FrameMetrics`, `FrameSourceInfo`,
  `PresentingProcess`, `WellKnownMetrics`, `CapabilityIds`; ports `IFrameSource`,
  `IFrameSubscription`, `ITelemetrySource`, `IHotkeyBackend`, `IOverlayBackend`, `IAppPaths`,
  `IPrivilegeInfo` plus `PlatformAvailability`, `SensorDescriptor`, `SensorSample`.
- **DemandRegistry** (issue #396, shared): leases per demand key, grace period on release so a view
  switch does not restart PresentMon, effective interval = shortest any holder insists on.
  Test-first, 12 tests, `TimeProvider`-based so the grace period is deterministic.
- **PresentMon 2.5.1**: binary taken from `release/1.9.1`, replaces 2.4.0. The fixed column indices
  are gone: `PresentMonColumnLayout` reads the indices from PresentMon's header line,
  `PresentMonFrameMapper` maps a row to `FrameSample`, and the capture service re-binds its columns
  when the header arrives. Unavailable values stay `null` instead of becoming zero. Test-first,
  25 tests. `ParameterNameIndexMapping` keeps the legacy alias names.
- **PawnIO**: complete wrapper, driver and modules taken from `release/1.9.1` (42 files, namespaces
  mapped). New: `NvidiaThermal.cs`, `PawnIO.inf`/`.cat` (PnP install), `IntelOOBMSM.bin` (the gap
  the log noted in May), `IntelPCHThermal.bin`, `Nvidia.bin`, `ZhaoxinMSR.bin`; 22 modules embedded.
  `IntelCpu` call site ported to the new `IntelOcMailbox` signature (NGU sentinel fallback).
  Module lookups now use a literal namespace and one folder casing, pinned through `LogicalName` -
  `nameof(CapFrameX.Service.Monitoring)` would resolve to `Monitoring` and miss every module.
- **Linux (against the ports)**: `LayerMessageHeader`, `LayerFrameData`, `LayerProtocolReader`
  (stream reassembly, payload limit), `LayerFrameMapper` (absolute ns to capture-relative seconds,
  the layer's "zero means unmeasured" convention) and `XdgAppPaths`. All of this is pure and runs
  under test on Windows; 26 tests. Sockets, layer and telemetry readers are still open.
- **Test suite repairs**: the Monitoring tests opened the sensor stack from several classes in
  parallel and a different test failed on every run - parallelisation disabled for that assembly,
  19/19 stable across repeated runs. The capture integration tests now report themselves as
  *skipped* without administrator rights instead of failing.
- **Also fixed**: `CapFrameX.DatabaseTool` targeted `net9.0` against `net10.0` projects and could
  not build.

Verification: `dotnet build` and `dotnet test` on both solutions - Windows 151 passed, 6 skipped
(need elevation); Linux 62 passed.

Known gaps: the 1.9.1 merge (plan task P1) has still not happened, so the rest of the Monitoring
tree remains the May 2026 snapshot while its PawnIO layer is current - re-syncing
`LibreHardwareMonitorLib` wholesale is the follow-up. PresentMon 2.5.1 has not been exercised
against a running game, because that needs an elevated session.

## 2026-09-20 - Merge of release/1.9.1 and full LibreHardwareMonitorLib sync

- `release/1.9.1` merged into `release/2.0.0`; the branch is no longer behind. Only two conflicts:
  - `.gitignore`: 1.9.1 ignores `/CapFrameX.Service/` and `/CapFrameX.UI/`. Those lines were **not**
    taken - that code is tracked on 2.0.0, and the second rule would have hidden new frontend files.
  - `README.md`: kept 1.9.1's product description and replaced the outdated 2.0 section with the
    current folder layout.
- **`source/LibreHardwareMonitorLib` fully adopted into `CapFrameX.Service.Windows.Telemetry`**
  (212 files, 182 of them sources). The transformation is mechanical and verified to reproduce the
  library exactly: namespace `LibreHardwareMonitor` -> `CapFrameX.Service.Monitoring`,
  `CapFrameX.Monitoring.Contracts` and `CapFrameX.Extensions` mapped onto the service's local
  replacements. New from 1.9.1: `Hardware/SensorPolling.cs`,
  `Hardware/Storage/ICancellableNVMeDrive.cs`.
- Three corrections the sync had to make, each a trap for the next sync:
  - the upstream **licence header is preserved verbatim** - the May 2026 sync had rewritten
    "Copyright (C) LibreHardwareMonitor and Contributors" into the service namespace, which restates
    someone else's attribution; links to the upstream repository are preserved too;
  - `nameof(LibreHardwareMonitor)` cannot survive a multi-part namespace, because `nameof` yields
    only the last identifier - every PawnIO module lookup is a literal now, in one folder casing,
    pinned through `LogicalName` in the project file;
  - three library files are Latin-1 encoded and are normalised to UTF-8 on the way in.
- Package references of both projects are identical, so the project file needed no change beyond
  the PawnIO item groups.

Verification: both solutions build; Windows 151 passed / 6 skipped (need elevation), Linux 62
passed; all 22 PawnIO modules embedded and every lookup in the code resolves against the built
assembly.

Open: the rest of `source/` is not consumed by the service yet (statistics, session model); the
capture path has still not been exercised against a running game, which needs an elevated session.

## 2026-09-20 - PresentMon 2.5.1 verified against real output (elevated session)

With administrator rights the capture integration tests finally *run* instead of reporting
themselves skipped. What that turned up:

- **Bug found and fixed:** `PresentMonTestConfiguration` still named `PresentMon-2.4.0-x64`. The
  earlier rename only matched the name *with* the `.exe` suffix, so the tests were starting a
  binary that no longer exists. This is why the capture service returned `false` on start.
- **The header-driven column binding is confirmed by real output.** The shipped build prints
  **27** columns, not the 29 of `PresentMonKnownLayouts`: without `--track_frame_type` there is no
  `FrameType` column and no `MsInstrumentedLatency`. With the fixed indices the service used
  before, everything from `TimeInSeconds` onwards would have been read one column off. The observed
  header and a real row are now a test fixture (`PresentMonRealOutputTests`), including the case
  where a column exists but its value is `NA`.
- **Open question - PresentMon does not observe every renderer here.** On this machine PresentMon
  reports a D3D9 window continuously but never the Silk.NET **OpenGL** test renderer, and never
  **vkcube** either, with both processes alive and presenting (window present, NVIDIA driver,
  60 FPS). Verified that this is *not* caused by the version bump: PresentMon **2.4.0**, restored
  from git, behaves identically. Five `TestRendererIntegrationTests` therefore still fail; their
  assertions now say why instead of "collection was empty". Whether this is an environment issue
  (a competing ETW session - one named `PresentMon` keeps reappearing) or a genuine coverage gap
  for OpenGL and Vulkan titles is unresolved and worth its own investigation, because it would
  affect users with such titles.

Verification: Windows unit tests 121 passed (12 shared, 24 data, 47 input, 19 telemetry, and 54 of
59 capture); the 5 failures are the integration tests above. Linux 62 passed.

## 2026-09-20 - PresentMon command line aligned with 1.9.x

The capture service was starting PresentMon with a shorter switch set than the shipping
application, which silently changed what PresentMon reports. Written test-first
(`PresentMonArgumentsTests`, 13 tests):

- **`--track_frame_type` added.** Without it PresentMon omits the `FrameType` column entirely and
  frame generation is invisible to the analysis.
- **`--track_app_timing` added** and **`--set_circular_buffer_size 4096`** added.
  `PresentMonCircularBuffer` normalises the value, because PresentMon only accepts powers of two
  and rejects the *whole* command line otherwise - which would keep the service from starting.
- **`--restart_as_admin` removed.** 1.9.x has it commented out for a reason: the service is always
  elevated, so it buys nothing, and a PresentMon that re-executes itself takes the redirected
  stdout with it - and that stream *is* the capture.
- The test configuration builds the same switches now; tests that exercise a different command line
  than the service uses prove nothing.

With these switches PresentMon is expected to emit the 29-column layout `PresentMonKnownLayouts`
describes (`FrameType` from the first switch, `MsInstrumentedLatency` from the second). **Not yet
confirmed against live output** - see below.

### Open: PresentMon captures nothing on this machine

Measured repeatedly on 2026-09-20 in an elevated shell, with `vkcube` running and presenting:

- every run reports `warning: 46000-76000 ETW events were lost`, and no CSV is written at all -
  not even a header, with minimal switches just as much as with the full set;
- the circular buffer size makes no difference (2048 and 8192 behave identically), so this is ETW
  session buffer loss, not the present event buffer;
- earlier in the session PresentMon did report one D3D9 window continuously while never reporting
  the OpenGL test renderer or vkcube; once that window closed, output stopped entirely;
- **not caused by the version bump**: PresentMon 2.4.0, restored from git, behaves the same;
- the machine has ~50 active ETW sessions, and a leftover session named `PresentMon` reappears
  after every run.

Until this is understood the five `TestRendererIntegrationTests` cannot pass, and the live
behaviour of the new switches is unverified. Worth checking next: whether another tool holds the
providers, whether a reboot clears it, and whether PresentMon needs larger ETW session buffers
(`--set_trace_buffer_*` style options) on a machine this busy.

## 2026-09-20 - B1: the localhost API is no longer unauthenticated

`Program.cs` called `app.UseAuthorization()` without any authentication scheme - decoration, not a
check. On Windows this process is elevated, so every route was lending administrator rights to
whatever asked for it. Written test-first (31 policy tests, 17 endpoint tests):

- `SessionToken` (`Service.Core/Security`): 256 bits from `RandomNumberGenerator`, base64url so it
  survives a query string, compared with `CryptographicOperations.FixedTimeEquals`. Generated per
  service start; the host supplies it through `CAPFRAMEX_SERVICE_TOKEN`, and a run without one
  still starts so development is not blocked.
- `LocalApiGuard` (same folder, no ASP.NET types, so the rules are testable without a host) checks
  three things in this order:
  1. the `Host` header names this service's loopback endpoint - any website can point its own name
     at 127.0.0.1, and the Host header is what separates that from a local caller;
  2. the `Origin`, when sent, is the CapFrameX frontend - this is what stops a page from driving
     the service, since a browser always sends it cross-origin;
  3. the token matches.
  Host is judged first on purpose: a caller already out of bounds learns nothing about the token.
- `LocalApiGuardMiddleware` runs in front of every route. Refusals answer `application/problem+json`
  with 401 or 403 and never name the failed check; the reason goes to the log only. Asserted by a
  test, because a helpful error message here is an oracle.
- The event stream may take its token from the query (`access_token`), because `EventSource` cannot
  set request headers; every other route rejects a query token, since it ends up in logs.
- CORS lost the `tauri://localhost` origin - the Tauri scaffold is superseded by the CEF host.

The endpoint tests host the real API through `WebApplicationFactory`, so they fail if the
middleware is ever dropped from the pipeline - which unit tests of the policy alone would not
notice.

Not yet done from B1: `Service.Api` is still an executable rather than the library the two
composition roots map, and the token is not yet written to a file the desktop host can read.

## 2026-09-20 - Start model and token hand-over

Decision recorded in the Windows and Linux plans: the **frontend starts first** and starts the
service; started on its own the service is an ordinary console application with a visible console,
which is the diagnostic path and the reason its project stays `OutputType=Exe`. A frontend that
finds a running service through `GET /api/health` attaches to it rather than starting a second one.

Both orders have to end with the frontend knowing the session token, and it must never travel on a
command line, where any process could read it from the process list:

- frontend first: the token goes in the child process environment (`CAPFRAMEX_SERVICE_TOKEN`);
- service first: it generates its own.

Either way the service publishes it to `<runtime directory>/service.token`, rewritten per start and
removed on shutdown, for a frontend that did not start it. `SessionTokenStore` (shared, 11 tests)
owns that logic; the one platform-specific part is behind `ISecretFileWriter`:

- `WindowsSecretFileWriter` replaces the file's ACL with the current user alone and **switches
  inheritance off** - a runtime directory that inherits "Users: read" would otherwise hand the
  token to every account on the machine, and an added rule does not remove an inherited one. Four
  tests assert the resulting ACL, including that no inherited entry survives. Setting the DACL had
  to go through `FileInfo`: a plain write handle lacks `WRITE_DAC` and the first implementation
  threw `UnauthorizedAccessException`.
- `PosixSecretFileWriter` creates the file, applies mode `0600`, then writes - so the token never
  exists on disk under the process umask. Verified on Linux later; it cannot run on Windows.

New project `CapFrameX.Service.Windows.Platform` holds the Windows side.

## 2026-09-20 - The two composition roots exist

`CapFrameX.Service.Api` is a library now, not an executable. It exposes `AddCapFrameXApi` and
`MapCapFrameXApi`; routes live there and nowhere else, so both hosts map the same endpoints and the
contract cannot drift between the platforms. `Worker.cs`, the project template's stub, is gone.

- **`CapFrameX.Service.Windows`** (`net10.0-windows`, console app, `requireAdministrator` manifest):
  checks elevation first and exits with a distinct code rather than serving half an API - PresentMon
  needs a real-time ETW session and PawnIO its device, so there is no degraded mode. Also refuses to
  start when the port is taken. `WindowsAppPaths` keeps the 1.x locations so both generations see
  the same settings and captures; portable mode is switched on by `portable.json` next to the
  binaries.
- **`CapFrameX.Service.Linux`** (`net10.0`, console app): same shape, XDG paths, no elevation - the
  Vulkan layer needs none and the kernel exports its telemetry to everyone.
- Both publish the session token on start and revoke it on shutdown, and both take one from
  `CAPFRAMEX_SERVICE_TOKEN` when the frontend started them.
- `POST /api/app/shutdown` is the deliberate "Exit": the service outlives the frontend on purpose,
  so closing the window must not stop it. It answers before stopping, because a caller that gets no
  response cannot tell a shutdown from a crash.

The API tests no longer host a `Program`; they build a host through the two extension methods, which
is exactly what a composition root does - so they fail if a host ever has to add the guard itself.

Verified against the running elevated service, not only in tests: `401` without a token, `200` with
the token read from the published file, `403` from a foreign origin, `202` on shutdown, process
gone, token file removed.

Known limitation: a *forced* kill cannot run the shutdown hook, so the token file survives it. That
is not an opening - the token only authenticates against a service that is running, and the next
start overwrites it - but a frontend must treat the file as a hint and confirm with
`GET /api/health`, never as proof that a service is there.

## 2026-09-20 - The database now exists

It did not before: the `InitialCreate` migration had been written in December but **never applied**.
Neither host referenced `CapFrameX.Service.Data`, no `DbContext` was registered, and no database
file existed on a developer machine. The schema was a file in the repository, nothing more.

- `AddCapFrameXDatabase(paths)` registers the context and the three repositories, and
  `DatabaseMigrationService` applies pending migrations before the service answers. Migrations, not
  `EnsureCreated`: an installation holding a user's records has to be upgraded, not recreated.
- The path comes from `IAppPaths.DataDirectory`, not from a hard-coded `LocalApplicationData` - the
  old `CapFrameXDbContextFactory.GetDefaultDatabasePath()` ignored both portable mode and the XDG
  layout. That factory stays for the EF design-time tools only.
- Both hosts register it, so Windows and Linux create the same schema in their own place.

Verified live: starting the Windows host logs `Applying 1 database migration(s):
20251226142228_InitialCreate`, creates `capframex.db`, and the database tool reads the three tables
back.

**Schema tests now run against real SQLite** (`SchemaMigrationTests`), not the in-memory provider,
which ignores relational constraints and would have let all of this pass. That immediately turned
up a property worth knowing before the record importer is written: **`Session.SuiteId` is a
mandatory foreign key**, so importing a capture file means creating or choosing a suite for it -
there is no loose session. The plan's item to move `Service.Data.Tests` off the in-memory provider
is started rather than finished: the existing repository tests still use it.

Also: EF Core moved 9.0.0 -> 10.0.1 to match the target framework.

### Open: dependency advisories

`dotnet build` reports two `NU1903` warnings that predate this work and are not resolved by the EF
upgrade: `SQLitePCLRaw.lib.e_sqlite3` (2.1.10, still 2.1.11 under EF 10) and `Microsoft.OpenApi`
2.3.0, both "known high severity". Neither has an obvious fixed version on the feed. They ship in a
service that runs elevated on Windows, so they want a decision rather than a warning everyone
scrolls past.

## 2026-09-20 - Dependency advisories, and what the design-time package was shipping

Asked whether `SQLitePCLRaw.lib.e_sqlite3` works on Linux. It does - the package carries
`libe_sqlite3.so` for linux-x64 plus arm64, musl and more, and a cross-publish of the Linux host
from Windows picks up the right one and no Windows DLL. Following that up cleared the build of
security warnings and turned up something bigger:

- **`SQLitePCLRaw`**: the advisory covers `<= 2.1.11`; pinning `SQLitePCLRaw.bundle_e_sqlite3` to
  2.1.13 resolves it. EF Core also moved 9.0.0 -> 10.0.1 to match the target framework.
- **`Microsoft.OpenApi`**: advisory covers `<= 2.7.4`, fixed in 2.7.5; pinned to 2.12.2.
- **`Microsoft.EntityFrameworkCore.Design` was shipping build tooling.** It arrives with
  `Microsoft.CodeAnalysis.Workspaces.MSBuild` and `Microsoft.Build.Tasks.Core`, which is also where
  the six `System.Security.Cryptography.Xml` advisories came from. `PrivateAssets=all` was already
  set and did *not* prevent it: a publish of the Linux service contained `BuildHost-net472/` and
  `BuildHost-netcore/`. Moving the package out of `Service.Data` and into the `CapFrameX.DatabaseTool`
  startup project took the publish from **85 files to 39** and removed those directories.

Result: `dotnet build` of the Linux solution reports **no advisories at all**; the Windows solution
reports them only for `CapFrameX.DatabaseTool`, a developer tool that is not part of a service
install. The migration command moved with the package and is documented in the Data project's
README; the services still migrate themselves at start, so nothing is run by hand on a user's
machine.

The migration workflow is verified, not only documented: with `dotnet-ef` 10.0.12 installed,
`migrations list` finds the context through the tool as startup project, and an `add` / `remove`
round trip works. The probe migration came out **empty**, which is the point - the model matches
the snapshot, so the design-time setup survived moving the package.

That round trip did regenerate `CapFrameXDbContextModelSnapshot.cs`: `ProductVersion` 9.0.0 ->
10.0.1 and `ToTable("X")` -> `ToTable("X", (string)null)`, an EF 10 codegen change. No table or
column changed. It is committed rather than reverted, because a stale snapshot would mix this noise
into the next real migration.

## 2026-09-20 - B2 started: reading capture files

`CapFrameX.Service.Records` exists and reads the capture format CapFrameX 1.x writes. It
**references** `CapFrameX.Data.Session` rather than reimplementing the model: records travel
between machines and between both generations, so a second parser would only find new ways to
disagree with the files users already have.

`RecordFileReader` returns a result, not an exception. The indexer walks a directory the user
controls, where a half-written file, a leftover from a crashed capture and anything else ending in
`.json` are all normal; each of those has to skip one file, not stop the scan.

Two things the tests turned up, both worth keeping in mind for the indexer:

- **`SampleTime` is an integer**, not a timestamp, and `CreationDate` carries sub-second precision
  with a `Z` suffix. The first hand-written fixture guessed wrong and the reader rejected it.
- **A JSON object without a `Runs` array throws `ArgumentNullException`**, not `JsonException`:
  the legacy `[JsonConstructor]` receives null and passes it to `new List<ISessionRun>(null)`. The
  reader therefore catches broadly on parse - deliberately, because the input is user-controlled
  and the contract is "skip the file".

Tests: 12 against hand-written fixtures, plus two that read the **running user's own capture
folder** when there is one. On this machine that is **306 real captures, all of them readable**.
The fixtures pin the shape the reader expects; the folder test pins that the shape is the one real
files have. It skips where no captures exist, so a green run on a build agent is no evidence it ran.

Still open in B2: the `AddRecordSource` migration, the summary projection with duration and
sparkline, the indexer with its file watcher, and the `/api/records` endpoints.

## 2026-09-20 - B2: record summaries and the sparkline

`RecordSummaryFactory` projects a capture onto what the list shows: name, game, process, hardware,
duration, run and frame counts, and a sparkline. Two decisions worth keeping:

- **Duration is the span the frames cover**, summed per run, not the frame count times a frame time
  - a capture with dropped frames or several runs would otherwise be misreported.
- **Metrics a capture does not carry are flagged, not zeroed** (`HasPcLatency`, `HasDisplayChange`),
  so the list can say "this capture has no latency" instead of showing 0 ms.

`FrametimeSparkline` uses **min/max decimation**, not sampling or averaging. The sparkline's job is
to show whether a capture stuttered, and a single 200 ms frame among ten thousand 16 ms ones
vanishes under an average and is missed entirely by every-nth sampling. Tests pin exactly that: a
spike survives, the lowest frame time survives, and a rising series stays rising - a sparkline that
reorders its points would be a lie.

Verified against reality: **all 306 captures in the running user's folder** read, and every one of
them produces a usable list entry - a name, at least one run, frames, a duration above zero and a
sparkline within budget. That test skips where no captures exist.

## 2026-09-20 - B2 complete: the index, the watcher and `/api/records`

The remaining three pieces of B2, which together make a folder of capture files appear in the
frontend as a list.

**Schema** - `Session` gained the record source (`SourceFilePath`, `SourceFileSize`,
`SourceModifiedUtc`, `IndexVersion`) and the list projection (`DurationSeconds`, `RunCount`,
`FrameCount`, `SparklineJson`, `HasPcLatency`, `HasDisplayChange`); `SessionRun.CaptureDataJson`
and `SensorDataJson` became optional. Migration `20260920153818_AddRecordSource`. Two indexes carry
rules rather than performance: `SourceFilePath` is **unique and filtered to rows that have one**,
so a file cannot be indexed twice while self-recorded sessions do not all collide on NULL, and
`IndexVersion` finds the rows a changed projection has to re-read. `IsRequired()` on the two JSON
columns had to go first - it silently overrode the nullable properties, and EF emitted no
`AlterColumn` at all.

**The frame data is not copied into the database.** The capture file stays the record; the table is
an index over it. Copying the frames in would double the storage and create a second version of the
same capture that can drift from the first - and CapFrameX 1.x keeps writing those files.

**`RecordIndexPlanner`** decides what a scan means, apart from both the file system and the
database, so the rules are testable on their own: a file not in the index is *added*; a file whose
size or last write time differs is *updated*; a row below the current `IndexVersion` is *updated*,
which is how a changed projection re-reads everything without a schema migration; a row **above**
it is left alone, so an older service sharing a database does not undo a newer one; an indexed
record whose file is gone is *removed*; and a row without a source file takes no part at all,
because a scan of the folder says nothing about a session the service recorded itself. Paths are
compared the way the platform compares them - ignoring case on Windows only.

**`RecordIndex`** applies the plan, and **`RecordIndexer`** keeps it following the folder: a
start-up scan, then a `FileSystemWatcher` whose events are coalesced into one scan after the folder
has been quiet for `SettleDelay` (2 s by default). Writing one capture raises several events and
the last can arrive well after the first, so scanning on the first would read a half-written file.
Three details that are deliberate:

- **The watcher is created before the first scan**, not after: a capture written in between is then
  either caught by the watcher or still found by the scan. The other order has a gap where it is
  neither.
- **Every change ends in a full scan.** The planner is cheap, and a scan cannot get out of step
  with the folder the way a queue of individual file events can - a dropped event, a rename, a
  watcher buffer overflow all come out the same.
- **A file that could not be read costs one file, not the scan**, and nothing is stored for it, so
  the next scan sees it as new and tries again. The folder belongs to the user, where a leftover
  from a crashed capture or something that merely ends in `.json` are normal.

**Events** - background work below the API reaches the event stream through
`IBridgeEventPublisher` (in `Service.Core`), which `BridgeEventStream` implements explicitly. Only
a scan that actually changed something publishes `records.changed`; the frontend reloads the list
on it, so an unreadable file must stay silent.

**`/api/records`** serves the index, newest first, with `search` (game or process, case ignored,
and `%` is a character rather than a wildcard because it comes from a search box), `skip`/`take`
and a total; `/api/records/{id}` returns one record or a 404 problem. `AverageFps`, `P1Fps` and
`P99Fps` are **deliberately null**: the index computes no metrics, and their definitions belong to
B3 over `CapFrameX.Statistics.NetStandard`, where parity with 1.x is pinned. Inventing them here
would risk two different answers to the same question.

Both hosts register the index after the database - hosted services start in registration order and
the migration step runs to completion before the next one begins, which is what keeps the first
scan from meeting a schema that is not there yet.

Verified: `dotnet test` over all five shared suites - Shared 64, Api 27, Data 33, Records 46,
Application 19 - all green. The watcher tests were checked for vacuity by disabling
`EnableRaisingEvents`: the three that claim to need it then fail.

Known gaps: `RecordsController` exposes no detail endpoint yet (frame data for the analysis view is
B3), and the record list shows no FPS until B3 lands. A leftover `CapFrameX.Service.Windows.exe`
from an earlier session holds its own build output, so the host was verified with `-t:Compile`
rather than a full solution build.

## 2026-09-20 - Schema diagram

`dev-plans/database/cx2-database-schema.html` - the three tables with every column, both
relationships, the indexes and what each one is for, and the two shapes a `Sessions` row takes
(indexed capture file versus recorded by the service). It follows the architecture diagram's design
so the two read as one set.

The page is generated by `dev-plans/database/generate.py` from a single column description, so the
entity boxes and the reference tables cannot drift apart and the SVG geometry is placed rather than
guessed. After a migration, update the description in that script and run it again; editing the
HTML by hand undoes both. The description is the schema as `CapFrameXDbContextModelSnapshot`
states it, which is the file to re-read when they disagree.

## 2026-09-20 - B3: the analysis over the 1.x statistics

`CapFrameX.Service.Analysis` turns a capture into what the analysis view shows. **It computes no
statistic of its own.** Every number comes from `FrametimeStatisticProvider` and every sequence
from `SessionExtensions`, the same code the desktop app runs, so the two cannot disagree about what
a percentile is. What the project does own is the mapping - which window, which run, which sequence
a metric needs - and that is what the tests are about.

**`MetricCatalog`** names the metrics for the frontend (`p95`, `onePercentLowAverage`, …) and marks
which sequence each needs. Two things it settles:

- **Three metrics need the GPU-active column, not the frame times.** `GpuActiveAverage`,
  `GpuActiveP1` and `GpuActiveOnePercentLowAverage` share their branch inside the provider with
  `Average`, `P1` and the 1% low average. Feeding them frame times returns the plain metric under a
  GPU label - a wrong number that looks right. They are computed from
  `GetGpuActiveTimeTimeWindow` and come back empty where the capture has no such column.
- **The catalogue lists exactly what the provider can compute**, pinned by a test that walks every
  `EMetric` and compares "the provider returns a number" against "the catalogue offers it". Frames
  per watt needs power data and a coefficient, so the provider answers `NaN` and the catalogue
  leaves it out rather than offering a tile that never fills.

**Frame pacing** is the split 1.x draws as a pie: stutter and low-FPS time percentages from the
provider, smooth as the remainder. The **spikes are the very frames the stutter percentage is made
of** - same rule, same moving average - so the count on the card and the share behind it can never
tell different stories.

**Parity tests** compare the adapter against the provider called directly, per metric, under
outlier removal and inside a window, plus the frame pacing, the L-shape and the rounding digits.
One of them pins something subtle: the service reads frame times **as points**, because a spike has
to keep the time it happened at, and that path has to select the same frames as the plain value
path. They also run over **every capture in the running user's folder**, where dropped frames,
several runs and a first frame time of zero are real rather than imagined. Checked for vacuity by
dropping the outlier argument in the adapter: four of them turn red.

**Two deliberate departures from 1.x**, both recorded because they are deviations rather than
oversights:

- **Latency is read from the capture data**, not through `GetPcLatencyPointTimeWindow`, which
  returns nothing unless every run also carries sensor data. Latency comes from PresentMon and
  sensor readings do not, so that guard hides the latency of every capture recorded without
  hardware monitoring - and the record list, which reads the column directly, would promise a value
  the analysis never delivers.
- **Only two outlier methods are offered.** `ERemoveOutlierMethod` declares five; the provider
  implements `DeciPercentile` and returns the sequence unchanged for interquartile range, three
  sigma and two-and-a-half sigma. Accepting those would put a setting in the UI that does nothing,
  so the API refuses them and names the two that work.

**`SessionCache`** keeps parsed captures in memory between calls, bounded by **frame count rather
than entry count**: captures differ in length by two orders of magnitude, so counting them would
either waste memory on short ones or run out on long ones. The file's size and modification time
are part of the key, so a capture rewritten on disk is a different entry rather than a stale one,
and a capture larger than the whole cache is served but not kept.

**`/api/records/{id}/analysis`** and **`/api/records/{id}/series`** serve it, through
`RecordAnalyzer`, which is the one place that puts index row, file and analysis together. The
series is **columnar** - one time axis, every other column indexed by it - and **removes no
outliers**, because dropping frames from one curve would misplace every point after the first. A
column that has no value for a frame carries `null` there, which a chart draws as a gap rather than
a drop to the floor. Everything a caller names is returned or refused: an unknown metric or curve
is a 400 listing the known ones, an unknown record a 404, and a record whose file has gone a 409
rather than an empty chart.

**The record list now carries its metrics.** `Sessions` gained `AverageFps`, `P1Fps` and `P99Fps`
(migration `20260920164331_AddRecordMetrics`), filled by `RecordIndex` **through the same analysis
adapter** - this is what B2 left open on purpose, and a second calculation here is exactly how the
list and the open record would come to disagree. `RecordIndexPlanner.CurrentIndexVersion` went to
**2** with it, so every already-indexed row is re-read on the next scan without a schema migration
filling in numbers that were never computed. That path has its own test.

Verified: all six shared suites green - Shared 64, Api 39, Data 33, Records 46, Application 22,
Analysis 114 - and both solutions build. The real-capture parity test ran rather than skipped, over
the 306 captures in this machine's folder.

Known gaps: `RecordDetailDto`, `PATCH` and `DELETE /api/records/{id}` are still open from section
5.4, as are the settings endpoints; the analysis is reachable only by record id, so a capture that
is not indexed cannot be analysed.

## 2026-09-20 - 5.4: the record detail, editing and deleting

**`GET /api/records/{id}` now returns `RecordDetailDto`** - the summary from the index row, the
machine and the runs from the capture file, and the chips above the chart. It reads the file, so a
record whose capture has gone answers 409 rather than a view that renders and says nothing.

`RecordDetailFactory` composes the chips server-side. Two rules worth keeping:

- **A platform switch has three states.** CapFrameX writes "Enabled", "Disabled", or an empty
  string where it could not find out, and "not known" is not the same claim as "off" - so the DTO
  carries `bool?` and the unknown case is `null`.
- **The switches that are on share one pill**, and a capture with none gets no pill at all. They
  are only interesting together, and a row of "Disabled" chips says nothing a reader wants.

**`PATCH /api/records/{id}`** writes the correction into the capture file, because the file is the
record: the change has to survive being copied to another machine, and CapFrameX 1.x reads the same
files. The editable set is exactly the one 1.x allows - game name, comment, processor, graphics
card, memory, motherboard, resolution. Four things the tests pin:

- **A field left out is left alone; an empty string clears it.** That is what makes it a patch, and
  a client editing only the comment must not blank hardware it never sent.
- **A patch that changes nothing does not write.** Rewriting would change the file's timestamp,
  wake the watcher and re-index a record for no reason.
- **The edit is read fresh, not from the session cache.** The cached parse is shared with whoever
  is looking at the record right now, and mutating it would show them an edit that has not been
  written - or, if the write fails, one that never will be.
- **The index re-reads that one record immediately** (`RecordIndex.RefreshAsync`), storing the new
  size and time, so the next request answers with the edit and the watcher's next scan finds
  nothing to do.

The file is serialised into memory and moved into place rather than written over directly: this
overwrites something the user cannot get back, and a failure halfway through a direct write would
leave a truncated capture where a whole one was. The scratch file ends in `.tmp` so a scan cannot
pick a half-written capture up as a record.

**`DELETE /api/records/{id}` never unlinks a capture.** A record is hours of benchmarking that
cannot be recaptured, so it goes to the platform's trash behind a new port, `IFileTrash`:

- **`WindowsFileTrash`** calls `SHFileOperation` with `FOF_ALLOWUNDO`. Worth recording: the first
  attempt declared the struct with `Pack = 1`, which is what most examples on the web show, and it
  crashed the test host with an access violation inside `shell32`. The shell reads the fields at
  the offsets its own compiler chose; with default alignment it works. The test goes through the
  real recycle bin, because a fake would only assert that we wrote the call we wrote.
- **`XdgFileTrash`** implements the freedesktop layout: `files/` and `info/` under the trash home,
  a percent-encoded `.trashinfo` record, and a fresh name when one is taken. The info file is
  created with `CreateNew` *before* the move, which is how two programs trashing the same name at
  once each get a name of their own - the file system decides rather than a check-then-write. All
  of it is testable on Windows, since it is file operations and a text format.
- **A capture that refuses to move keeps its record.** Dropping the row while the file is still in
  the folder would only bring it back on the next scan, under a new identity and without its
  history.

`AddCapFrameXRecordIndex` was split from `AddCapFrameXRecordWatcher`: editing a record needs the
index to re-read it, while a background scan is a thing a host runs and a test would rather not.

Verified: Shared 64, Api 57, Data 33, Records 70, Application 25, Analysis 114, Windows platform
13, Linux 35 - all green, both solutions build.

Known gaps: the record list still takes only `search`, `skip` and `take`, not the `game`, `from`,
`to` and `sort` filters section 5.4 sketches; the settings endpoints and `settings.changed` are
untouched. Four projects still carry package references NuGet reports as redundant
(`System.Text.Json`, `System.Threading.AccessControl`, `System.Security.Principal.Windows`,
`System.Runtime.CompilerServices.Unsafe`); they predate this work and were left alone.

## 2026-09-20 - The record list filters

`GET /api/records` now takes `game`, `from`, `to` and `sort` beside the `search`, `skip` and `take`
it already had, and `GET /api/records/games` returns the games the index holds - the filter chips
are built from that rather than from whatever happens to be on the current page. The querying moved
out of the controller into `RecordLibrary`, next to the other record services.

- **`search` and `game` are different questions.** `search` is the box the user types in, matched
  against game and process as a substring with `%` and `_` as ordinary characters. `game` is a chip
  they picked from the games that exist, so it matches the whole name - "Portal" must not drag in
  "Portal 2".
- **`to` is inclusive.** A capture taken at the exact second the user asked up to is inside the
  range they asked for.
- **`sort` is one parameter**, with a leading `-` for descending, because a sort is one decision
  and that is the convention someone typing a URL will guess. An unknown field is a 400 listing the
  known ones, like the metrics and series parameters before it.
- **A record whose metric was never computed sorts last either way.** "Not measured" is not
  "slowest", and a record the index has not caught up with must not head a list sorted by frame
  rate. Pinned by a test that fails if the null handling goes.

The order ends in the record identity so it is total. Worth being precise about what that is worth:
the test pins that identity is the last key - reversing it fails - but **it does not prove the list
would be wrong without it**, because SQLite returns these rows in the same order either way. The
clause is there so the order does not depend on that happening to stay true.

Verified: Shared 64, Api 76, Data 33, Records 70, Application 25, Analysis 114 - all green, both
solutions build.

## 2026-09-20 - Settings, and what changing one does

`GET` and `PATCH /api/settings` carry three sections: the analysis options, the capture folder and
the theme. The defaults are the ones CapFrameX 1.x ships, so a record analysed in either
application gives the same numbers until the user says otherwise.

**A setting that does nothing until the next start is not a setting.** The store is a singleton
holding the *live* objects: `AnalysisSettings`, which the statistics provider reads on every call,
and `RecordIndexOptions`, which the indexer watches. Both are updated in place rather than
replaced, because the provider and the indexer hold them by reference and a new instance would
leave them on the old one. Three tests pin the effect rather than the value - changing the
stuttering factor changes the next frame pacing, changing the rounding changes the next metric, and
changing the folder moves the index.

**The folder can move while the service runs.** `RecordIndexOptions.CaptureDirectory` is no longer
fixed at start-up; setting it raises `Invalidated`, the indexer disposes its watcher and takes up
the new folder, and the scan that follows drops the records of the old one - the index describes
the folder being observed, and the files themselves are untouched. `Invalidate()` is the same
channel without the move, for when what the index *stores* has to change.

**Changing the rounding digits marks every record for re-reading.** The list shows numbers the
index computed once; without this it would disagree with the record it opens in the last decimal
place until each capture happened to be touched again. `IndexVersion` goes to 0 and the watcher
rescans - the version column doing what it was built for. Only the rounding digits get this
treatment, because everything else is read per request.

**Validation is where the quiet failures are.** Rounding digits outside 0 to 15 make `Math.Round`
throw, which the statistics provider catches and turns into a metric that is silently absent; a
stuttering factor of one or less reports a perfectly even capture as stuttering the whole way
through. The whole patch is checked before any of it is kept, so one bad value changes nothing
rather than half of what was asked for, and the answer names every fault at once rather than making
the user find them one request at a time.

Two smaller decisions:

- **A separate file**, `ServiceSettings.json`, beside 1.x's `AppSettings.json` rather than inside
  it. Two applications rewriting one file would each drop what the other had added.
- **The capture folder is stored as null when it is the platform's own**, not as the resolved path,
  so a portable installation moved to another drive does not carry a path that no longer exists.

The analysis endpoint now starts from the configured options and lets the query override them, so
the tile row and the L-shape a user chose are what they get without the frontend repeating them on
every request. `OutlierMethods` moved out of the API into the analysis project, where the settings
validator needs it too.

Verified: Shared 64, Api 89, Data 33, Records 70, Application 50, Analysis 114 - all green, both
solutions build. The two live-effect tests were checked for vacuity by not applying the stuttering
factor and by skipping the re-projection; both turn red.

**Not a gap, a decision** (confirmed the same day): section 5.2 originally had the indexer read
1.x's `ObservedDirectory` out of `AppSettings.json`. It does not, and it will not. The index is
what the service knows about records now, and a second place to configure where they live is one
that can disagree with it - silently, because nothing would say which of the two won. The capture
directory is the service's own setting, starting at the platform's folder; a user who keeps
captures elsewhere says so once. Section 5.2 and 5.4 were corrected to match.

## 2026-09-20 - Import, and the reversal of D3

**An imported record carries its capture.** Decision D3 - "the legacy capture file stays the source
of truth, SQLite is an index over it" - was reversed deliberately, with the cost stated: the
running user's 306 captures are 483 MB of JSON that now go into the database. What it buys is that
a record opens whether or not the file it came from still exists, has been moved, or sits on a
drive nobody plugged in.

The folder scan stays for the service's own capture directory, so both shapes exist side by side
and the schema already had room for them: a record either **carries** its capture (imported, or
recorded by the service) or **points at** one (found by the scan). `StoredRecordFactory` rebuilds
the first into the same model the reader produces from a file, which is why the statistics, the
detail view and the chart need to know nothing about where a record came from.

**Identity comes from the capture, not from the file.** `Session.Hash` - what CapFrameX computes
over the runs - is now stored by both paths and unique. One capture is one record however it
arrived: through a scan, through an import, or as the same file copied under another name. The
folder the service already watches is never offered as an import source, for the same reason.

**The payload is stored as the text the file held**, not serialised back from the parsed model.
Several parts of the 1.x model - sensor data most of all - go through converters that are lossy in
one direction, so a round trip would quietly store something other than what the user captured.
Text in, text out.

**What the real captures caught.** The generated fixtures are single-run and carry the handful of
columns the tests assert on. Importing 25 real captures and comparing every metric against the same
analysis run on the file found a difference in exactly one: the adaptive deviation, the only
order-dependent metric in the list. EF returns a capture's runs in whatever order suits it, and
several of these captures have three. Runs now carry a `RunIndex` and are read back in it. Worth
recording twice over: the bug was invisible to every synthetic test, and the metric that exposed it
was the one nobody would think to check.

A second thing the fixtures were lying about: every generated capture carried the same `Hash`, so
the first dedupe test looked like a bug in the dedupe. Generated captures now get their own.

**The first import is offered once.** `GET /api/records/import/sources` suggests folders out of
CapFrameX 1.x's `AppSettings.json` - `CaptureRootDirectory` and `ObservedDirectory`, resolving the
`MyDocuments\` token it writes - with a capture count each. That is the whole of the legacy
relationship: read once, to make a suggestion, never followed afterwards. `settings.import.offered`
remembers the answer, whichever way it went, and importing sets it too.

Verified: Shared 64, Api 102, Data 33, Records 70, Application 69, Analysis 114 - all green, both
solutions build. The run-order test was checked for vacuity by reversing the ordering; it turns
red.

Known gaps: a single capture file can be imported by naming it, but there is no upload endpoint -
the path has to be reachable by the service, which is true for a local frontend and not for
anything else. Nothing removes an import source from the suggestions once it has been imported;
re-importing it is cheap and answers "already known", but the count still shows.

## 2026-09-20 - The frontend: F0, F1 in part, F3, and the analysis slice

**F0 - the toolchain.** Angular 18 to **21**, `application` builder (esbuild), **zoneless**, ESLint
and Vitest. All three acceptance commands are green: `npm run build` (initial **72 kB** transfer
against a 300 kB budget), `npm test` (15), `npm run lint`.

Angular **22 was not reachable**: it wants Node 22.22.3, 24.15.0 or 26, and this machine has Node
24.13.0. 21 is the highest that installs here. Also worth knowing for anyone repeating the upgrade:
`ng update @angular/cli --name <migration>` always fetches the *latest* CLI, so the optional
migrations could not be run either - the `application` builder configuration was written by hand
instead, which the build then proved correct.

Removed on the way: `ngx-echarts` (an unused wrapper that pinned Angular 18 - `echarts` itself
stays, lazily, for M4), the Tauri packages from `package.json`. `src-tauri/` stays: removing it is
WP-H3 and depends on H1 confirming the CEF host, which decision D1 still has open.

**The hard-coded API URL is gone.** `RUNTIME_CONFIG` reads `window.__CX__` - base URL and session
token - which the desktop host sets before any page script. Under `ng serve` there is no host, so
the token is empty and the service refuses and says so, which is better than a frontend that
silently talks to nothing. One interceptor adds the token, prefixes `/api/...` and turns
problem-details bodies into the service's own sentence; "Http failure response for ..." helps
nobody. A `SILENT` context exists for the health poll, because a poll that exists to notice the
service is gone must not report that news every five seconds.

**F1 in part.** `tokens.css` holds the token table from section 2.3, light and dark, plus the
eight-colour series palette and the type, spacing and control scales the mockup implies. The
mockup's own `--color-*` names are mapped onto the `--cx-*` tokens at the bottom of the file, which
is what will let the reference page render the mockup markup unchanged. The icon sprite is built
from Tabler by `tools/build-icon-sprite.mjs` and committed - 4.5 kB for fourteen icons.

**F3 - the shell.** Rail, workspace, status bar, nine lazy routes. The rail is declared once in
`rail-items.ts` and the routes follow it, so adding a view is two entries and nothing else. The
status bar carries the service light and the error surface.

**The analysis slice (F5, and F7 apart from the chart).** `RecordLibraryStore` and `AnalysisStore`
are signal stores, no state library. The library reloads on `records.changed` from the event
stream, so an import or a deletion - in this window or another - appears without a refresh. The
workspace shows the chips, the configured stat tiles, the frame pacing card and the latency card,
all from the service's own analysis, so the numbers are the ones the desktop application computes.

`BridgeEvents` replaces the old SSE service: the token goes in the query string because
`EventSource` sends no headers, `Last-Event-ID` is carried across our own reconnects because the
browser only sends it on its own, and the backoff resets on a connection that actually **opened**
rather than on the attempt - a service that accepts and immediately drops would otherwise spin.

Not done, and not claimed: **F2** (the kit exists as the components this slice needed - icon,
sparkline, chip, stat tile, card, record card, search field, page header - but there is no
`/dev/kit` showcase and no axe check), **F4** (no mockup reference page, so no screenshot diff),
**F6** (no chart - the workspace has a placeholder where it goes), **F8** (the settings view is
still a placeholder, although the endpoints behind it are finished), and the Inter font is not
bundled, so the type falls back to the system face and the screenshot test F4 needs cannot be
stable yet.

## 2026-09-20 - Running the two halves together for the first time

The service and the frontend had never been started at the same time. Every layer had tests and
every layer passed; the seams between them had never been touched. Three of them were broken.

**The default port was CapFrameX 1.x's.** 1.x serves its metrics API on 1337 by default
(`WebservicePort`), so with 1.x running - which is the whole premise of the transition - the 2.0
service refuses to start, correctly and uselessly. The default moved to **17337**, the port is
overridable through `CAPFRAMEX_SERVICE_PORT` the way the token already was, and the service now
writes the port it actually bound to `service.port` beside the token, so a frontend that did not
start the process can still find it. A test pins the default against 1337 and against the copy of
the number the test host needs as a compile-time constant - which is how the first attempt was
caught, as ninety-nine API tests failing for one hard-coded `127.0.0.1:1337`.

**The record list never asked for anything.** The store built its request out of
`toObservable(computed(...))`, whose emission is driven by an effect. Nothing ticked the
application, so the effect never ran, and the list sat on "Loading…" forever while the status bar
beside it said the service was connected. It is an `httpResource` now, which is eager and re-runs
when its request computation changes - no effect in the path at all. The unit test that reproduces
it passed against the old code as well, because `TestBed.tick()` supplies exactly the thing the
browser did not; what settled it was counting requests in the service log across a browser run.

**Every component's outermost style rule missed its element.** `host: { class: 'cx-thing' }` puts
the class on the host, but a `.cx-thing` rule inside the component's styles is scoped to the
template, which the host never matches - so every width, padding and display meant for a host
element was silently dropped, and the 188px record list spanned the whole window. All twelve
components now use `:host`. No test would have caught this; it took looking at the rendered page.

Also added: `tools/dev-host.mjs`, which serves the built frontend on port 4200 - the origin the
guard accepts - and injects `window.__CX__` from the token and port the running service published.
It is what the CEF host will do, so the frontend can be run against a real service today and needs
nothing from the build to find it.

**What the run proved.** 306 real captures indexed and listed, analysis, series, detail, settings
and import endpoints answering, the guard giving 401 without a token, 403 for a foreign origin and
200 for the dev origin, the CORS preflight allowing `x-capframex-token`, the event stream
delivering heartbeats with an id to resume from, and every one of the eleven DTO shapes the
frontend reads matching the service's JSON key for key - no missing field, no extra one. The
analysis view shows the real numbers for a real capture: 113 avg, 128 P95, 30 1% low, 97.9% smooth,
three spikes, and "this capture does not carry latency" where it does not.

## 2026-09-20 - F6 and F8: the chart, and settings

**The last of the fragile pattern is gone.** `AnalysisStore` still read the open record through
`toObservable(...)`, the construction that left the record list loading forever. It worked in the
browser - but by luck: `selectedId` is set by an effect after construction, and by then the
application happened to be ticking. Two `httpResource`s now, which are eager and skip the request
by returning `undefined` while nothing is selected. Its tests include the case that matters for
resources: reading `value()` in an error state throws, so both are read through `hasValue()`.

**F6 - the chart.** uPlot on canvas, four tabs (frame times, FPS, L-shape, distribution), drag to
zoom, the theme bridge, and the spike annotation. Three things worth keeping:

- **The x axis is not time.** uPlot reads an x scale as unix timestamps by default, so twenty
  seconds of capture came out labelled 1/1/1970. `scales.x.time = false`.
- **The annotation is a DOM element, not canvas.** It is a label with text in it, and text drawn on
  canvas is text no screen reader reaches and nobody can select.
- **It is placed from uPlot's own hooks** (`ready`, `setScale`, `setSize`), not after the
  constructor. Measuring right after `new uPlot(...)` put the "374 ms spike" pill outside the plot,
  clipped to "4 ms spike" - which looked like a wrong number from the service and was not: the
  service had 373.77 ms at 17.58 s, exactly where the peak is.

Only the two curves that need frame data are fetched, and only while one of them is showing: the
L-shape and the distribution already arrive with the analysis, and a series is a megabyte.

**The chart gate is not measured yet** at this point; see the Playwright entry below, which
measures it.

**F8 - settings and import.** The service owns every value: a patch goes out, it validates the
whole thing, and the answer is what the settings now are - so the form cannot show something the
service rejected. The import section lists what `import/sources` suggests, and it suggested the
real thing: CapFrameX 1.x's observed folder, 13 captures, read out of its `AppSettings.json`.

Importing it reported **13 already known, 0 imported**, and the count stayed at 306 - the dedupe
holding across both paths on real data, because that folder sits inside the one the scan watches.

Verified: Api 109, Shared 64, Data 33, Records 70, Application 69, Analysis 114, frontend 20; build
and lint green; the analysis view drawing a real 2254-frame capture.

## 2026-09-20 - Playwright and the chart gate (plan section 2.5)

**Scope.** Browser automation for `CapFrameX.UI`, and with it the M1 chart gate: the largest real
capture must paint in under 150 ms after its data arrives and stay at 50 fps or better under
pan/zoom.

**Files.** `CapFrameX.UI/playwright.config.ts`, `e2e/service.ts`, `e2e/chart-gate.spec.ts`,
`src/app/visualization/chart.ts`,
`CapFrameX.Service.Shared/src/CapFrameX.Service.Application/Records/RecordLibrary.cs`.

**Design decision: the gate runs against the real service and the real database**, not a fixture.
The gate is a statement about uPlot on what CapFrameX actually produces, and a synthetic 100k-point
array would measure the renderer while saying nothing about the pipeline that feeds it. The test
reports itself *skipped* where no service is running, so it never fails a machine that simply has
not started one - which also means a green run is no evidence that it measured anything.

**Result: passed.** First paint 69-75 ms against a 150 ms budget (2.8-3.2 ms of it building the
uPlot instance), 59.9 fps median during a drag-zoom against a 50 fps budget, worst single frame
16.8 ms. The subject is a 107,442-point frame-time series. Median and worst frame both sit on the
60 Hz refresh cap, so the zoom never cost a frame: the number is the display's limit, not uPlot's.
**D5 (uPlot as the primary renderer) is confirmed.**

Two honest limits, both recorded in the plan: the **8-run comparison** half of the gate cannot be
driven until the Comparison view exists (M4), and the **largest capture in the database (126,896
frames) is not what was measured** - the record list loads one page of 200 newest-first with no
sort control, so a user cannot reach it either. The gate measures the largest capture the UI can
actually open and prints both numbers.

**Writing the gate found three real bugs**, which is the point of measuring against the product
rather than a fixture:
1. **Search ignored the file name.** The list shows a file name, but the service matched only game
   and process, so searching for what is on screen found nothing. `RecordLibrary` now also matches
   `SourceFilePath` and `ImportedFrom`.
2. **A partial `cursor.drag` option disabled zooming.** uPlot merges `cursor` shallowly, so
   `{ x: true, y: false }` replaced the whole default object and dropped `dist: 0`; every drag then
   evaluated `rawDX >= undefined`, which is false. uPlot's defaults are already x-only, so the
   option is gone.
3. **The inlined uPlot stylesheet omitted `pointer-events: none` on the crosshair.** The crosshair
   follows the pointer, so it became the event target, and uPlot only accepts events targeting its
   overlay - it discarded every move. The `.u-off` rule (how uPlot hides crosshair and selection)
   and the canvas sizing rule were missing too.

Bugs 2 and 3 together meant **drag-to-zoom had never worked** in any chart, and neither is visible
from the application: the chart looks right, it just ignores the drag.

**The gate only caught them because it counts uPlot's draws** and fails when the drag redrew
nothing. Without that check it reported a comfortable *59.9 fps* - for a page that was doing
nothing at all. Two earlier false greens were removed the same way: the first measured the
auto-selected 2,254-point capture instead of the large one (fixed by clearing marks and resource
timings before the click and polling for a mark with the expected point count), and the second took
its timestamp before uPlot had drawn (fixed by marking from uPlot's `draw` hook).

**Verification.** `npx playwright test` - passed, four consecutive runs within 69-75 ms / 59.9 fps.
`npx ng test` 20 passed, `npx ng lint` clean, `dotnet test` Records filter 13 passed.

**Follow-up.** Re-run the gate against the Comparison view in M4. A sort control on the record list
would make the 126,896-frame capture reachable, for the gate and for the user.

## 2026-12-07 - Mockups for the main views, and the bundled font

**Scope.** Work on 2.0 resumes after eleven weeks on 1.9.2 and 1.9.3. First the look: the central
mockup shows one view in one theme, and the plan asks for a static mockup of every view before it is
built (UI plan, section 10). This step adds them, as a proposal for a more modern interface that
looks the same under Windows and Linux. Second, the font the plan decided on is now bundled (the
open part of F1).

**Files.** `dev-plans/mockups/src/` (`mockup.css`, `mockup.js`, `page.html`, `views/*.html`),
`dev-plans/mockups/generate.mjs`, the generated `dev-plans/mockups/capframex_2.0_ui_mockups.html`;
`CapFrameX.UI/package.json`, `package-lock.json`, `angular.json`, `src/styles/tokens.css`.

**The mockup page.** One self-contained file with a switcher for seven views (Analysis, Capture
while a run is recorded, the Overlay designer, Comparison, Sensors, Settings - Appearance, and the
compact Capture mode of plan section 4a), two themes and three window frames. `generate.mjs` inlines
the style sheet, the script, the Tabler icons the sources name and Inter's latin file, all taken
from `CapFrameX.UI/node_modules`, so the page opens from disk. The state is in the URL
(`#view=capture&theme=light&os=gnome`), and `&bare=1` shows the window alone at 1280 x 800, which
is the form a screenshot baseline (F4) needs. Charts are drawn from seeded series, so every render
is the same picture.

**The platform switch has to show what it changes.** The application is meant to look the same on
every platform, so a switch changes only the window buttons, the corners and the texts the service
supplies per platform (`data-only` in the sources) - at the 30 to 50 % a preview pane scales the
window to, that reads as "nothing changes", which is what the first review reported. The page now
draws the desktop's own bar outside the window (Windows 11 taskbar, GNOME top bar, KDE Plasma
panel), outlines what differs for three seconds after a switch and permanently with
`Differences: Outline` (`&diff=on`), names the number of platform-specific texts of the view below
the window, and offers the window at 100 % with scrolling (`&zoom=100`).

**Pictures to publish.** `&shot=1` shows the window on the platform's desktop without the page's
controls, labelled "UI concept · sample data" (`&label=0` leaves the label out): the games and the
hardware in the mockups are real, the numbers are not, and a picture that travels should say so.
`&bare=1&deco=1` is the window alone including the title bar KWin draws.

**What it keeps.** Rail, context list, workspace; `cx-page-header`, chips, tabs, stat tiles and
cards in that order; the status bar; capability reasons instead of hidden features (PMD without a
device, HWiNFO on Linux, the tray icon on GNOME).

**Where it departs from plan sections 2.2 to 2.4** - none of this is decided:

- **Colours of CapFrameX instead of the host's.** The central mockup was written against a host
  design system and inherited its warm greys. The proposal uses cool neutral surfaces, the brand blue
  `#0271F9` as accent and the lime of the logo for "good". Dark is the first theme, light the second.
- **Rail with labels, 64 px** instead of 52 px with icons only: nine destinations are too many to
  learn from icons, and labels are what GNOME and KDE applications show too.
- **Hairlines of 1 px** in a translucent colour, the fallback of section 2.2, from the start: a
  0.5 px line is a matter of luck at 125 and 150 % under Linux.
- **Weights 400, 500 and 600** (the plan has two): headings and the large values carry 600.
- **A title bar with content**, 40 px: logo, view name, a search field for captures, games and
  actions (`Ctrl K`, new: the plan has no such thing) and the app mode switch, which plan 4a puts
  into the rail footer. The window buttons are drawn as the platform draws them: Windows 11, GNOME
  (libadwaita) and KDE Plasma (Breeze).
- **Nothing the compositor has to supply.** No Mica, no Acrylic, no backdrop blur: solid surfaces
  and one shadow, so the picture is the same on every desktop.
- **The context list is 272 px** by default (plan: 220, resizable from 188 to 360), with a sparkline
  and the average on every record card rather than on the selected one.
- **Analysis** adds the range brush under the chart and the percentile bars of 1.x beside the frame
  pacing and latency cards. "Sensors" is no tab of the analysis here; whether a record's sensor data
  belongs there or in the Sensor view is open.

**Decision the same day (D11): the look adapts to the desktop.** Asked whether the application
should look the same on every platform, as the proposal had it, the owner chose the stronger
adaptation. The page now has two looks, `Adapted to the desktop` (default) and `Uniform`
(`&look=uniform`), and three skins for the first:

- **Windows 11** keeps the palette above and takes Fluent's shapes: 4 px controls, 8 px cards, the
  short accent pill under the selected tab, the outlined switch, text fields with the stronger
  bottom edge, Segoe UI Variable.
- **GNOME** follows libadwaita: no title bar but a header bar per pane (logo over the rail, the
  list's title over the list, search and window buttons over the workspace), no status bar - a
  state pill in the header bar stands in for it and would open the rest -, Adwaita's surfaces and
  9/12/15 px radii, borderless filled controls, a neutral selection instead of an accent-coloured
  one, tabs as pills, headings in sentence case, GNOME's accent, Adwaita Sans (which is Inter).
- **KDE Plasma** follows Breeze: the title bar is KWin's and lies outside the application's area
  (the mockup window is 30 px taller for it, a `bare` screenshot leaves it out), a toolbar holds
  capture, app mode, search and the menu, surfaces are Window/View/Header colours, cards are framed
  views with 5 px corners, the selection is accent-tinted with an accent outline, the selected tab
  carries the accent line on top, Noto Sans.

A skin is tokens, control shapes and the shell's header. No view's markup knows it: the seven view
templates are the same for all four looks, which is the constraint the implementation keeps (UI
plan 6.3, D11). Noto Sans comes from `@fontsource-variable/noto-sans`, a development dependency
that only the mockup generator reads; the application will ask for `system-ui`.

Not decided by this: what a desktop without a skin gets (proposed: the uniform look in the
system's frame), whether KDE's skin reads the user's colour scheme or ships Breeze's two, which
side GNOME's window buttons are on when `button-layout` says left, and whether Windows 10 gets the
Windows 11 skin.

**The font is bundled.** `@fontsource-variable/inter` 5.3.1 (OFL-1.1) is in the build's styles;
the builder copies its seven woff2 files (218 kB in all, each loaded only for its script through
`unicode-range`, 48 kB for latin). The package names the family "Inter Variable", so `--cx-font`
names that first. Korean and Chinese are not in Inter and fall through to the system face - a
second bundled face for them is a decision of the localisation pass (M5).

**Verification.**
- `node dev-plans/mockups/generate.mjs`: 7 views, 76 icons, 264 kB.
- Every view rendered headless (Playwright driving the installed Edge) at its window size: all
  seven in each of the three adapted looks in the dark theme, all seven for GNOME and KDE in the
  light theme, a selection in the uniform look. No script error, and no element larger than its box
  apart from the record list, which scrolls.
- `CapFrameX.UI`: `npm run build` (initial 80 kB transfer, budget 300), `npm run lint` clean,
  `ng test` 20 passed.
- `dotnet test CapFrameX.Service.Windows.sln` with the .NET 11 SDK: Api 110, Analysis 114, Records
  70, Application 69, Capture 66 (6 skipped: they need PresentMon output), Shared 64, Input 47, Data
  33, Telemetry 19, Platform 13 - none failed.

**Found on the way.**
- `release/2.0.0` is **536 commits behind `release/1.9.3`** (merge base 2026-09-23). The legacy tree
  under `source/`, the PawnIO modules, PresentMon and the OSD prebuilts are those of 1.9.1; 1.9.3
  targets .NET 11 while the services target `net10.0`. A merge is due before M2 touches capture,
  telemetry or the overlay.
- Playwright wants browser build 1243, this machine has 1200, so `npx playwright test` (the chart
  gate) does not start until `npx playwright install` ran. The gate was not re-run.
- npm 11 no longer runs install scripts unasked (`esbuild`, `lmdb`, `@parcel/watcher`,
  `msgpackr-extract`). Build, lint and tests work without them.

**Known gaps.** No mockup yet for Aggregation, Report, Cloud and the compact Overlay mode. The
application still wears the tokens of the central mockup: nothing of the proposal is implemented.
The skins are drawn from the toolkits' documented colours and metrics, not compared with a running
GNOME or Plasma session - that comparison belongs to the first build on a Linux machine.
F2 (kit showcase), F4 (screenshot diff), B4 and H1 are open as before.

## 2026-12-07 - CachyOS is the KDE reference system

**Scope.** Planning only. The owner asked what the plans say about CachyOS; they said nothing by
name, and he decided to make it the reference system for KDE Plasma.

**Files.** `CapFrameX_2.0_UI_Implementation_Plan.md` (6.3, 6.5),
`CapFrameX_2.0_Linux_Service_DevPlan.md` (8, phase L0),
`CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md` (distro row).

**Decision.** The manual matrix of the UI plan names CachyOS with KDE Plasma under Wayland where it
had "one KDE/X11 system"; the telemetry matrix names it where it had plain Arch with KDE under
Wayland; the Linux service's L0 has to start on it; an Arch package (PKGBUILD, with a `lib32-`
companion for the 32-bit layer) joins AppImage and `.deb` in the first group of packages.

**Why this one.** Among Steam's Linux users it trades the first place with SteamOS: 16.39 % against
13.89 % in the October 2026 survey, behind SteamOS in July, August and, by one report, November
([GamingOnLinux](https://www.gamingonlinux.com/2026/11/steam-survey-october-2026-shows-an-uptick-for-the-linux-user-share/),
[Phoronix](https://phoronix.com/news/Steam-Survey-August-2026)). It runs Plasma under Wayland by
default, which the UI plan's matrix did not cover at all. And it is the awkward case in two ways
that are worth meeting early: MangoHud, Gamescope and GOverlay from its gaming packages, and
Proton-CachyOS as the default Proton
([CachyOS wiki](https://wiki.cachyos.org/de/configuration/gaming/)).

**What was already covered.** MangoHud and Steam overlay coexistence and the gamescope session are
in the OSD plan (X5), SteamOS and its read-only root in the Linux service plan (8). The CachyOS
Handheld Edition, which starts into a gamescope session, is filed with the latter.

**Verification.** Nothing was run on a CachyOS system. Its Plasma defaults were read the same day
from `cachyos-kde-settings` (branch `develop`, `etc/skel/.config`): `ColorScheme=BreezeDark`, icons
`breeze-dark`, `widgetStyle=Breeze`, the Breeze window decoration with its default buttons,
animations at a quarter of their duration; a bottom panel with launcher, pager, icon tasks (system
settings, file manager, browser), tray, clock and show desktop; the wallpaper `north.png`.

**So the application looks on CachyOS as the dark side of the KDE skin does.** The mockup page has
`Linux · CachyOS` as a platform (`&os=cachyos`): the KDE Plasma look, and around the window the
panel as CachyOS lays it out. The backdrop is not its wallpaper, which was not seen.

**Corrected.** This entry and the UI plan first said that CachyOS does not run stock Breeze. That
was an inference from a forum thread and a caption in its wiki; the settings package says
otherwise, and both texts were changed.

**Follow-up.** The open question of D11 - whether the KDE skin reads the user's colour scheme - is
not settled by this system, since it runs the stock one. A CachyOS installation is needed for H1
(the CEF host spike) and for L0.

## 2026-12-07 - The looks in the application

**Scope.** The application wears what the mockups show: the new uniform look, and a look of its
own on Windows 11, GNOME and KDE Plasma (decision D11). The shell, the kit and the two built views
(Analysis, Settings) were moved over; the seven placeholder views got the shared workspace. The
service gained the setting that turns adapting off.

**Files.**
- Tokens and skins: `src/styles/tokens.css` (rewritten), `src/styles/skins/{windows,gnome,kde}.css`,
  `src/styles/controls.css` (buttons, fields, key caps), `src/styles/base.css`, `angular.json`.
- Desktop and skin: `src/app/core/host/{desktop,skin,host-window}.ts`, `core/config/runtime-config.ts`.
- Shell: `app.ts`, `app.config.ts`, `app.routes.ts`, `core/shell/{shell-header,window-buttons,
  window-title,search-request,context-list,rail,rail-items,status-bar}.ts`.
- Settings in the core: `core/settings/app-settings.ts`; `features/settings/settings-{store,view}.ts`.
- Kit: `ui/{card,chip,page-header,stat-tile,tabs,record-card,search-field,sparkline}` moved onto
  the control tokens; new `ui/{workspace,logo,ring,switch,segmented}`.
- Views: `features/analysis/{analysis-view,record-library}.ts`, the seven placeholders,
  `visualization/{chart,chart-colors}.ts`.
- Service: `AppearanceSettingsDto`, `AppearanceSettingsPatch`, `PersistedSettings`,
  `SettingsValidation`, `SettingsStore` (`AdaptToDesktop`, on by default).
- Tests: `core/host/{desktop,skin}.spec.ts`, `ui/ring/ring.spec.ts`, `e2e/looks.spec.ts`,
  `e2e/stub-service.ts`, `playwright.config.ts`; `SettingsValidatorTests`, `SettingsEndpointTests`.

**How a skin is built.** A skin is a block of tokens. The kit no longer has colours or shapes of
its own: cards read `--cx-card-*`, buttons `--cx-button-*`, fields `--cx-field-*`, a selected list
entry `--cx-select-*`, the rail `--cx-rail-*`. Three components carry what a token cannot say
under `:host-context([data-cx-skin=...])` - the mark of the selected tab, the switch, the segmented
control. Structure differs only in `core/shell/`: one `ShellHeader` that is a title bar (uniform,
Windows), a toolbar (Plasma) or the header of the workspace pane (GNOME); the status bar, which on
GNOME only floats failures while the service's state moves into the header as a pill; and the
window buttons, drawn where the page draws the frame. No view knows the platform.

**Decisions taken while building.**
- **A browser does not guess a Linux desktop.** Without a host, Windows is recognised from the user
  agent; "Linux" stays `unknown` and gets the uniform look, because GNOME's look on a Plasma
  desktop is worse than no adaptation. `?cx-desktop=` and `?cx-titlebar=custom` name one for
  development. So on Linux nothing adapts until the host (H1) reports the desktop.
- **Only what works is drawn.** The mockups' app mode switch, capture button, menu and the list's
  sort and filter buttons are not in the header or the list yet; they come with their work
  packages. The search field in the header and `Ctrl K` do work: they open Analysis and put the
  cursor into the capture search.
- **The settings moved into the core.** The theme used to apply only once the Settings view had
  been opened, because the store that told the stylesheet lived with that view. `AppSettings` is
  created at start-up with `Theme` and `Skin`, and listens for `settings.changed`.
- **The look does not flicker at start.** Whether to adapt is the service's setting and arrives
  after the first paint, so `Skin` remembers the last answer in `localStorage` and starts with it.
- **The desktop's accent reaches GNOME and Plasma only.** Their accent tints are mixed from
  `--cx-accent`; the uniform look and Windows have fixed tints, and a foreign fill colour would
  not match them.
- **Window buttons follow the desktop, not the skin**: with adapting off the interface is uniform,
  the window it sits in is not.
- **The window title is "<view> — CapFrameX"**, through a `TitleStrategy`, which is what a task bar
  and KWin's title bar show.
- **The bundle budget is 350 kB raw** (was 300). The shell now loads the settings and the event
  stream at start, and the three skins are in the first style sheet: 314 kB raw, 87 kB transfer.
  The plan's own limit is 300 kB transfer.

**Verification.**
- `npm run build` without warnings, `npm run lint` clean, `ng test` 40 passed (20 new).
- `dotnet test` of `Service.Application.Tests` 71 and `Service.Api.Tests` 111 passed, with the new
  cases for the setting.
- `npx playwright test` with `CX_E2E_CHANNEL=msedge`: `looks.spec.ts` 11 passed - the header of
  each look and where it lies, the window buttons with and without a custom frame, GNOME's pane
  headers and missing status bar, the uniform look for an unknown desktop and with adapting off,
  the switch in the settings, the light theme in each look, `Ctrl K`, no sideways scrolling. The
  chart gate reported itself skipped: no service was running.
- The pictures the test attaches were looked at for all three looks in dark, GNOME and Plasma in
  light, and the Settings view in the Plasma look.

**Not verified.**
- **Against the real service** at the time of this entry: everything in the browser ran against
  `stub-service.ts`. The run against the service followed the same day and has its own entry below.
- **On Linux.** The GNOME and Plasma looks were rendered by Edge on Windows, with the fonts
  Windows has: Adwaita Sans and Noto Sans fell back to the system face.

**Known gaps.** The window buttons' side is read but they are always drawn at the end of the
header. The Plasma skin ships Breeze's two schemes and does not read the user's. No screenshot
baselines yet - the test attaches pictures but compares nothing (F4). From the mockups, not built:
the range brush, the percentile bars, the record list's grouping and sorting, the views behind the
placeholders.

## 2026-12-07 - The new shell against the service, on a machine it had never run on

**Scope.** The looks had only met a stubbed service. This run put the built frontend in front of
the Windows service and the captures of this machine. The service had never been started here: no
database, no `ServiceSettings.json`, twelve capture files in `Documents\CapFrameX\Captures` (the
306 captures of the September entries are on another machine).

**Files.** `Service.Application/Records/{RecordIndex,RecordIndexResult}.cs`, `RecordIndexTests.cs`;
`CapFrameX.UI/e2e/{shell.spec,service,chart-gate.spec}.ts`; `ui/record-card/record-card.ts`,
`features/analysis/analysis-view.ts`.

**What the run found.**

- **A folder with a copy of a capture indexed nothing at all.** Three of the twelve files are
  copies - the capture that was uploaded and the download of it in `Cloud\`, under another name.
  `Sessions.Hash` is unique, the scan added every file and saved once, and the first repeated
  identity failed the save: `UNIQUE constraint failed: Sessions.Hash`, "Scanning ... failed", an
  empty library beside a status bar that said the service was connected. Every 1.x user who ever
  downloaded an own upload has such a folder. The scan now leaves a file out whose capture is
  indexed already, as the importer always did, and reports how many (`RecordIndexResult.Duplicates`).
  Removals are stored before additions, so a capture that was moved - a file that went and a file
  that came with one identity - is still one record after one scan. Which of two copies is the
  record is whichever the folder listing names first; when that file goes, the other takes its
  place on the next scan. **Open:** a copy is read again on every scan, because nothing about it
  is stored.
- **The host does not build in Debug.** With the .NET 11 SDK (11.0.100; no 10 SDK is installed
  here), `dotnet build` of `CapFrameX.Service.Windows.csproj` stops in the SDK's static web assets
  targets: "The following scoped css bundles do not have matching endpoints:
  _framework/Microsoft.NET.Sdk.BlazorWeb.HotReload...". Release builds. `dotnet test` on the
  solution never builds the host, which is why the earlier entry's green test run did not show it.
  Not investigated further; the merge branch moves the services to `net11.0`, where it has to be
  looked at again.
- **A list of file names is no list.** File-backed records are named after their file, and five
  captures of one game were five cards reading "CapFrameX-DyingLightGa...". The card and the page
  header now show the game the service reports (`gameName`), the file's name is the card's
  tooltip, and the chart gate finds its card by `data-record-id` instead of by its text.
- **A chip that says "unknown".** The service sends the API of a capture as a chip even where the
  capture says `unknown`. Left as it is; it belongs to the chip rules of the service.

**How the service was run.** It refuses to start without administrator rights, deliberately, and
the shell this work runs in has none. So it was started through an elevated PowerShell (one UAC
prompt per start, confirmed by the owner), which also ended it and removed the token and port
files - a killed service does not revoke them itself. The database and `ServiceSettings.json` it
created stay.

**Verification.**
- `dotnet test` of `Service.Application.Tests`: 75 passed (4 new: a copy beside its original, a
  copy on later scans, the copy taking over when the indexed file goes, a moved capture).
- The rebuilt service on the real folder: "9 added, 0 updated, 0 removed, 0 unreadable, 3 already
  indexed under another name".
- `npx playwright test` with `CX_E2E_CHANNEL=msedge` and the service running: 17 passed.
  - **Chart gate**, on the largest capture here (24,726 frames, one run): first paint 47.0 ms and
    18.7 ms in two runs (budget 150), 59.9 fps median during the drag, worst frame 16.9 and 17.0 ms
    (budget 50 fps). The new shell costs the chart nothing.
  - **`shell.spec.ts`** (new, skips itself without a service): the library lists what the service
    has and the first capture opens with its chart and the tiles the settings ask for; each of the
    three looks holds the real captures without scrolling sideways; turning "Adapt to the desktop"
    off reaches the service, holds across a reload - the page starts uniform instead of adapting
    first - and is put back.
- `ng test` 40 passed, `npm run lint` clean, `npm run build` without warnings.

**Not verified.** A large library: nine records say nothing about a list of hundreds. Linux, as
before.

## 2026-12-07 - Merge of release/1.9.3

**Scope.** `release/1.9.3` (`b8ad960c`) merged into `release/2.0.0` (`622d3da7`), so that milestone M2
starts from the legacy tree, PresentMon, PawnIO modules and OSD prebuilts of 1.9.3. 2.0.0 was 536
commits behind; the merge base is `537b53c0` (the 1.9.1 merge of 2026-09-23). Nothing was ported
into the services.

**Files.** Two conflicts, everything else merged cleanly:
- `.gitignore`: 2.0.0's frontend entries and its `/temp/` section kept, 1.9.3's `/design-preview.bmp`
  added, the second `/temp/` line dropped.
- `README.md`: 1.9.3's text verbatim, with 2.0.0's branch paragraph and "Repository Structure"
  section kept behind it - the one place where "README from 1.9.3" and "what only 2.0.0 has" meet.

Without conflict: `source/`, `external/`, `scripts/`, `tools/`, `version/`, `overlay-templates/`,
`.github/`, `CapFrameX.sln`, `CLAUDE.md` and `AGENTS.md` are 1.9.3's (2.0.0 had not changed the last
two since the base). The only exception in `source/` is 2.0.0's comment in `Directory.Build.props`
that also names `capframex-linux/`. `.gitmodules` is gone as on 1.9.3: the OSD is the sibling checkout
plus `external/CapFrameX.OSD-prebuilt/`. The dev plans 2.0.0 dropped stay dropped, 1.9.3's five new
ones arrive. The 2.0-only folders are unchanged.

**Design decision - none taken, one needed: the services no longer restore.** 1.9.3 moved every
project to .NET 11 ("Move CapFrameX to .NET 11", `021026c78`), including `CapFrameX.Data.Session`,
`CapFrameX.Statistics.NetStandard` and `CapFrameX.Extensions.NetStandard`, which `Service.Records` and
`Service.Analysis` reference from `source/`. The services target `net10.0`, so ten projects of the
Windows solution (and the same ones of the Linux solution) fail with `NU1201`. The reuse rule of the
Windows service plan ("legacy projects that are already `net10.0` are referenced, not copied")
assumed one framework. Two fixes, both measured on the merge and reverted again:
- the three legacy libraries multi-target `net10.0;net11.0` (three lines in `source/`, which then
  differs from 1.9.3): 605 passed, 6 skipped;
- the 30 service projects move to `net11.0`/`net11.0-windows` (STS instead of LTS; the installer,
  the native post-build copies and the test renderer path still name `net10.0`): 605 passed,
  6 skipped.

Either way 1.9.3's changes in the two libraries break no service test.

**Verification.**
- `dotnet test CapFrameX.Service.Windows\CapFrameX.Service.Windows.sln`: restore fails, 18 `NU1201`,
  no test runs (before the merge: 605 passed, 6 skipped).
- `CapFrameX.UI`: `npm ci` (590 packages; audit reports 36 vulnerabilities, unchanged lock file),
  `npm run build` green, `npm run lint` clean, `npx ng test --watch=false` 20 passed.
- `msbuild source\CapFrameX\CapFrameX.csproj -restore /p:Configuration=Release /p:Platform=x64
  /p:VisualStudioVersion=18.0`: 0 errors (NU1510, WFO2000 warnings; OSD from the prebuilts, the native
  DLLs not built). `vstest.console` without the `Integration` category: 3984 passed, 3 failed - the
  `PackageSignatureTest` cases that take the bundled `CX-PresentMon-2.6.1-x64.exe` as a signed sample;
  1.9.3's tip bundles the build of December 4 before signing, byte-identical here, so 1.9.3 fails
  them as well.

**Sync status for M2** (the services copy, 1.9.3 changes since then):
- `Windows.Telemetry` = `source/LibreHardwareMonitorLib` of 1.9.1 at `5b47af66` (2026-09-20,
  `f20d2f66`); a normalised comparison finds no other difference than the port's adaptations
  (literal PawnIO resource names, report title, encoding). Missing: 18 commits (without merges),
  from `6af10ee7` (IGCL telemetry v1) and `c344958a` (AMD SmartShift), which reached 1.9.1 after the
  sync, to `d853a7f0` (Intel performance limit reasons) on 1.9.3. They change 28 files, the project
  file included, and add 6 (`AmdCpuTopology`, `CoreTypeClockSensor`, `IntelPerfLimitReasons`,
  `RefreshThrottle`, `PawnIoDriverStatus`, `NativeMethods.json`). The next sync repeats the
  transformation of the 2026-09-20 entry.
- PawnIO: the driver and 21 of 22 modules are identical; `IntelMSR.bin` of release 0.2.12 is new
  (the performance limit reasons need it).
- PresentMon: the service bundles upstream 2.5.1, 1.9.3 its own signed CX-PresentMon 2.6.1 build
  (to be re-signed for the build of December 4). The service's command line lacks
  `--write_display_metadata` (display layer per frame, `62b58fc3`).
- `CapFrameX.Statistics.NetStandard` and `CapFrameX.Data.Session` are referenced, not copied: their
  1.9.3 changes (one-pass distribution, O(n) moving averages, `LayerIndex` per frame, filled sensor
  gaps) take effect once the framework question is settled.

**Follow-up.** Decide the framework fix above before anything else lands on 2.0.0. Then the
LibreHardwareMonitorLib sync, the PresentMon binary and command line, and a 2.0 section in
`CLAUDE.md`/`AGENTS.md`, which describe only the legacy application.

## 2026-12-07 - The services move to .NET 11

**Scope.** The framework question the 1.9.3 merge left open: decided for .NET 11, so the services keep
referencing the legacy libraries instead of copying them.

**Files.** The 30 service projects (`net11.0`, `net11.0-windows`); their packages on .NET's release
train from 10.0.1 (one at 9.0.0) to 11.0.0; the service installer's launch condition and README; the
test renderer path of `TestRendererIntegrationTests` and the capture tests' README; the framework
folder in the native post-build copies and the installer's publish path; the framework lines of the
architecture, Windows service, CEF and Linux telemetry plans, and the Windows service plan's reuse
rule, which now says that the services follow the .NET version of the legacy tree.

**Design decisions.**
- .NET 11 is a standard-term release; the next long-term one is .NET 12. The services follow the
  legacy tree, because they build two of its projects.
- **EF Core stays on 10.0.1**, a long-term release that runs on .NET 11. EF Core 11 needs
  `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5 or later, above the 2.1.13 pin set against the advisory: a
  new major in the data layer, and an EF upgrade regenerates the model snapshot (see the advisory
  entry of 2026-09-20). It gets its own step with the migration round trip.
- **`Microsoft.AspNetCore.OpenApi` stays on 10.0.1**: version 11 needs `Microsoft.OpenApi` 3.x above
  the 2.12.2 pin, and Swashbuckle 10.1.0 is built against 2.x. Nothing in the services calls
  `AddOpenApi`, `MapOpenApi` or Swashbuckle, so all three references are unused.

**Verification.** `dotnet test CapFrameX.Service.Windows\CapFrameX.Service.Windows.sln`: 605 passed,
6 skipped (the baseline before the merge). `dotnet test CapFrameX.Service.Linux\CapFrameX.Service.Linux.sln`:
495 passed. `NU1903` remains only for `CapFrameX.DatabaseTool` (`System.Security.Cryptography.Pkcs`
and `.Xml` 9.0.0, known). `NU1510` grows from 10 to 26 in the Windows solution: .NET 11 brings
`Microsoft.Extensions.Hosting.Abstractions`, `Microsoft.Extensions.Logging.Abstractions` and
`System.IO.FileSystem.AccessControl` itself.

**Known gaps.** The native post-build copies (`src\CapFrameX.Service.Api`,
`tests\CapFrameX.Service.Monitoring.Tests`) and the installer's `CapFrameX.Service.Overlay` and
`misc\Benchlab_Service` paths name folders from before the 2026-09-20 restructure; only their
framework changed. The installer is not part of the solution and was not built. Follow-ups: remove
the unused OpenApi/Swashbuckle references and those `NU1510` names; EF Core 11 as its own step.

## 2026-12-07 - Unused and framework-provided package references removed

**Scope.** The two clean-ups the .NET 11 step left: 16 package references in 8 projects.

**Files.**
- `Service.Api`: `Microsoft.AspNetCore.OpenApi`, `Microsoft.OpenApi` (the advisory pin) and
  `Swashbuckle.AspNetCore`. No code used them; `AddEndpointsApiExplorer` comes from ASP.NET Core
  itself. The UI plan's B4 relied on `Microsoft.AspNetCore.OpenApi` being referenced; it now says that
  B4 adds it. Added at 11.0.0, it brings `Microsoft.OpenApi` 3.x, well above the advisory.
- The references .NET 11 provides itself (`NU1510`): `Microsoft.Extensions.Logging.Abstractions` in
  `Service.Data`, `Windows.Capture`, `Windows.Input` and their tests, `Microsoft.Extensions.Hosting.Abstractions`
  in `Service.Data`, `System.Text.Json` in `Windows.Input`, `System.IO.FileSystem.AccessControl` in
  `Windows.Platform`, and in `Windows.Telemetry` `Microsoft.Win32.Registry`,
  `System.IO.FileSystem.AccessControl`, `System.Runtime.CompilerServices.Unsafe`,
  `System.Security.Principal.Windows`, `System.Threading.AccessControl`. None of the five is
  referenced by `LibreHardwareMonitorLib` of 1.9.3, so the telemetry project moves towards its
  package list.

**Verification.** Windows solution: 605 passed, 6 skipped; Linux solution: 495 passed. `NU1510` is
gone from both (warning lines of the Windows run 185 -> 159); the other warnings are unchanged.

**Known gaps.** The telemetry project's remaining package versions (CsWin32, System.Reactive, ...)
still differ from `LibreHardwareMonitorLib`; that belongs to its next sync. EF Core 11 is still open.

## 2026-12-07 - EF Core 11

**Scope.** The last package the .NET 11 step left on 10.0.x.

**Files.** `Microsoft.EntityFrameworkCore.Sqlite` (`Service.Data`), `.InMemory` (`Data.Tests`) and
`.Design` (`CapFrameX.DatabaseTool`) from 10.0.1 to 11.0.0; the `SQLitePCLRaw.bundle_e_sqlite3`
2.1.13 pin in `Service.Data` removed; `CapFrameXDbContextModelSnapshot.cs` regenerated; the Data
README.

**Design decisions.**
- **No SQLitePCLRaw pin any more.** It lifted the native SQLite above the advisory (`<= 2.1.11`);
  EF Core 11 itself requires `bundle_e_sqlite3` 3.0.5 or later, so the pin could only conflict
  (`NU1605`) and lift nothing.
- **The snapshot is committed regenerated**, as after the EF 10 upgrade. With `dotnet-ef` 11.0.0
  (installed with `--tool-path`, not globally) `migrations list` finds the four migrations, and an
  `add`/`remove` round trip produced an **empty** probe migration: the model matches the snapshot.
  The snapshot differs only by EF 11's code generation: a file-scoped namespace, no BOM,
  `ProductVersion` 11.0.0 and the new `LastMigrationId` override (`20260920180416_AddRecordImport`).
  No table or column changed. EF 11 also puts the timestamp into the class name of a new migration
  (`_20261207195510_ProbeEf11`).
- **Trap, now in the Data README:** `migrations remove --no-build` loads the assembly built before
  the `add`, so it removed `AddRecordImport` instead of the probe and reverted the snapshot to
  `AddRecordMetrics`. Restored from git, then removed with a build. Never pass `--no-build` to
  `remove`.

**Verification.**
- `dotnet test` of the Windows solution: 605 passed, 6 skipped on the first run. The run after the
  snapshot regeneration had 604 passed and one failure: `HotkeyManagerTests.Debounce_WithCustomTime_ShouldRespectConfiguration`,
  a wall-clock test (`Task.Delay(50)` against a 100 ms debounce, unchanged since 2026-09-20). Five
  reruns of its project passed.
- Linux solution: 495 passed.
- `SchemaMigrationTests` and the API and record-index tests run migrations against real SQLite
  files.
- Publishes for `linux-x64` and `win-x64` carry `libe_sqlite3.so` and `e_sqlite3.dll` respectively,
  each only its own, and no `BuildHost-*` folders.
- **The last advisories are gone:** `CapFrameX.DatabaseTool` no longer pulls
  `System.Security.Cryptography.Pkcs`/`.Xml` 9.0.0 (`NU1903`, `NU1902`), so neither solution reports
  any `NU19xx`.

**Known gaps.** The debounce test above measures wall-clock time and fails under load; it wants a
`TimeProvider` like the `DemandRegistry` tests (done in the next entry).

## 2026-12-07 - The hotkey debounce on a fake clock

**Scope.** The wall-clock debounce test the EF Core 11 step ran into.

**Files.** `CapFrameX.Service.Windows.Input/HotkeyManager.cs`, `HotkeyManagerTests.cs` and the test
project file.

**Design decision.** `HotkeyManager` takes an optional `TimeProvider` (the system clock when null),
as `DemandRegistry` does, and measures the debounce with `GetTimestamp`/`GetElapsedTime` instead of
`Stopwatch`. Nothing outside the tests constructs it yet, so no caller changes. The tests run on
`FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing` 9.10.0, the version `Shared.Tests`
uses): time passes only where a test advances it. Before, `Debounce_WithCustomTime_ShouldRespectConfiguration`
waited a real 50 ms against a 100 ms debounce and failed whenever the machine stretched that wait,
and `TriggerHotkey_RapidFire_ShouldDebounce` slept 600 ms. A new test pins the boundary: one tick
short of the configured time is still debounced, the configured time itself is not.

**Verification.** The input tests 10 times in a row: 48 passed each time, about 0.1 s per run instead
of about 1 s. Windows solution: 606 passed, 6 skipped. The Linux solution contains no input projects.

## 2026-12-07 - The two lines of the day joined

**Scope.** `claude/musing-bell-8343be` - the merge of `release/1.9.3`, the services on .NET 11 and
EF Core 11, the package clean-up and the debounce test - merged into `release/2.0.0`, which had
meanwhile gained the mockups, the looks, the scan that leaves out copies and the setting that turns
adapting off.

**Conflicts.** One, in this log: both sides had added the day's entries in the same place. Both are
kept, the looks first.

**Verification on the merged tree.**
- `dotnet test CapFrameX.Service.Windows.sln`: 613 passed, 6 skipped, none failed - the 606 of the
  branch and the 7 new cases of the other side.
- `CapFrameX.UI`: `npm run build` without warnings, `npm run lint` clean, `ng test` 40 passed,
  `npx playwright test` 11 passed and 6 skipped (no service was running).
- The legacy application was not built again here; the branch's own entry above has its numbers.

**Still open: the service host does not build in Debug.** On `net11.0-windows` as on `net10.0`,
with the .NET SDK 11.0.100: the static web assets targets stop with "scoped css bundles do not have
matching endpoints ... BlazorWeb.HotReload". It builds with `-p:StaticWebAssetsEnabled=false`, and
the host serves an API and no static file, so that property in the host's project file is the
proposed fix. Not applied in this merge.

## 2026-12-07 - The hosts build in Debug again

**Scope.** The Debug build of the service hosts, open since the first run against the service.

**Files.** `CapFrameX.Service.Windows.csproj`, `CapFrameX.Service.Linux.csproj`,
`CapFrameX.Service.Api.csproj`.

**Cause.** Not the host by itself, but a Web SDK project that references a Web SDK class library.
In a Debug build the .NET SDK 11.0.100 gives every Web SDK project its hot reload script as a static
web asset (`Microsoft.NET.Sdk.StaticWebAssets.HotReload.targets`, switched on by the Web SDK's
`Sdk.Server.targets`), a class library too: the library's `staticwebassets.build.json` lists
`_framework/Microsoft.NET.Sdk.BlazorWeb.HotReload.lib.module.js`. `CapFrameX.Service.Api` is such a
library (`Microsoft.NET.Sdk.Web`, `OutputType` `Library`), both hosts reference it, and the host's
build stops in `GenerateJSModuleManifestBuildStaticWebAssets` with "The following scoped css bundles
do not have matching endpoints". Reproduced outside the repository: the empty web template builds in
Debug; with a reference to an empty Web SDK library it fails with the same message; with the static
web assets off in either of the two projects it builds. The script is Debug only, which is why
Release always built. The Linux host failed the same way.

**Design decision.** `StaticWebAssetsEnabled` is `false` in the three Web SDK projects, which is
what the command line property of the earlier entries did. Nothing in the service serves a file: no
`wwwroot`, no `UseStaticFiles`, no `MapStaticAssets`. One side would do - off in the library, it
hands nothing on; off in a host, the host does not look - but both say what is true of the project:
a host builds whatever library it references, and the library builds nothing nobody serves. A host
that is to serve files one day turns its own switch on again and still builds, because of the
library's. Not done: the library on `Microsoft.NET.Sdk` with a framework reference to
`Microsoft.AspNetCore.App`, which is how a class library is meant to use ASP.NET Core and builds in
the probe as well. It takes the Web SDK's implicit usings away from the project and is a step of its
own.

**What changes in the output.** The Release output of the Windows host loses
`CapFrameX.Service.Api.staticwebassets.endpoints.json` and
`CapFrameX.Service.Windows.staticwebassets.endpoints.json` (79 files before, 77 after), the published
folder the second one (79, 78). The published one read
`{"Version":1,"ManifestType":"Publish","Endpoints":[]}`; only `MapStaticAssets` reads such a file.

**Verification.**
- `dotnet build` of `CapFrameX.Service.Windows.sln` and `CapFrameX.Service.Linux.sln`, `-c Debug` and
  `-c Release`: 0 errors each. Before, Debug ended with the one error in each solution.
- `dotnet test` on the Debug builds: Windows solution 613 passed, 6 skipped; Linux solution 502
  passed.
- The Debug host loaded through `dotnet CapFrameX.Service.Windows.dll` without administrator rights
  reaches its own check and ends with "not running with administrator rights", exit code 2.

**Known gaps.** The Debug host was not run with administrator rights, so not against the frontend;
neither was the Release host after this change. Whether the SDK's check is a reported fault that a
later SDK fixes was not looked up; the comments in the project files quote the message.

## 2026-12-08 - The next views in five tracks, and what they share

**Scope.** The views after Analysis are built in parallel: five tracks, each in a worktree and on a
branch of its own, cut from `release/2.0.0` and merged back one by one. This entry is the commit
they are cut from - what two of them would otherwise each have added - and the split itself.

**The tracks, and what each owns.** A track changes files outside its own only where it has to,
and then as little as possible.
- **Analysis workspace** - `features/analysis/`, `visualization/`: the analysis range, percentile
  bars, tiles whose metric can be chosen, the run selector, export, the display time and input lag
  tabs.
- **Record library** - `library/`, `ui/record-card`, `ui/search-field`: sorting, the game filter,
  grouping, a list that scrolls thousands of records, selecting several, editing and deleting a
  record, the import offer.
- **Capture** - `features/capture/` and, in the services, the capture lifecycle, its API and the
  Windows frame source (`Application/Capture`, `Contracts/Capture`, `CaptureController`,
  `Windows.Capture`): process list, capture settings, live graph and tiles, the compact layout.
- **Sensors** - `features/sensor/` and the telemetry side of the services (`Application/Telemetry`,
  `Contracts/Telemetry`, a sensors controller, `Windows.Telemetry` as `ITelemetrySource`): sensor
  groups, live values, what is logged.
- **Shell, modes, settings, kit** - `core/shell/`, `core/host/`, `app.ts`, `features/settings/`,
  `ui/` apart from the library's two components, `dev/`: the app modes (plan 4a, F9), a rail that
  follows the capabilities, settings by category, the kit's showcase with a spec per component.

Not in this round: Comparison, Aggregation and Report, which need the library's selection of
several records and, the last two, a mockup first; Overlay, whose backend is W9; Cloud.

**Files.** `CapFrameX.UI/package.json` and its lock file, `angular.json`, `src/styles/controls.css`,
`src/styles/tokens.css`, `src/app/app.routes.ts`, `src/app/library/` (moved), `src/app/dev/kit-view.ts`,
`src/app/core/service/capabilities.ts`, `playwright.config.ts`, `tools/dev-host.mjs`,
the import lines of the analysis and settings stores, UI plan section 3.

**Design decisions.**
- **The CDK is added once, here** (`@angular/cdk` 21.2.14, the kit decision of plan 2.4), with its
  overlay stylesheet in the build. Three tracks need it, and three branches that each change
  `package-lock.json` do not merge.
- **A menu is the CDK's behaviour and four global classes** (`.cx-menu`, `.cx-menu-item`,
  `.cx-menu-label`, `.cx-menu-separator` in `controls.css`): focus, arrow keys, Escape and closing
  on a click elsewhere come with `cdkMenu`. Global and not a component, like the buttons, because
  the CDK renders the panel outside the component that declares it. The ticked entry is marked from
  `aria-checked`, so a radio and a checkbox entry need no class. `--cx-popup-shadow` is the one
  shadow of what floats over the window.
- **A table of values is `<table class="cx-table">`**, numbers in cells of class `num`.
- **The record library is `src/app/library/`**, no longer part of the analysis feature: it is the
  context list of four views, and features do not import each other - which `settings-store.ts`
  already did. Moved with its store and spec; nothing else about it changed.
- **One place asks what the service can do** (`core/service/capabilities.ts`): the rail, the
  capture view and the sensor view all have to show a capability that is not available with the
  service's reason (plan 6.3), and nothing in the frontend read `/api/capabilities` yet. Until the
  service answered nothing counts as available and nothing has a reason. The frontend may start
  before the service; the store asks again when the status light turns on.
- **`/dev/kit` shows the shared controls**, so far the menu and the table. The route is declared
  under `ngDevMode`, a constant the production build sets to false: neither the route nor its chunk
  ships.
- **The browser tests take a port** (`CX_E2E_PORT`, read by `playwright.config.ts` and
  `tools/dev-host.mjs`). They served the build on 4200 and reused a host that was already there:
  two worktrees tested at the same time would have tested one build. With a port of its own a run
  reuses nothing. 4200 stays the default, because it is the origin the service's guard accepts.
- **What keeps the branches apart.** A track's contracts and client go into files of its own under
  `data-access/`, not into `contracts.ts`; its browser test answers its endpoints with a route of
  its own, registered after `stubService`, instead of extending the stub; a settings section is a
  type and a file of its own, so the shared settings types gain one line per track; nobody but the
  shell track adds a package.

**Verification.**
- `ng build`: no warning, initial 317.26 kB raw and 87.76 kB transfer (313 and 87 before), no
  `kit-view` chunk; the development build has one.
- `ng lint` clean, `ng test` 43 passed (40 and the 3 of the capabilities store), `npx playwright test`
  11 passed and 6 skipped (no service was running); the looks again with `CX_E2E_PORT=4219`, 11 passed.
- The kit page in a development build, driven in Windows, GNOME and KDE Plasma, dark and light: the
  menu opens, the chosen entry reads `aria-checked`, arrow down and Enter choose the next one and
  close it, a disabled entry reads `aria-disabled`, Escape closes; the twelve pictures were looked
  at. Found that way: a menu entry inside a `cdkMenuGroup` was as wide as its text, so the tick
  stood beside the word instead of at the menu's edge - a button does not stretch as a block.

**Known gaps.** The kit check ran from a temporary spec and was not kept: the browser tests serve
the production build, which has no kit route. How the kit page gets a permanent check is the shell
track's to decide.

## 2026-12-08 - The shell track: capabilities, app modes, the list's width, settings by category, the kit

**Scope.** The shell track of the five (entry above): a rail that follows what the service can do,
the app modes of plan 4a (F9), a context list whose width can be dragged, the settings by category
as the mockup draws them (F8), the kit's showcase with a spec per component and an axe check (F2),
and the window buttons on the side the desktop reports. Branch `claude/cx2-shell-ca7e77`, seven
commits on `ac8cbd6c`.

**Files.**
- Shell: `core/shell/{rail,rail-state,rail-items,app-mode,app-modes,mode-switch,list-width,
  list-splitter,shell-header,status-bar,window-buttons,context-list,shell-testing}.ts`, `app.ts`,
  `app.config.ts`, `app.routes.ts`; specs `rail`, `rail-state`, `app-mode`, `list-width`.
- Host: `core/host/{start-mode,host-window}.ts` (`start-mode.spec.ts`), one line in
  `core/config/runtime-config.ts` (`CxHostGlobals.mode`).
- Settings: `features/settings/` - `settings.routes.ts`, `settings-view.ts` (now the frame),
  `settings-{categories,page-header,pages,store}.ts`, `{appearance,analysis,paths,about}-page.ts`,
  `theme-picker.ts`.
- Kit: `ui/setting-row/` (new), a spec for each of the fifteen `ui/` components, focus fixes in
  `ui/segmented` and `ui/tabs`, `dev/kit-view.ts`.
- Contracts: `data-access/{window-settings,app-paths}.ts`, one line each in `contracts.ts`.
- Tests and tools: `e2e/{navigation,modes,settings,kit,accessibility}.spec.ts`, `e2e/{axe,shell-stub}.ts`,
  `looks.spec.ts` and `shell.spec.ts` extended; `playwright.config.ts`, `tools/dev-host.mjs`,
  `tools/build-icon-sprite.mjs` and `public/icons.svg` (six icons), `package.json` (`@axe-core/playwright`
  4.14.1, devDependency).
- Service: `Contracts/Settings/WindowSettings.cs`, `Contracts/App/AppPathsDto.cs`,
  `Application/Settings/PersistedWindowSettings.cs`; one section each in `AppSettingsDto`,
  `AppSettingsPatch`, `PersistedSettings`, `SettingsValidation`, `SettingsStore` (and its `Defaults`);
  `SettingsController` (`GET /api/settings/defaults`), `AppController` (`GET /api/app/paths`); tests
  `WindowSettingsTests`, `WindowSettingsEndpointTests`, `SettingsPagesEndpointTests`.

**Design decisions.**
- **Which rail entry needs which capability.** Capture `capture`, Sensor `telemetry`, Overlay
  `overlay` (`RailItem.capability`); the views that read records need only the service, Cloud the
  CapFrameX server. An entry whose capability is not `available` stays in the rail, keeps its place in
  the keyboard order and cannot be opened; its tooltip and accessible description are the service's
  reason, else "Not available yet." for `planned`, "The service does not offer this." for an id the
  service never named, and "Waiting for the service." before it answered. The route itself stays
  open - the Capture mode starts there, and the view has to say the reason as well (plan 6.3).
  **Today's service names none of the three ids**, so against it Capture, Sensor and Overlay are
  disabled until the capture and sensor tracks report them; a note in the tracks' shared folder says so.
- **The rail is one tab stop** (a roving tabindex, the arrow keys, Home and End, wrapping), and
  `Ctrl+1..9` open the mode's entries by the key's place (`Digit1`, so AZERTY works). An entry is
  named by what it prints ("Compare", tooltip "Comparison"): axe's `label-content-name-mismatch`
  (WCAG 2.5.3) found the old names. The mode menu at the rail's foot is a stop of its own, because it
  is a menu button and the arrow keys open it.
- **A mode is a profile** (`core/shell/app-modes.ts`): rail entries, layout, window size, start
  route. Full shows everything at 1280 by 800; Capture shows Capture and Settings, Overlay Overlay,
  Sensor and Settings, both compact (420 by 640 as `capture-compact.html`, 480 by 640 as the plan
  says; the Overlay mockup is still to be drawn). Settings is in every mode, so none is a trap.
- **Where the mode comes from:** the host's start parameter (`window.__CX__.mode`; `?cx-mode=` in a
  browser tab, read in `core/host/start-mode.ts` as the desktop is), else the service's setting, else
  the page's own copy. A switch by the user is saved in a new `window` section of the service's
  settings and in the page's storage, which exists only so the first paint is in the right layout.
  A start parameter is not saved - a "CapFrameX Capture" shortcut must not change what a plain start
  opens - and holds until the user switches.
- **Hidden views do not match.** `withAppModes` (applied in `app.config.ts`) puts a `canMatch` on
  the route of every rail entry, so the routes table stays a list of views, and the redirects go to
  the mode's start (`toModeStart`). A switch to a compact mode opens its start view; a switch to Full
  keeps the open one. The kit route is not the mode's to forbid.
- **The compact frame** is the header, the view and a status bar that keeps the service's state and
  the mode, as the mockup draws it (`capture-compact.html` has that bar on Windows and Plasma, none on
  GNOME); no rail, no list. The header has a button back to Full and a main menu with the mode's
  views and the modes. The shell sets `data-cx-layout="compact"` and asks the host for the size
  through `cxHost.window.setLayout({ mode, layout, width, height })` (`core/host/host-window.ts`),
  which a host that remembers the user's size may override and a browser tab lacks. A view with a
  list leaves it out in a compact window (`context-list.ts` says so); Settings then picks its
  category from a select.
- **The mode menu is deferred** (`@defer (on immediate)`): the CDK overlay it brings would have put
  the first bundle 57 kB over its budget of 350 kB. It arrives as a 78 kB chunk a frame later.
- **One list width for every view**, 220 to 420 pixels, the skin's width (272) until dragged, kept
  in the page's storage: it belongs to this window on this screen, not to the user's settings. The
  plan's 188 to 360 was for the first mockup's card; below 220 a record's name is narrower than its
  average and sparkline, above 420 the smallest full window keeps less than 800 for the workspace.
  The splitter is an ARIA window splitter after the workspace in the tab order (arrows, Shift for
  larger steps, Home, End, Enter or a double click to reset) and lies over the list's border, so no
  view changed for it.
- **Settings are pages under `/settings/<page>`** (`settings.routes.ts`, loaded as children of the
  shared route, which now says it has a list). Listed are only the categories with settings:
  Appearance (theme as the mockup's pictures, adapting, the app mode), Analysis (every option the
  service has except the tiles, which the analysis view chooses), Paths and storage (capture folder,
  import), About (the service's version and folders). The search finds a page by the names of the
  settings on it. **Reset this page** puts back what the service says a fresh installation has
  (`GET /api/settings/defaults`), instead of a copy of the defaults that drifts; the capture folder
  is reset with the empty string, the service's word for "this platform's own". About reads the
  folders from `GET /api/app/paths`, as text: opening one is a host call that does not exist yet.
- **Not built: the accent picker and the interface scale.** Neither is a setting, and an accent
  would work in two looks of four: the uniform and Windows looks have fixed tints rather than tints
  mixed from `--cx-accent`. Doing it completely means those tints, a setting and all three skins. Nor
  the mockup's Language, Window and System integration cards, which have nothing behind them yet.
- **The kit page is checked in a development build.** `playwright.config.ts` has a second project,
  `kit`, whose web server builds one into `dist/capframex-ui-kit` (`ng build --configuration
  development --output-path ...`) and serves it on the next port (`tools/dev-host.mjs` takes
  `CX_DIST`); `kit.spec.ts` runs there, everything else against the production build. The build costs
  every run some seconds; `CX_E2E_KIT=0` leaves it out.
- **axe** (`e2e/axe.ts`) runs over the kit page and six main routes in every look and theme, and a
  compact window, against WCAG 2.1 A and AA. Every rule fails the test except colour contrast, which
  is attached to the run and noted on the test: it found the palette, not the markup (next point).
  `CX_E2E_CONTRAST=1` makes it fail as well.
- **Colour contrast is the owner's decision.** axe reported 535 elements below 4.5:1 over all its
  pages in one run; 507 are the third text tier (`--cx-text-faint`): uniform dark `#6c7583` at 3.0 to
  4.2, uniform light `#7d8695` 3.0 to 3.7, GNOME dark `#8d8d94` 2.7 to 4.5, GNOME light `#8a8a91` 2.5
  to 3.4, Plasma dark `#7c858e` 2.7 to 4.5, Plasma light `#7f8a93` 2.7 to 3.5 (the lowest on a
  selected or raised surface). The values that reach 4.5 on the window, chrome, panel, card and field
  surfaces are `#7b838f`, `#676e7a`, `#a1a1a7`, `#69696e`, `#8b939b`, `#5c646b` - on the light
  themes that is the second tier (Plasma light's muted is `#5a646d`), so the three tiers would become
  two. The other 28: white on the primary button (4.43; 3.76 on GNOME's own `#3584e4`) and on the
  danger button (4.48), the accent label of the selected rail entry in the uniform light look (4.29),
  GNOME's key caps (4.38 dark, 4.21 light). The token files are shared and the looks are D11's; left
  as they are.
- **Segmented and tabs move the keyboard** with the arrow keys: the selection moved and the focus
  ring stayed on the old button. The theme picker does the same.
- **The window buttons follow `windowButtonsSide`.** On GNOME with the buttons on the left,
  libadwaita would put them in the sidebar's header bar; the list's header is the view's, so they
  start the workspace pane's header, as in a window without a sidebar.

**Verification.**
- `ng build`: no warning; initial 343.78 kB raw, 94.48 kB transfer (317.26 and 87.76 at the base);
  the mode menu a lazy 77.74 kB chunk, the settings a lazy 35 kB one.
- `ng lint` clean; `ng test` 100 passed (43 at the base): the rail and its state, the modes and the
  start parameter, the list width, and one spec for each `ui/` component.
- `CX_E2E_CHANNEL=msedge CX_E2E_PORT=4215 npx playwright test`: 57 passed, 7 skipped, 1.5 minutes
  with the development build of the kit project (11 and 6 at the base); the seven skipped are
  `shell.spec.ts` and the chart gate, which need a running service - one of them the new case for
  the app mode.
- Services, .NET SDK 11.0.100: Windows solution 628 passed and 6 skipped (613 and 6 at the base), Linux
  solution 517 passed (502): the window section (9), its endpoint (3), the defaults and paths
  endpoints (3). `dotnet build` of both solutions: no error; the Linux one's two warnings were there
  before (`PosixSecretFileWriter`, `ServicePortTests`).
- Looked at: the compact frame at 420 by 640 in the three looks, dark and light, against
  `capture-compact.html`; the settings' Appearance page at 1280 by 800 in the three looks and both
  themes against `settings.html`; the mode menu; the kit page in every look; the window buttons on
  the left on GNOME.

**Known gaps.**
- **Nothing ran against the real service or a host**: no elevation here. The mode's round trip
  through the service is covered by the service's tests and a new `shell.spec.ts` case that skips
  without a service; `cxHost.window.setLayout` has no host to answer it, and `__CX__.mode` was set
  by the test the way the host will.
- Colour contrast, above. The capture, telemetry and overlay capability ids, above.
- `Ctrl+1..9` were only sent through Playwright, which hands them to the page. In a browser tab
  that a person drives, Chrome keeps them for its own tabs; the desktop window has none, and that is
  where the shortcuts are meant for. Not tried by hand.
- The compact contents of Capture and Overlay are the capture and overlay tracks'; Sensor in the
  Overlay mode has to leave its list out in a compact window, as `context-list.ts` asks.
- No `F6` between the rail, the list and the workspace; Tab reaches all three.
- Merge points: `ui/tabs` (the focus fix; the analysis track may add inputs), the specs of
  `ui/record-card` and `ui/search-field` (the library track's components), `dev/kit-view.ts` (the
  library track's dialog card), `public/icons.svg` (generated: run `tools/build-icon-sprite.mjs`
  after merging the name lists), `contracts.ts` and the service's settings types (one line each).

## 2026-12-08 - Sensors, from the service to the view

**Scope.** The sensors track of the five (entry above): the telemetry side of the services and the
Sensor view, in six steps, each committed on its own - the catalogue, selection, on-demand polling
and statistics in the shared core; the API; the view; the Windows source behind the port; the
statistics of a recorded capture; the CSV export of the live table. Branch
`claude/cx2-sensors-0a9276`.

**Files.**
- `CapFrameX.Service.Shared`: `Application/Telemetry/` (new: `SensorHub`, `SensorHistory`,
  `SensorCatalog`, `SensorSettingsRules`, `TelemetryCapabilities`, `UnavailableTelemetrySource`,
  `CaptureSensorStatistics`, `RecordSensorStatistics`, `TelemetryExtensions`),
  `Contracts/Telemetry/` (`SensorCatalogDto`, `SensorLiveDto`, `RecordSensorsDto`; `WellKnownMetrics`
  gains `gpu.temp.hotspot`), `Contracts/Settings/SensorSettingsDto.cs`,
  `Core/Capabilities/ICapabilitySource.cs`, `Core/Platform/ITelemetrySource.cs` and
  `SensorDescriptor.cs`, `Api/Controllers/SensorsController.cs` and `RecordSensorsController.cs`;
  one line each in `CapabilityIds`, `CapabilitiesController`, the settings types (`AppSettingsDto`,
  `AppSettingsPatch`, `PersistedSettings`, `SettingsValidation`, `SettingsStore`).
- `CapFrameX.Service.Windows`: `Windows.Telemetry/Telemetry/` (new: `LhmTelemetrySource`,
  `LhmSensorMapping`, `DemandSensorConfig`, `PawnIoProbe`), its csproj (references `Service.Core`),
  `PORTING_STATUS.md`, `Windows.Platform/WindowsSensorSourceCapabilities.cs`, the host's `Program.cs`
  and csproj. `CapFrameX.Service.Linux`: `Linux.Platform/LinuxSensorSourceCapabilities.cs`, `Program.cs`.
- `CapFrameX.UI`: `features/sensor/` (view, store, list, live tab, table, live chart, capture
  statistics, model, specs), `data-access/sensor-contracts.ts`, `sensors-client.ts`, `e2e/sensor.spec.ts`;
  shared: `app.routes.ts` (the route's `CONTEXT_LIST`), `core/bridge/bridge-events.ts` (+ spec),
  `ui/segmented` (`stretch`), `ui/tabs` (a tab's `disabled` and `reason`), the icon sprite (14 icons).

**Design decisions.**
- **Demand per sensor, through the registry.** `SensorHub` reads exactly the sensors with a lease on
  `DemandKeys.Sensor(id)`; without one there is no timer, no read and no history (architecture plan
  8.1). A capture that logs sensors, later the overlay, takes registry leases; the view cannot hold
  one across HTTP requests, so it holds one of the hub's (`/api/sensors/leases`), which holds the
  registry leases for it and runs out after 30 s unless renewed (every 10 s) - a window that closes
  without saying so stops the reading too. The registry's 5 s grace keeps a quick switch of views
  from restarting anything.
- **Live values on the existing event stream**, as `sensors.snapshot`, only while a view lease is
  held and at most four a second (a read at 100 ms makes the history finer, not the stream faster).
  A snapshot carries the latest values and, per window a lease asked for (30 s, 2 min, 10 min), the
  minimum, mean and maximum the service computed; `/api/sensors/history` answers a chart's window
  from the same rings. The capture track builds the high-frequency WebSocket; this needed none.
- **Readings kept as one time line plus a ring per sensor** (`SensorHistory`), growing rather than
  sized for the shortest interval: ten minutes at 250 ms are 2,400 ticks per sensor, at 100 ms six
  times that. Statistics are the plain mean, minimum and maximum, as 1.x reports a capture's sensors.
- **The selection is the user's changes to the defaults**, a settings section of its own
  (`sensors.pollingIntervalMs`, `sensors.logged`), not a full list: a new card brings its sensors
  in with their defaults. The defaults are the source's - on Windows exactly 1.x's
  `GetIsDefaultActiveSensor` - so a first 2.0 capture logs what a 1.x one did. The interval is
  100 to 10,000 ms, 250 by default as in 1.x; the most demanding lease may ask for less.
- **The port says what the catalogue needs**: hardware id and kind, the sensor's type, its default,
  and where a per-core reading sits (`CpuTopology`: core type, core, thread), plus
  `LowLevelAvailability` and a footer description. A source must be cheap to create and touch no
  hardware until the first catalogue request.
- **Capabilities from where they are known.** `ICapabilitySource`: the capabilities endpoint appends
  what every registered one reports. `telemetry` and `telemetry.lowlevel` come from the source on
  both platforms; each host reports PMD and HWiNFO (`telemetry.hwinfo`, new id) with a reason - on
  Windows "not supported by this service yet", on Linux "Windows only". The Linux host registers no
  source and says why. The capture track can register its capabilities the same way.
- **Windows: the LHM port behind the port.** `LhmTelemetrySource` detects the groups 1.x enables
  (CPU, GPUs, memory, storage), updates only the hardware that holds a requested sensor, and gives
  the hardware classes a sensor config (`DemandSensorConfig`) that evaluates expensive readings for
  requested sensors only, first sight excepted as in 1.x. `LhmSensorMapping` maps the names onto
  kinds, units, well-known metrics (the names 1.x summarises a capture by) and core types.
  `telemetry.lowlevel` comes from `PawnIoProbe`, which opens the PawnIO device and reads the
  package's version without the library's `PawnIo` class: its static constructor installs the
  driver. The host registers the source as a factory, so the assembly loads with the first question
  about sensors.
- **A capture's statistics through the record analyzer**, in a controller of its own
  (`/api/records/{id}/sensors`): the same reader and cache as the analysis, the rules of 1.x's
  `SensorReport` (all runs as one sequence, a sensor only some runs logged left out, its rounding).
  A capture stores sensors by id only, so the hardware is the id without its last two parts and its
  name comes from the capture's system information.
- **The view's store is the view's** (`providers`), so its lease starts with the view and ends with
  it, and only the Live tab keeps it: Capture statistics and Selection show no live values and let
  it go. The live chart is a uPlot of its own fed by `setData`: the analysis chart rebuilds on every
  change, which is right for a capture opened once and wrong four times a second. Tiles and charts
  bind to well-known metrics, never to platform names; the thread loads group by the core type the
  service reports. A device's switch in the list logs its default sensors, or all of them where it
  has none, and off none. The Overlay column and the "In overlay" filter wait for the overlay.
- **The event stream had never delivered a typed event.** The service writes every event with an
  `event:` line, and an `EventSource` hands a named event only to listeners of that name;
  `BridgeEvents` listened through `onmessage` alone, so `records.changed` and `settings.changed`
  never arrived either. It now listens for the types `BridgeEventTypes` names
  (`BRIDGE_EVENT_TYPES`); a new type is added there too. It tolerates a stand-in without listeners,
  so the specs' fake streams in the library and analysis tracks keep working unchanged.

**Verification.**
- `CapFrameX.Service.Windows.sln`: 733 passed, 6 skipped (613 and 6 at the base; 120 new: 32 hub,
  history, catalogue and capture statistics, 6 settings, 19 API including the guard, 63 Windows
  telemetry). `CapFrameX.Service.Linux.sln`: 559 passed (502; 57 new). Both build without a warning
  from the new code.
- The on-demand promise is tested on a fake clock (`SensorHubTests`): nothing is read for a minute
  without a lease, a released lease stops the reads after the grace period, an unrenewed one runs out,
  another consumer's registry lease reads without putting anything on the stream, at most four
  snapshots a second at 100 ms. `FakeTimeProvider.Advance` sets the clock to the end before it fires
  the timers, so the tests step the clock in 50 ms.
- The Windows source against LibreHardwareMonitor's simulated hardware (a 14900K, 8 P + 16 E cores,
  and an RTX 4090): the real hardware classes and detection, no driver. A read of the GPU leaves the
  processor's sensors unread. Found that way: `(double)(decimal)float` no longer rounds to seven
  digits on .NET 11 (4.410322666168213 for 4.4103227f); values now go through the float's shortest text.
- `CapFrameX.UI`: `ng build` without a warning, initial 322.55 kB raw and 89.90 kB transfer (317.26
  and 87.78 at the base: the icon component and the status service moved into chunks of their own,
  shared with the lazy sensor chunk), `sensor-view` 118.83 kB raw and 28.48 kB transfer with uPlot;
  `ng lint` clean; `ng test` 55 passed (43 and 12 new); `npx playwright test` with
  `CX_E2E_CHANNEL=msedge CX_E2E_PORT=4214` 24 passed and 6 skipped (11 and 13 new). `e2e/sensor.spec.ts`
  answers its endpoints and the event stream itself, the stream as the service writes it: the view
  takes no lease before it opens, one when it opens and releases it when it closes or leaves the
  Live tab, takes none and says why without telemetry, filters, switches logging, renews with a new
  window, shows a capture's statistics with the record library as its list, and exports CSV.
- Pictures at 1280 x 800 in Windows, GNOME and KDE Plasma, dark and light, looked at beside the
  mockup's: the same layout, density and vocabulary in each skin; no sideways scrolling.

**Known gaps.**
- **Never read from real hardware, and the service never ran** (no elevation on this machine):
  sensor values against 1.9.x on one machine (W7's acceptance), PawnIO's start and its failure
  reasons (HVCI, the blocklist, a pending restart, a version too old - the probe cannot see the last),
  the ADLX shutdown order on a Radeon, the cost of a read, the frontend against a real service's
  sensors. The idle budget and the loaded-module guard of architecture plan 8.2 are not measured.
- Captures do not log sensors yet: the selection is stored and `SensorHub.GetLoggedSensorIdsAsync`
  answers it, but writing `SensorData2` belongs to the capture lifecycle.
- The history holds what was read since the first lease, so a chart starts empty; a snapshot reaches
  every window on the stream (a store without a lease ignores it).
- PMD and HWiNFO are reported, not implemented; the PMD tab is disabled with the service's reason.
  No Linux source exists; its plan is `CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md`.
- The route's title is still "Sensor" (the title bar); the rail and the mockup say "Sensors".

**Afterwards, on the merged state (`release/2.0.0` at `b206e148`): the compact window, accessibility,
the rail.** The shell track's app modes made `/sensor?cx-mode=overlay` a real place - the Overlay mode's
480 x 640 window, whose entries are Overlay, Sensor and Settings - and the sensor view did not know it.

- **The compact window** (`data-cx-layout="compact"`, the shell's contract in `core/shell/context-list.ts`).
  No context list and no page header - the window's header names the view, as in
  `capture-compact.html`. The list's choice is folded into a field at the top of the workspace
  (`sensor-picker.ts`), drawn like that mockup's process picker: the device's icon, its name, its kind
  as a badge and its counts, and a menu (the kit's CDK menu) with every device, the All / Logged filter
  and the external sources, PMD and HWiNFO disabled there with the service's reason as the list shows
  them. Below it one line with the polling state, the window (30 s, 2 min, 10 min) and an options menu
  that holds the polling interval and Export CSV. The live tab follows in one column: three tiles to a
  row, the two charts one below the other at 160 pixels, the chosen device's table before the thread
  loads, and the workspace scrolls instead of every card. Decided: the compact window shows the live
  tab alone. Capture statistics need the record library and the Selection tab the width of a table per
  device; both are in the full window, which the header opens, and the live table's log switch already
  changes the selection device by device. When another window switches to the Overlay mode while this
  one shows another tab, the view stays - Sensor belongs to the mode - and opens the live tab, and with
  it the lease; a browser test drives that switch through `settings.changed`. The layout is the shell's
  attribute (`:host-context([data-cx-layout=...])`); the view reads `AppMode.compact` to leave the list,
  the header and the tabs out.
- **Accessibility**, through the shell track's `e2e/axe.ts`, with sensors listed: the live tab, the
  capture statistics, the selection and the polling menu in the full window; the compact window with
  its picker closed and open; a machine without sensors. Two findings, both fixed. A device in the list
  was an `option` holding its log switch - a control inside an option (`nested-interactive`); the list
  is now a list of a button that opens the device beside the switch, `aria-current` on the open one. The
  picker's `aria-label` did not contain its visible text (`label-content-name-mismatch`); it now says
  "Hardware:" visually hidden in front of what is written. Contrast is recorded, not failed, as the
  helper does for every view.
- **The rail.** The shell enables the Sensor entry when `telemetry` is available: the entry opens the
  view; unavailable, it is `aria-disabled`, its title and its accessible description are the service's
  reason, and a click neither navigates nor takes a lease.
- **Smaller.** The hardware's icons, kind names, meta line and external sources moved into
  `sensor-labels.ts`, read by the list and the picker. Passing over a disabled tab stays the view's (the
  shell's `move()` now moves the focus): a tab that cannot be chosen is not opened.

Verification on the branch, merged state included: `ng build` without a warning, initial 344.28 kB raw
and 94.82 kB transfer (344.35 and 94.90 before), `sensor-view` 53.95 kB raw and 12.88 kB transfer;
`ng lint` clean; `ng test` 115 passed (112 and 3 for the labels); `npx playwright test` with
`CX_E2E_CHANNEL=msedge CX_E2E_PORT=4231`, the `kit` project included, 83 passed and 7 skipped (70 and 7
before; 13 new: the compact window 2 - the picker and the mode switch from another window -, its
looks 6, accessibility 3, the rail 2). The compact pictures at
480 x 640 in Windows, GNOME and KDE Plasma, dark and light, top and scrolled to the end, were looked at:
no element wider than the window, the field and the cards in each skin's shapes.
`CapFrameX.Service.Windows.sln` 748 passed and 6 skipped, `CapFrameX.Service.Linux.sln` 574 passed:
no service code changed.

Still open: no mockup of the compact Overlay window exists, so its sensor part follows the compact
Capture mockup's vocabulary and the decisions above; whoever draws the Overlay window's mockup may move
things. The axe run covers the Windows look; the markup is the same in the others, their contrast
is not recorded here.

## 2026-12-08 - Capture: from the service to the view (track "Capture")

**Scope.** The seven steps of the capture track on `claude/cx2-capture-24b7a5`: the capture lifecycle
in the shared core, `/api/capture`, the capture view, the live stream, PresentMon behind
`IFrameSource`, records in the 1.x format, hotkeys through `IHotkeyBackend`, and the hotkey sound.

**Files.** Shared: `Application/Capture/*`, `Contracts/Capture/*`, `Contracts/Frames` (FrameSample fields,
`ProcessActivity`), `Core/Frames/*`, `Core/Platform/{IFrameSource,HotkeyGesture}.cs`, `Core/Capabilities/ICapabilitySource.cs` (the sensors
track's, byte for byte),
`Core/Bridge/ILiveTopic.cs`, `Api/Controllers/{CaptureController,StreamController,CapabilitiesController}.cs`,
`Api/Services/LiveStreamSession.cs`. Windows: `Windows.Capture/FrameSource/*`, the column mapper,
`Windows.Input/{Win32HotkeyBackend,WindowsSoundPlayer}.cs`, `Core/Platform/ISoundPlayer.cs`. UI:
`features/capture/*`, `data-access/{capture-contracts,capture-client,live-stream}.ts`,
`visualization/live-chart.ts`, `e2e/capture.spec.ts`. Shared lines: see "Known gaps".

**Design decisions.**
- **One clock for frames and service.** `FrameSample.TimeInSeconds` is the CPU start on the machine's
  monotonic clock (`TimeProvider.System.GetTimestamp`; PresentMon's `CPUStartQPCTimeInMs`). That is
  what lets a capture start at the request, as 1.x compares `CPUStartQPCTime` with
  `QueryPerformanceCounter`; tests drive the same clock with `FakeTimeProvider`.
- **The cut is 1.x's.** `CaptureWindow` ports `GetAdjustedCaptureData`, `DropFramesOfFirstStartTime`
  and `NormalizeTimes`: dominant swap chain, the frame in flight as start, the 2.5 s wait for late
  frames, frame-generation pairs dropped whole, equal start times spread by 0.1 ms.
- **On demand.** The frame source runs while `process.list` is leased: the view (a read keeps it 30 s),
  the live stream, later the hotkey. The orchestrator subscribes to the target while armed and keeps
  1.x's 500-frame archive.
- **Target, ignore list, history are 1.x's.** `CaptureTargetResolver` ported rule for rule (foreground
  rules unfed: no foreground port yet); a pinned process wins; the ignore list is 1.x's
  `Processes.json` (embedded where it lies) plus the user's changes in `CaptureIgnoreList.json`;
  `RunHistory` keeps slots, `GetOutlierAnalysis`, replace/ignore and aggregation.
- **Capture settings** are a settings section of their own (1.x defaults, run history on).
- **Capabilities** come from `ICapabilitySource`s (the sensors track's interface, adopted so both
  branches add the same file), so `capture`, `frames.*` and `hotkeys` follow what the host registered,
  with its reason. Linux registers an unavailable frame source and hotkey backend with their reasons.
- **Hotkeys.** `CaptureHotkeys` registers the capture and reset gestures of the settings at start and
  on change; a press goes through the orchestrator like the button. A registered capture hotkey holds
  the process list lease, so PresentMon runs while the service runs, as in 1.x - the price of
  capturing from the press on with no frontend. Windows: `RegisterHotKey` on a message thread without
  a window, `MOD_NOREPEAT`, 250 ms debounce; it sees no other key, unlike 1.x's keyboard hook.
- **Hotkey sound.** `CaptureSounds` plays 1.x's own files (`source/CapFrameX.PresentMonInterface/Sounds`,
  linked into the service output) by 1.x's rules: voice for start, stop, "no process" and "more than one
  process", tones (`sound`, 1.x's "Simple") for start and stop only, a preview when sound or volume
  change. A start is announced after its delay. Playing is the `ISoundPlayer` port; Windows uses
  NAudio's `WaveOut` (3.3.0, the version 1.x pins), one sound at a time, never throwing. Without a
  player `capture.sound` is unavailable with its reason and the view disables the setting.
- **Live stream** `/api/stream`: WebSocket, topics (`ILiveTopic`), JSON text batches at 15 Hz (not
  binary: a batch is a few kB on loopback); `capture.live` carries frames and a port of
  `OnlineMetricService`/`OnlineFpsWindow` (equal to the provider to the bit).
- **View**: one root store held by the view; the control column (`CapturePanel`) stands alone for the
  compact mode; the live chart is a uPlot instance updated with `setData` beside `chart.ts`.

**Verification.** Windows solution: 767 passed, 6 skipped (613 at the base); Linux solution: 631
passed (502). UI: 51 unit tests, 25 browser tests passed, 6 skipped. The six sound files decode with
NAudio in a test; nothing is played by a test. `RegisterHotKey` was exercised for real (register, refuse a taken gesture, release);
no key was pressed. The live stream API test was flaky (the target's subscription is up a moment
before the topic listens): fixed in the test, 25 runs without a failure. UI: `ng build` without warnings (initial 317.6 kB),
`ng lint` clean, `ng test` 51 passed, `playwright test` (msedge, port 4213) 24 passed, 6 skipped;
screenshots of the view in Windows, GNOME, KDE, dark and light at 1280x800, compared with
`capture.html`; the panel at 420x640 compared with `capture-compact.html` through a temporary route.

**Known gaps.**
- Never run against the real PresentMon, a game or elevation: the adapter is tested on replayed output.
- No hotkey was pressed for real, and no sound was heard: playback through `WaveOut` is untested.
  Linux plays no sound (no player yet).
- Records carry no CPU/GPU/RAM (no system information port) and no sensor data (`ICaptureSensorLog`
  is the sensors track's hook). Hotkey sound and overlay hiding are stored, not acted on.
- Shared files changed: settings types (one line each), `BridgeEventTypes`, both `Program.cs`, the
  Windows host csproj (references Windows.Capture and Windows.Input), `CapFrameXApiExtensions` (`UseWebSockets`), `CapabilitiesController`,
  `app.routes.ts` (CONTEXT_LIST), `e2e/looks.spec.ts` (`/capture` -> `/report`), icon sprite,
  Application.csproj (embedded `Processes.json`), two test csproj (TimeProvider.Testing).

**After the merge with the shell and sensors tracks** (`merge/cx2-capture`, `69ab746b`, taken over
from the coordinating session). On the merged tree 8 browser tests failed: the shell track's
accessibility check found `aria-required-children` on the process list in all seven of its runs - a
`listbox` whose children were section labels, notes and buttons, and none at all while nothing was
listed; its options also held the ignore button (`nested-interactive`, which the shared stub never
reached because it lists no process) - and `navigation.spec.ts` used `/capture` as a view without a
list. What was done:
- The process list is lists under headings: each item a button that captures the process
  (`aria-current` on the target) and the eye beside it. The card's name is its own text with a hidden
  "Capture" in front, because an `aria-label` that replaced the visible text is axe's
  `label-content-name-mismatch`. Ignored processes are disabled items.
- The compact Capture window (plan 4a, `capture-compact.html`): in the app mode Capture the view is the
  control column alone - target picker (a CDK menu of radio items) in place of the process list, ring,
  live numbers, start and stop, capture time, start delay, hotkey, last runs, "Open in Analysis"
  (`AppMode.choose('full')`, then `/analysis`). A hidden page heading keeps the view's name for readers
  by heading. Found by its pictures: on GNOME the header bar lies over the workspace, and a compact
  padding of 0 hid the picker under it.
- New browser tests: axe with processes, without, with "Manage" open, without capture and in the
  compact window; the rail entry enabled by an available `capture` and disabled with the service's
  reason by an unavailable one, the view still saying it; the compact window at 420x640 in the three
  looks and both themes, compared with the mockup.

Numbers on the merged tree after that: `ng build` without warning, lint clean, 120 unit tests,
browser tests 99 passed and 7 skipped (port 4221, the `kit` project included; 76 / 8 failed / 7 before);
Windows solution 902 passed, 6 skipped; Linux solution 703 passed.

## 2026-12-08 - The record library: every record, sections, keyboard, several at once, editing

**Scope.** The record-library track of the five (work package F5, UI plan 2.4 and 4): the context
list of Analysis, and next of Comparison, Aggregation and Report, from a flat list of the 200
newest records to the list `analysis.html` and `comparison.html` draw. Seven steps, one commit each,
on `claude/cx2-library-1d0468`: paging behind a virtual list; sections, order and the game filter;
the keyboard; choosing several records; editing and deleting, with the application's dialog
pattern; the first-import offer; the footer. One commit in the service between the first two.

**Files.** Mine: `CapFrameX.UI/src/app/library/` (`record-library.ts`, `record-library-store.ts`,
`record-rows.ts`, `row-heights.ts`, `record-editor.ts`, `record-edit-dialog.ts`, `record-wording.ts`,
`import-offer.ts`, a spec for each but the wording), `ui/record-card/`, `ui/dialog/dialog.ts` (new,
no feature knowledge), `data-access/record-changes-client.ts`, `data-access/import-client.ts`,
`e2e/library.spec.ts`, `e2e/library-stub.ts`. Outside them, added lines only: `data-access/contracts.ts`
(`comment` on the summary), `src/styles/controls.css` (the dialog section), `dev/kit-view.ts` (one
card), `ui/segmented/segmented.ts` (an optional `stretch` input; a tab stop while no option is
chosen), `public/icons.svg` and `tools/build-icon-sprite.mjs` (five icons; on a conflict, run the
script again), `e2e/shell.spec.ts` (two lines), `e2e/chart-gate.spec.ts` (it sorts before it looks).
Service: `RecordSummaryDto` (`Comment`, last and optional), `RecordProjection`, `RecordLibrary`
(search and order), `RecordListFilterTests`, `RecordsEndpointTests`.

**Design decisions.**
- **Pages as the user approaches them, not all of them.** The first page of 200 comes with every
  query (search, game, order); the next when the rendered rows come within 40 of the end of what is
  loaded; End reads the rest in the service's largest pages (500). A query has a generation, and a
  page of an older one is dropped. A refresh on `records.changed` asks again for as many records as
  the list holds, in pages of 500 side by side, and keeps the list on screen meanwhile - before, a
  reload blanked it - so a user deep in the list stays there. A page that overlaps the one before (a
  capture arrived between them) adds no record twice.
- **Rows of given heights rather than measured ones.** The CDK's fixed-size strategy holds one item
  size, the list has two (a card, a section label) and its experimental autosize strategy measures
  rows as they render, which makes the scrollbar jump. `RowHeightScrollStrategy` takes every row's
  height (card 50 + 2 gap, label 34, the first label 28, the row that waits for the next page 36),
  keeps prefix sums and finds the row at a position by binary search, so five thousand rows cost a
  scroll event what fifty do; it draws 480 px beyond either edge and again only once less than 240
  px is left. A card's height is therefore fixed, not whatever its text needs.
- **An order and its sections go together.** Recent (today, yesterday, this week, last week, earlier
  this month, then per month; weeks start on Monday), Date (per day) and Game sections need the list
  in date or game order; an order by frame rate has no sections, and the Recent/Game/Date row then
  shows none chosen. Choosing one sets the other (`setSort`, `setGrouping`), keeping the direction
  where it can. The sort menu offers newest, oldest, game both ways, highest average, highest P1,
  longest, most frames - the measured ones only downwards, because the service puts a record without
  the value last either way. A game section says how many captures it holds once it is complete.
- **A card leaves out what its section says.** Under Today a card gives the time, under This week the
  weekday, under a month the date; under a game's label it is titled by its comment, as in
  `comparison.html`. The second line is when, how long (or how many runs) and the comment. The
  comment was not in the summary: the service now sends it, finds it with the search (what is on
  screen has to be findable) and orders a game's captures newest first instead of by identity.
- **The open record changes only when nothing is open.** It used to switch to the first record
  whenever the list did not hold it; with pages, a record missing from the first page of a new
  order is not a record gone, and a search changes what the list shows, not what the user opened.
- **The keyboard has a cursor, not the selection.** The list is one stop in the tab order, a
  `listbox` with `aria-activedescendant`; arrows, Page Up/Down, Home and End move the cursor, Enter or
  Space opens. Opening on every arrow press would read every record passed. Arrow down leads from the
  search into the list; Ctrl+K stays the shell's. End reads all pages and scrolls after the next
  render, because the virtual list takes the new rows' heights only then.
- **Several records, as a file manager chooses them.** `<cx-record-library selection="multiple">`:
  a click chooses one, Ctrl+click and the card's box add or remove, Shift+click chooses the range from
  the record toggled last (also one just taken out, as Explorer does), Ctrl+Shift adds the range,
  Space and Shift with the movement keys do it from the keyboard. The store holds the chosen records
  in the order they were chosen, apart from the open record, and they outlast a search: a comparison
  is put together from several. `seriesColors` gives the n-th the n-th series colour. There is one
  such choice for the application; a view that wants its own clears it when it opens. The API is in
  the component's comment.
- **The dialog pattern: the CDK's behaviour, global classes for the look.** As the menu is done:
  `@angular/cdk/dialog` traps the focus, closes on Escape and gives the focus back; `.cx-dialog`,
  `-header`, `-title`, `-subtitle`, `-body`, `-actions` (a `start` button on the left), `-backdrop`
  and `.cx-field` in `controls.css` are the look; `ui/dialog` holds `DIALOG_OPTIONS` and a generic
  confirmation whose harmless answer has the focus. A confirmation opens over the dialog that asks
  it, so "Cancel" returns to it. Requests from a dialog are silent (`record-changes-client.ts`): the
  dialog says what failed beside what caused it, and the status bar would say it twice.
- **Editing and deleting from anywhere.** "Edit info" sends only the fields that changed (game,
  comment, and the processor, graphics card and memory strings 1.x called custom); delete asks,
  names the record and says the capture goes to the trash - one word for every platform, since the
  frontend does not ask which one it runs on. Both come from a context menu on every card, F2 and
  Delete on the cursor, and `RecordEditor`, which a view uses for the record it shows. The list shows
  the change at once (`replace`, `forget`) instead of waiting for `records.changed`; a deleted open
  record is replaced by the one that takes its place. `RecordEditor.lastChange` is for a view that
  holds more of a record than the list does.
- **The first import is offered once, where the captures are listed.** On the first start of 2.0 on a
  machine that had 1.x the list is empty while 1.x's folders are full. The list names the folders the
  service suggests with their counts and offers Import or Not now; the service remembers the answer
  (`settings.import.offered`), and the heading's import button brings the offer back while there is
  something to import. Folders are imported one after the other - the service dedupes by capture,
  and two folders that overlap would race - and the result is told together: imported, already in
  the library, failed, with the first reason. The suggestions are read when the list first appears,
  silently; the settings are taken only when Not now needs them.
- **The footer counts, and stops there.** The mockup gives the captures' size and "Open folder". The
  size is left out because the service cannot say it cheaply: a capture found in the service's folder
  has a file size in the index, an imported one is text in the database with none, and summing that
  text would read every capture. Opening a folder is the desktop host's to do, and there is none yet.
- **The chart gate sorts before it looks.** A virtual list has only the cards in view in the page, so
  the gate orders the list by frames, which puts the largest capture first. It now measures the
  largest capture in the database rather than in the first page: the gap section 2.5 of the UI plan
  records is closed, once the gate runs again against the service.

**What the measurement found.** The 60 fps test (below) after the sections arrived: 59.9 fps median
down, but 27 frames over 20 ms and one of 200 ms while pages loaded. The row builder wrote a month's
name for every record of every page with `toLocaleDateString`, which builds an `Intl.DateTimeFormat`
per call - tens of microseconds, times five thousand, once per page. Labels are now written only
where a section begins, every date in the list and on the cards with a formatter made once: 0 frames
over 20 ms. The median had hidden it, so the test also fails on more than five frames over 20 ms.

**Verification.**
- `ng build`: no warning. Initial 337.35 kB raw and 91.93 kB transfer, against 317.26 and 87.80
  built from `ac8cbd6c` the same way. The application's own code in the initial chunks is the same
  25.1 kB; what grew is `@angular/core` (+11.4 kB) and `rxjs` (+6.9 kB: the schedulers and operators
  the CDK's scrolling, overlay and menu use), which the builder places with the initial code although
  only the lazy analysis view uses them. Under the 350 kB warning; worth a look should it get close.
  The analysis view's chunk went from 80.58 to 231.22 kB (the CDK's scrolling, menu and dialog).
- `ng lint` clean; `ng test` 88 passed (43 at the base): row builder 10, strategy 7, store 19 (one of
  them from before), component 5, editor 2, import offer 3.
- `npx playwright test` with `CX_E2E_CHANNEL=msedge CX_E2E_PORT=4212`: 22 passed, 6 skipped (no
  service running). `e2e/library.spec.ts` adds 11: the scroll measurement, order and sections, the
  game filter, the keyboard, editing from the context menu, F2 and Escape, deleting with the
  question, deleting from the editor with a refused save shown in place, and three for the import
  offer - all against `library-stub.ts`, a stubbed library of any size with list, games, detail, edit
  and delete.
- **5,000 records at 60 fps** (headless Edge, 1280x800, 60 Hz, `scrollTop` moved by 8,000 px/s from
  inside the page, 260k px each way): final state, two runs - down while reading pages 59.9 fps median
  over 1,951 and 1,952 frames, worst frame 17.3 and 19.5 ms; up with everything loaded 59.9 fps over
  1,951 frames, worst 17.9 and 18.2 ms; no frame over 20 ms in any of the four passes. 25 list
  requests for 5,000 records, 19 cards in the page at the start, 833-835 different records heading
  the rendered rows over a pass - the rows kept moving, so the frame rate is not that of a list that
  stopped drawing.
- Services: `dotnet test` of `CapFrameX.Service.Windows.sln` 617 passed, 6 skipped (613 at the base;
  +4: a game's captures newest first both ways, the search finding a comment, a blank comment sent as
  none); `CapFrameX.Service.Linux.sln` 506 passed (502).
- Looked at, 1280x800, Windows, GNOME and KDE Plasma, dark and light, against the mockups rendered
  the same way: the list beside `analysis.html` (heading with sort and filter, search, Recent/Game/
  Date, sections, cards, footer; GNOME's footer without a line, as drawn), the list choosing several
  beside `comparison.html` (through a temporary switch of the analysis view's list, not committed),
  the sections scrolled, Date, the filtered list with its chip, the sort, filter and context menus,
  the editor, the question over it and the import offer with its result. Fixed after looking: the
  editor's subtitle gave seconds.

**Known gaps.**
- Nothing ran against the real service, which needs administrator rights and was not started: the
  list over real captures, an edit written into a capture file, a delete into the trash, an import
  from real 1.x folders, and the chart gate's new way to its card. Nor in CEF.
- The scroll measurement moves `scrollTop` from script; a wheel or a dragged scrollbar goes through
  the compositor and was not measured.
- The analysis view has no "Edit info" button yet and does not read its record again after an edit:
  `RecordEditor.edit` and `lastChange` are there for the analysis track.
- `comparison.html` has saved sets and no Recent/Game/Date row; both are the Comparison view's to
  decide. The mockup's `/` key hint in the search box is not drawn, because no key binds it.
- No section label stays at the top while its section is scrolled, the order and the sections are not
  kept across a restart, and weeks always start on Monday.

## 2026-12-08 - The analysis workspace: range, runs, tiles, bars, options, synchronization tabs, chips, export

**Scope.** The Analysis track of the five (branch `claude/cx2-analysis-8e22c1`). All eight steps of its
brief are done, each committed on its own, followed by a commit that fits the workspace into 1280x800.

**Files.** Frontend: `features/analysis/` (`analysis-{view,store,chart,header,cards,chips,location,
requests,navigator,format,export}.ts`, `series-store.ts`, `metric-{store,tiles}.ts`, `chart-toolbar.ts`,
`export-menu.ts`), `visualization/` (`chart.ts`, `chart-colors.ts`, `chart-window.ts`, `brush.ts`,
`brush-geometry.ts`, `bar-list.ts`), `data-access/analysis-contracts.ts`, `e2e/analysis{.spec,-fixture}.ts`,
specs beside each. Service: `Service.Analysis` (`AnalysisService`, `AnalysisRequest`, `MetricCatalog`),
`Contracts/Analysis` (`AnalysisDto`, `SeriesResponse`), `Api/Controllers/AnalysisController.cs` (new),
the analysis action of `RecordsController`; tests in `Analysis.Tests` (new `InputLagTests`) and
`Api.Tests`. Outside the track: `ui/page-header/page-header.ts` (an optional `[cxSubheading]` content
slot) and `Api.Tests/SettingsEndpointTests.cs` (the default tile list has five entries now).

**Design decisions.**
- **The chart and the brush show the whole run; the range is marked, not cut out.** Zooming and the
  brush change only the view; "Set as analysis range" sends `start`/`end`. Record, run (counted from
  one) and range are query parameters; a record opened whole leaves the URL `/analysis`, because the
  list's selection already says which one is open (and `looks.spec.ts` expects that URL).
- **Requests are keyed on URL strings.** `httpResource` asks again for every new request object; two
  equal strings do not.
- **A tile's millisecond line is 1.x's frame time statistic**, `GetFrametimeMetricValue` with Max and
  Min turned around, not 1000 over the rate. Parity tests pin it for every metric, in a window and with
  outliers removed. The adaptive standard deviation is the fifth default tile.
- **Tiles speak the mockup's vocabulary** (`MetricDto.Name`, "1% low"); `Label` keeps 1.x's
  abbreviation. `GET /api/analysis/metrics` lists what a tile may show; a choice patches
  `analysis.metrics`, which the analysis request now names.
- **What only the view draws is opt-in** (`AnalysisRequest.IncludeDetails`): percentile bars (P99 to
  the 0.1% low, nine rows; the median stays a tile), GPU-busy and animation error averages, the input
  lag averages. The record index, which analyses every capture, does not pay.
- **Pacing seconds** are the provider's sums recovered from its percentages; a parity test recomputes
  them the way the provider adds them.
- **Moving average** is a series kind (`movingaverage`, the provider's `GetMovingAverage` over the
  series' frames); the stutter threshold is it times the stuttering factor. Over the whole run, so near
  the start of a narrower range the line can differ from the analysis's for one filter width.
- **Input lag** is 1.x's `CalculateInputLagTimes`, put back on its frames (`inputlag` kind) and averaged
  over the window, **without 1.x's typed-in device offset** (default 10 ms): it is not measured.
- **The workspace fits 1280x800 without scrolling** in Windows, GNOME and KDE Plasma, light and dark.
  Nine percentile rows where the mockup draws seven ran 33 to 35 px past the window under a status bar;
  the bar rows are denser (14 px lines, 2 px apart) and the plot 14 px shorter (200 px) instead of
  dropping rows. The looks tests now fail when the workspace scrolls.
- **Export** writes what the view shows (`analysis-export.ts`, plain functions): the chart as a PNG of
  uPlot's canvas laid on the card's surface (the spike marker and the line labels are DOM and are not
  in it), the analysed run as CSV under 1.x's and PresentMon's column names (`TimeInSeconds`,
  `MsBetweenPresents`, `MsBetweenDisplayChange`, `MsPCLatency`), the record as JSON with its analysis
  and frames, the statistics to the clipboard tab-separated as 1.x copies them. The frames for the files
  are asked for when one is chosen. A file is a browser download; the desktop host has to turn that
  into a save dialog.

**Verification.** `ng build` without warnings, initial 323.8 kB raw / 88.9 kB transfer (317.3 / 87.8
at the base; under the 350 kB budget), the analysis chunk 205 kB raw / 57 kB transfer (80.6 / 28.2:
the CDK menu and the new parts). `ng lint` clean; `ng test` 100 passed (43 at the base);
`npx playwright test` with `CX_E2E_CHANNEL=msedge CX_E2E_PORT=4211`: 39 passed, 6 skipped (the
real-service specs), of them 28 in `analysis.spec.ts` (range, reload, reset, chart zoom, runs, metric
picker, cards, options, readout, both new tabs, chips, export of each kind, six looks without
scrolling). `dotnet test` on the final service code: `CapFrameX.Service.Windows.sln` 670 passed, 6
skipped (613 / 6 at the base); `CapFrameX.Service.Linux.sln` 559 passed (502). The pictures at 1280x800
were looked at in all six looks after the fit.

**Not verified / known gaps.**
- Nothing ran against the real service or real captures (`chart-gate.spec.ts` skipped); the brush is a
  separate canvas so the gate's draw marks stay the main chart's.
- Downloads were checked in Edge; the CEF host's handling of a download is not built yet.
- No setting for 1.x's input lag offset; no run separators on the aggregated chart; the chart PNG
  leaves out the DOM labels.

## 2026-12-08 - The five tracks joined

**Scope.** The five branches of the entry "The next views in five tracks" merged into
`release/2.0.0`, one merge commit per track, each built and tested before it was committed. What
follows is what only showed once two tracks stood beside each other; what each track built is in
its own entry above.

**Order, and where the branches met.**
- **Shell**: no conflict.
- **Sensors**: the five settings types (the window section beside the sensor section), the icon
  sprite, this log.
- **Capture**: the settings types again, both hosts' `Program.cs`, the Windows host's project file,
  the sprite, this log. The resolved merge failed eight browser tests, so it did not go into
  `release/2.0.0`: it was kept as a commit of its own, the capture branch was moved onto it, and
  the track made that state green before its branch was merged.
- **Sensors again**, for the compact window: no conflict.
- **Record library**: the segmented control (the library's tab stop, the shell's focus move), the
  kit page (the dialog card became a section of the shell track's grid), the sprite, this log.
- **Analysis**: this log.

The rules of the split held where they were followed. Contracts in files of their own, browser
tests with routes of their own and settings sections of their own left one line per track to
merge. The icon sprite conflicted in every merge, because it is one generated file and one name
list; it is regenerated from the merged list each time, and the kit page's icon list follows it
(47 icons).

**What the tracks could not see alone.**
- **The capture view's process list was no list a screen reader could use**: a `listbox` that held
  notes, headings and buttons, no option at all while the service was asked, and an ignore button
  inside every option. The shell track's accessibility check was the first to look at it. The
  capture track rebuilt it as lists of buttons under headings.
- **The analysis view met the same check for the first time.** The brush's two grips sat inside
  the selection, and a slider may not hold another control: they lie over it now. The y scale
  button was named "Scale of the y axis" while it shows "Y: Full": its name starts with what it
  shows.
- **Compact windows.** The shell track built the frame, the capture and the sensors track each
  their view, and neither view knew the frame. Both now follow it: no context list, the choice
  folded into the workspace. The compact Capture window is the mockup's; the compact sensor view
  has no mockup and is the sensors track's proposal.
- **Tests that described the neighbour as it used to be.** A shell test took `/capture` for a view
  without a list. A rail test expected the search field to be the first stop of the record list,
  which has its sort and filter buttons before it now: the test asks for a stop inside the list.
  The accessibility check waited for `cx-stat-tile` on the analysis view, which draws its own
  tiles now. The library's import test asked the page for its one status line, and the analysis
  view's export menu has one too.
- **"Edit info" was offered by one track and wanted by another.** The analysis header has the
  button now; it opens the library's `RecordEditor`. The analysis store reads the record's detail
  again after a save, from wherever it was made - the header, the list's menu, F2 - because the
  title and the chips come from the detail and the list only replaces its own line.
- **The initial bundle is 360.95 kB, 99.23 kB in transfer**, and the build warned at 350. None of
  the growth is a view that should have been lazy: measured after the library's merge, at 359 kB,
  the bundle was Angular's core (144 kB), the router (75), `common` (30), rxjs (25) and the shell
  (27), and the lazy views' use of the CDK keeps more of the first and the fourth alive. The plan's limit is 300 kB in transfer. The warning moves to
  400 kB, the error to 500.

**Verification on the joined state.**
- `ng build` without warning, `ng lint` clean, `ng test` 226 passed.
- `npx playwright test`: 152 passed, 7 skipped (those need a running service). The run includes
  the kit page on a development build and the accessibility check of the main routes.
- `dotnet test`: Windows solution 963 passed and 6 skipped, Linux solution 764 passed. Run before
  the "Edit info" wiring, which touched the frontend only.
- Looked at, from the pictures the browser tests keep: Analysis (Windows dark, KDE light), Capture
  while recording (Windows dark), the compact Capture window (GNOME dark), Sensors (Windows dark),
  Settings (GNOME light).

**Known gaps.**
- **Nothing here ran against the real service**, PresentMon, a game, a pressed hotkey or real
  sensors, and no hotkey sound was heard. Every track says so for its part; the joined state adds
  nothing to that.
- **A capture written by 2.0 carries no sensor data.** The capture defines `ICaptureSensorLog` and
  asks it at the start and the end of a run; nothing implements it. The sensors view already
  chooses which sensors are logged, so this is the next thing the two halves owe each other.
- **Contrast.** The accessibility check records what is below 4.5:1 and does not fail on it. On
  the shell track's branch that was 535 elements, 507 of them in `--cx-text-faint`; the joined
  state, with four views more, was not counted. Whether the faintest text gets darker is a
  decision about the looks.
- **Two live charts.** `visualization/live-chart.ts` (capture) and
  `features/sensor/sensor-chart.ts` are both uPlot charts fed with new data; one could serve both.
- **`ui/stat-tile` is used by the kit page only**, since the analysis view draws tiles that carry
  a second value and a menu.
- **The shared stub of the browser tests answers the analysis as it was before this round**, so
  the looks pictures show "Not available" for the percentiles. The analysis track's own fixture
  has the current shape.
- Not built in this round: Comparison, Aggregation, Report, Overlay, Cloud, the "Compare" button of
  the analysis header, the compact Overlay window.

## 2026-12-08 - The second round: Comparison, Aggregation, Report

**Scope.** The three views that work on several records are built next, again as parallel tracks on
branches cut from `release/2.0.0`, under the rules of the first round (entry "The next views in
five tracks"). This entry is the commit they are cut from. Overlay and Cloud are not in this round:
the overlay needs its backend (W9) and decisions about the tile designer first, Cloud the
connection to the web service.

**The tracks, and what each owns.**
- **Comparison** - `features/comparison/` and, in the services, the saved comparison sets
  (`Application/Comparison`, `Contracts/Comparison`, a controller of its own, the entities and the
  one database migration of this round): the chosen records in one colour each, bar chart, frame
  times, L-shape and table, saving a set. Its mockup exists.
- **Aggregation** - `features/aggregation/` with `Application/Aggregation`,
  `Contracts/Aggregation` and a controller of its own: the runs with their deviation and outlier
  marks, the aggregated result, saving it as a new record. Its mockup comes first.
- **Report** - `features/report/` with a controller of its own if it needs one: the metric table
  over the chosen records, the column picker, copying and CSV. Its mockup comes first.

All three take their records from the record library in its selection of several
(`<cx-record-library selection="multiple">`, `RecordLibraryStore.selectedRecords()`).

**Open, on purpose: one selection or three.** The chosen records live in the library's store, so
today the three views would share them: what is chosen in Comparison is chosen in Report. 1.x keeps
a list per view. The tracks build on the store's selection as it is; whether each view gets its
own is decided when all three exist and switching between them can be tried, and it is a change
in the store, not in the views.

**Files.** `CapFrameX.UI/e2e/service.ts`, `e2e/looks.spec.ts`, `e2e/navigation.spec.ts`.

**Design decisions.**
- **The tests that need the real service run on the default port only.** A session's run serves
  the build on a port of its own (`CX_E2E_PORT`), and the service's guard accepts the origin of
  port 4200 and no other. With a service running on the machine - which it is now, for the first
  time during a round - such a run found the token, did not skip, and would have been refused with
  every request. `serviceIsRunning()` now says no for a run on another port.
- **The view without a list, for the two tests that need one, is Cloud.** It was Report, which
  gets its list in this round.

**Verification.** With the service running: `CX_E2E_PORT=4219 npx playwright test` of
`looks.spec.ts`, `navigation.spec.ts`, `shell.spec.ts` and `chart-gate.spec.ts`: 19 passed, 7
skipped - the seven that need the service. `ng lint` clean.

**Known gaps.** The seven service tests were not run against the running service in this step.

## 2026-12-08 - The report, from the mockup through the service to the view (track "Report")

**Scope.** The report track of the second round: one row per chosen capture, its description and
its metrics in columns, to copy into a spreadsheet or a review (UI plan 4; 1.x's `ReportViewModel`,
`ReportInfo`, `ReportView`). Five steps, each committed: the mockup, the service, the view, the
measurement with 200 rows, the browser test. Branch `claude/cx2-report-c0d27b`, cut from `e9bb6ad2`.

**Files.**
- Mockup: `dev-plans/mockups/src/views/report.html` (new), one line in `mockup.js` (`VIEWS`), the
  generated page.
- Service: `Contracts/Report/` (`ReportDto.cs`, `ReportSettingsDto.cs`), `Application/Report/`
  (`ReportBuilder`, `ReportColumns`, `ReportRows`, `ReportSensors`, `ReportAverage`,
  `PersistedReportSettings`, `ReportExtensions`), `Analysis/ReportStatistics.cs` (new file beside the
  analysis), `Api/Controllers/ReportController.cs`; tests `Analysis.Tests/ReportStatisticsTests.cs`,
  `Application.Tests/Report/*` (five files), `Api.Tests/ReportApiFactory.cs`, `ReportEndpointTests.cs`.
- Frontend: `features/report/` (`report-view`, `report-store`, `report-table`, `report-columns-menu`,
  `report-format`, specs for the store and the format), `data-access/report-contracts.ts`,
  `ui/menu-keep-open/` (new, with a spec), `core/host/save-file.ts` (moved out of the analysis),
  `e2e/report.spec.ts`, `e2e/report-stub.ts`.
- Shared lines: `AppSettingsDto` and `AppSettingsPatch` (the section before `Capture`; `IsEmpty`
  gains `&& Report is null` on a line of its own, so the line before it lost its semicolon),
  `PersistedSettings`, `SettingsValidation` (`Validate`, `Copy`), `SettingsStore.Describe`, both hosts'
  `Program.cs` (a `using` and `AddCapFrameXReport()`), `contracts.ts` (`report?` on the settings and the
  patch), `app.routes.ts` (the route's `CONTEXT_LIST`), `tools/build-icon-sprite.mjs` and
  `public/icons.svg` (six icons: alert-triangle, arrow-down, arrow-up, chevron-right, columns-3, copy),
  `features/analysis/export-menu.ts` (saves through `core/host/save-file.ts`).

**Design decisions.**
- **One request for the whole report.** `POST /api/report { ids, usePmdValues? }` answers every
  column of 1.x's report for every record, in the order asked, with 1.x's row of averages: fifty
  captures are one request, not a hundred. A POST because fifty ids do not belong in a query string;
  at most 1,000. Every column is computed whatever is shown - the numbers are cheap next to reading
  the capture - so switching a column on needs no request. A record that is not indexed, cannot be
  read or has no frames keeps its row with its description and the reason (1.x left it out), and
  the average leaves it out. The captures are read through the sensors track's
  `RecordSensorStatistics` (the analysis's reader and cache), a scope each and up to eight at once;
  the descriptions come from the index in one query.
- **The frame rate columns are 1.x's report, not 1.x's analysis.** `ReportStatistics` (new, in
  `CapFrameX.Service.Analysis`) computes what `GetReportInfoFromRecordInfo` computes: every run's
  positive, finite frame times as one sequence, no time window, no outlier removal whatever the
  analysis is set to - so a report and the analysis of the same capture differ where outliers are
  removed, as they do in 1.x. Every number comes from `FrametimeStatisticProvider`; the animation
  error, GPU-busy average and deviation, app latency, duration and frames per 10 W are 1.x's formulas
  and roundings. Where 1.x wrote 0 or `NaN` for what a capture cannot give - frames per watt without
  power, an app latency without display times - the cell is empty. Parity tests write 1.x's formulas
  out and compare, on hand-built captures and on the 12 captures in this PC's capture folder.
- **The sensor columns read the sensors view's statistics, chosen by 1.x's names.** `ReportSensors`
  picks each column's sensor out of `CaptureSensorStatistics` by the rules of 1.x's
  `SessionSensorData2` ("CPU Max" load, the clock named exactly "CPU Max", "CPU Package" power and
  temperature, "GPU Core" load, clock and temperature, the board power before Intel's "GPU TDP",
  "GPU TBP Sim"). So the report and the Sensors view's capture statistics show the same number for
  the same sensor. That is not 1.x's report to the last place: 1.x turned every reading into a whole
  number before averaging and showed whole watts; this averages the readings and rounds as the sensor
  statistics do, power to one place - and the frames per 10 W follow that power. A capture without
  sensor data leaves the columns empty where 1.x wrote 0. With "Power from PMD" (1.x's "Use PMD
  values") the power columns and frames per watt come from the capture's PMD readings, as in 1.x.
- **The row of averages is 1.x's**: at least two rows, every number column, `Math.Round(average, 1)`
  (a half to the even place), counts and text left out. A column one row cannot fill has no average
  rather than an average of the others under the name of all - 1.x's `NaN` did the same for its
  frame metrics. It stays below the rows when they are ordered.
- **Columns, order and the switches are a settings section of its own** (`report.columns`,
  `report.showAverageRow`, `report.usePmdValues`; `resetColumns` in a patch). The columns are stored
  only once changed, so a later default reaches everybody who never chose; a key from a newer version
  is skipped, not refused. Defaults are 1.x's: 21 columns, no average row, no PMD. The game is the
  first column and always shown.
- **The table** is `cx-table` in a frame that scrolls itself: the heading row (`top`), the game
  (`left`, a row header) and the row of averages (`bottom`) are sticky, the rest scrolls under them;
  separate borders, because a collapsed border stays behind a sticky cell. The frame is a `region`
  and one tab stop, so the arrow keys scroll it. A heading is a button that sorts - up first, then
  down, as 1.x - with `aria-sort`; its context menu (right click, Shift+F10) sorts either way, puts
  the rows back in the order chosen, moves the column left or right, hides it. Cells are written once
  per answer or column change, so a new order moves rows. Found by the looks test: the visually
  hidden "no value" texts are absolutely positioned and, without a positioned ancestor, widened the
  page by 1,000 pixels; the frame is the containing block now.
- **The column picker is a menu of groups**, as the mockup draws it: capture, frame rate, frame
  timing, power, sensors, each with a submenu of checkbox entries and how many are shown, and "Reset
  to the default columns". The CDK closes a menu on every click, also on a checkbox, and toggles a
  submenu on a click right after the pointer opened it - so the click that follows the pointer closed
  it again. `ui/menu-keep-open` (`cxMenuKeepOpen`, no feature knowledge) takes the click first: a
  checkbox entry switches and the menu stays, an open submenu stays open. A column shown again goes
  beside its neighbour in the catalogue, not at the end.
- **Copy and CSV.** Copy is a menu: with the headings or the rows only, tab-separated, a line per
  row, the average last, headed with 1.x's names ("Average FPS", "1% low average FPS") so a sheet
  made from either lines up, numbers in the column's places with the reader's decimal separator (1.x
  wrote `CurrentCulture`), days as `2026-10-26` and times as `20:18`, which a spreadsheet reads in
  every language. Save CSV writes commas, a point, RFC 4180 quotes and CRLF, as the analysis's CSV.
  Saving a file moved from the analysis's export menu to `core/host/save-file.ts`: a download in a
  browser, the host's save dialog later; the analysis's tests are unchanged and green.
- **The selection is the library's.** `<cx-record-library selection="multiple" />` is the list;
  `selectedIds()` is the rows' order. The last report stays on screen while the next is asked for, so
  choosing one more capture adds a row instead of blanking the table; a capture taken out leaves at
  once. `records.changed` asks again. Nothing chosen: the workspace says how to choose.
- **Measured, and left plain** (`report.spec.ts`, 200 rows of all 40 columns, headless Edge at
  1280 x 800, eight runs on a PC shared with the other two tracks' runs): scrolling across and down
  at a fling's speed 59.9 fps median over 480 frames, worst frame 17 to 33 ms, at most one over 20
  ms; the rows in the page 75 to 190 ms after the answer, the frame that shows them 205 to 555 ms
  after it; a new order moved by Angular within 9 to 38 ms and drawn after 100 to 290 ms. Scrolling
  does not stutter, so the rows are not virtual. A new order and
  the first frame are the browser restyling and repainting 8,000 cells - Angular's part of a sort is
  about 10 ms - and neither the sticky cells nor fixed column widths changed it (tried: rows not
  sticky, nothing sticky, `table-layout: fixed` with measured widths). Should reports of hundreds of
  captures become usual, windowed rows with measured column widths are the next step.

**Verification.**
- Mockup: generated with `generate.mjs`, rendered `#view=report&bare=1` at 1280 x 800 in Windows,
  GNOME and KDE Plasma, dark and light, at the start and scrolled (Playwright through Edge); no element
  outside the window, the pictures looked at. Fixed after looking: the count chip wrapped on GNOME.
- Services, .NET SDK 11.0.100: `CapFrameX.Service.Windows.sln` 1043 passed, 6 skipped (963 and 6 at
  the base); `CapFrameX.Service.Linux.sln` 844 passed (764). The 80 new: 41 in `Analysis.Tests` (1.x's
  formulas for every frame rate column, two runs with a zero and a `NaN`, outliers left in, rounding,
  animation error, GPU-busy, duration, frames per 10 W, PMD, app latency, and one over the 12 captures
  of this PC's folder - not skipped here), 33 in `Application.Tests` (columns and 1.x's headings and
  defaults, sensor rules, the row of averages, the settings section, a row), 6 API tests (one request
  in order with an unknown and a sensorless record and the average, duplicates, no records, 400s, 401,
  the settings section). No warning from the new code.
- UI: `ng build` without a warning, initial 361.33 kB raw and 99.33 kB transfer (360.95 and 99.23 at
  the base), the `report-view` chunk 24.30 kB raw, 6.82 kB transfer; `ng lint` clean; `ng test` 245
  passed (226; 19 new: format 9, store 7, `cxMenuKeepOpen` 3); `CX_E2E_CHANNEL=msedge
  CX_E2E_PORT=4261 npx playwright test`, the `kit` project included: 169 passed, 7 skipped (152 and 7;
  17 new in `report.spec.ts`), the seven those that need a running service.
- Looked at, from the pictures the looks test keeps: the report at 1280 x 800 in Windows, GNOME and
  KDE Plasma, dark and light, at the start, scrolled and with the picker open, beside the mockup's.

**Known gaps.**
- **Nothing ran against the real service or a real host.** The report endpoint ran in the API tests'
  test host and the parity tests on the captures of this PC's capture folder (12 files, all with
  sensor data and PMD keys, all with GPU-busy times); the view ran against stubs. Not tried: a report
  over the real database, a capture imported into the database rather than read from its file, the
  clipboard and a download in the CEF host.
- **What 1.x's report has that this one does not:** dropping files or folders onto the table (the
  records come from the library, which imports), removing a row with Delete (taking it out of the
  library's choice does that), 1.x's "use display times" (`UseDisplayChangeMetrics`) and "GPU TBP
  sim for GPU FPS/W" (`UseTBPSim`), which are not settings of 2.0 - the report computes 1.x's
  defaults, frame times and GPU power. The sensor columns and the frames per watt differ from 1.x's
  report by its whole-number rounding (above).
- **The one selection for three views** stays as the second round left it: what is chosen in the
  report is chosen in Comparison and Aggregation.
- The kit page's icon list (`dev/kit-view.ts`, not this track's) does not list the six new icons.
- Contrast is recorded, not failed, as the accessibility helper does for every view.

## 2026-12-08 - Aggregation, from the mockup through the service to the view (track "Aggregation")

**Scope.** The Aggregation track of the second round, branch `claude/cx2-aggregation-38f14e`, four
steps, one commit each: the mockup, the service, the view, the browser test. 1.x's aggregation page
(`AggregationViewModel`, `AggregationView`, `RecordManager.SaveSessionRunsToFile`) is the model:
several captures of one scene, each one a run, the outliers marked, the result saved as a new record.

**Files.**
- Mockup: `dev-plans/mockups/src/views/aggregation.html` (new), one line in `mockup.js` (the view
  switcher), the generated page.
- Service: `Analysis/RunComparison.cs` (new), `Application/Aggregation/*` (service, settings section,
  registration), `Contracts/Aggregation/*`, `Api/Controllers/AggregationController.cs`; changed:
  `Application/Capture/RunHistory.cs` (asks `RunComparison`), `ICaptureRecordWriter.cs` and
  `LegacyCaptureRecordWriter.cs` (below). Tests: `Analysis.Tests/RunComparisonTests`,
  `Application.Tests/Settings/AggregationSettingsTests`, `Api.Tests/Aggregation{ApiFactory,EndpointTests,RealCaptureTests}`.
- View: `features/aggregation/*` (view, store, runs, deviation strip, result, options, save card,
  model, two specs), `data-access/aggregation-{contracts,client}.ts`, `e2e/aggregation{.spec,-stub}.ts`.
- Shared lines: one each in `AppSettingsDto`, `AppSettingsPatch` (and its `IsEmpty`),
  `PersistedSettings`, `SettingsValidation` (apply and copy), `SettingsStore.Describe`; a `using` and
  `AddCapFrameXAggregation()` in both hosts' `Program.cs`; `data: { [CONTEXT_LIST]: true }` on the
  route in `app.routes.ts`. Nothing in `contracts.ts`, the stub, the sprite or the styles.

**Design decisions.**
- **One rule for the run history and the aggregation.** The outlier analysis lived in `RunHistory`.
  It moved, unchanged, to `RunComparison` in the analysis project (`RunMetrics`, `RelatedMetric`;
  measure, median, deviation, outliers), and the history asks it; its tests did not change. Flags come
  from the provider's own `GetOutlierAnalysis`, the deviation is the same quantity with its sign.
- **A record is one run**, measured over the frame times of all its runs, without a window or outlier
  removal, as 1.x's table measures an entry. 1.x's "measure on display changes" option has no
  counterpart in the service, so frame times only, as in the run history.
- **What 1.x requires, and why a set cannot be aggregated.** A record must have frames and be of the
  process of the first record that counts (1.x: the first dropped record decides, the others are
  dropped silently). 2.0 keeps a capture that does not count in the table with the service's reason:
  another game ("Recorded from Starfield.exe, the first capture from Cyberpunk2077.exe. An aggregate
  holds the runs of one game."), no frames, unreadable, not in the library. Fewer than two runs that
  count cannot be aggregated, and the preview says so in one of four sentences (nothing chosen, one
  chosen, none counts, only one counts). Process names are compared without `.exe` and without case.
- **With and without outliers, as 1.x's two buttons.** Where some runs but not all are outliers the
  preview carries both results; saving takes `includeOutliers`. With no outlier, or only outliers,
  every run counts, as in 1.x.
- **The options are a settings section of their own** (`aggregation`: second and third metric,
  related metric, percentage; 1.x's defaults P1, P0.2, second, 3 %, and 1.x's range of 1 to 9), apart
  from the run history's as in 1.x. A request may name any of them; the preview reports what it used.
  The columns offer the frame time metrics without the average, which always stands first.
- **The preview is a POST that changes nothing**: the records travel in a body, in the order chosen.
- **Saving reuses the capture's writer.** `CaptureRecordRequest` gained an optional `System`, copied
  into the record as 1.x copies the first record's (device, CPU, GPU, RAM, board, OS, driver, app
  version, API, ReBAR, game mode, HAGS, resolution). The writer now writes the display layer and
  chains the sensor measure times as 1.x's `NormalizeStartTimesOfSessionRuns` does; before, chained
  runs kept their own sensor times. The comment stays empty and the name is 1.x's capture name, without
  1.x's `.exe.exe` (it passed a process name that already ended in `.exe`). The game name is the
  first record's; 1.x asked a running process or its process list.
- **The new record is indexed before the answer** (`RecordIndex.ScanAsync`, then `records.changed`),
  so the answer carries the record the library lists and the view can open it in Analysis
  (`RecordLibraryStore.select`, then `/analysis`). The same runs saved twice would be a second file
  with the identity of the first, which the index leaves out; the service refuses it with 409 and the
  `recordId` of the record that holds them.
- **Leaving a run out by hand** is 1.x's Delete key: the row's button takes the capture out of the
  library's choice. The view builds no choice of its own.
- **The view** follows the mockup: the runs as a `cx-table` (name over when and how long; the three
  metrics; the deviation as a badge, "outlier" in red; a remove button), a strip under it that draws
  the rule (the band of the percentage around the median, a mark per run), the result as tiles with
  the other result under each value, the options, and a card that says what the record will hold and
  what the last save did. The mockup was aligned where building it decided otherwise: two-line
  capture cells (one line cut the time off), and the icons the sprite has (`stack-2`,
  `file-description`) instead of two new ones in a file every track regenerates.

**Verification.**
- Services, .NET SDK 11.0.100: Windows solution 1006 passed, 6 skipped (963 and 6 at the base);
  Linux solution 807 passed (764). New: 14 for the rule, 10 for the settings section, 19 over the API,
  one of them the parity test with real captures.
- The numbers are 1.x's: every test computes the expected values the way `AggregationViewModel` does
  (one `GetMetricAnalysis` per record over all its frames, `GetOutlierAnalysis`, the concatenated
  frames for the result), over capture files written in 1.x's format and indexed by the record index.
  The saved record's own `/analysis` equals the preview's result. The real-capture test copied the
  running user's captures into the test's folder - three of Dying Light: The Beast and three of
  Tempest, one with three runs, all with sensor data - and checked the preview, the outliers, the
  result, and the written file's runs, frame times and chained frame and sensor times. It skips where
  no two captures of one game exist.
- UI: `ng build` without warning, initial 361.23 kB raw / 99.34 kB transfer (360.95 / 99.23 as the
  joined state's entry records it), the aggregation chunk 33.8 kB / 8.6 kB. `ng lint` clean. `ng test` 243 passed (226).
- Browser: `CX_E2E_CHANNEL=msedge CX_E2E_PORT=4251 npx playwright test` 167 passed, 7 skipped (152 and
  7 at the base; the seven need the real service), the `kit` project included. `e2e/aggregation.spec.ts` (15): an empty choice and one, runs with their
  metrics and median, an outlier with the result without and with it, a capture of another game, a
  set that cannot be aggregated with Save disabled and the reason, removing a run, options sent and
  kept, saving, saving again, opening the record in Analysis, axe with no choice, with runs, after a
  save and with a refused set, and the six looks at 1280x800 with nothing cut off and nothing
  scrolling. The pictures were compared with the mockup rendered the same way.

**Known gaps.**
- Nothing ran against the real service, which was running and left alone: no preview of the user's
  library through the running service, no file written into the real capture folder, no
  `records.changed` reaching a running frontend. The real captures were read only as copies in the
  test host.
- Should the folder watcher's own scan run at the moment a save indexes its file, one of the two can
  fail; the record is written either way, and the answer then has no record and the view says the
  library will list it.
- The options are in the view only; the settings pages have no Aggregation page.
- The choice is the library's one choice for every view, as the round decided to leave it until the
  merge.
- 1.x's result line ("Avg=… FPS | P1=…") is not shown as a line; the tiles carry the same numbers.
- A preview of many long captures reads each one (through the session cache); not measured.

## 2026-12-08 - Comparison: from the saved sets in the service to the view (track "Comparison")

**Scope.** The Comparison track of the second round (branch `claude/cx2-comparison-658d08`, cut from
`e9bb6ad2`). All six steps of its brief, each committed on its own: the view on the library's
selection with labels; the bars; the curves (frame times, frame rate, L-shape, distribution); the
table; the saved sets in the service and in the view; the eight-run half of the chart gate.

**Files.** Frontend: `features/comparison/` (`comparison-{view,state,data,labels,sort,format,requests,
header,records,chart,table,navigator}.ts`, `keyed-requests.ts`, `saved-sets.ts`, `saved-sets-list.ts`,
`label-menu.ts`, `metric-chips.ts`, `order-tools.ts`, `curve-tools.ts`, `name-dialog.ts`,
`tool-styles.ts`, specs for labels, sort and format, and the loader), `visualization/multi-chart.ts`
and `multi-chart-geometry.ts` (new, no feature knowledge) with a spec, `data-access/comparison-client.ts`
and `comparison-contracts.ts`, `e2e/comparison{.spec,-fixture,-gate.spec}.ts`. Service:
`Data/Models/ComparisonSet{,Item}.cs`, `CapFrameXDbContext` (two entities), migration
`20261208192316_AddComparisonSets`, `Contracts/Comparison/ComparisonSetDtos.cs`,
`Application/Comparison/ComparisonSets.cs`, `ComparisonSetRules.cs`, `ComparisonExtensions.cs`,
`Api/Controllers/ComparisonsController.cs`; tests `ComparisonEndpointTests`, `ComparisonSetsTests`,
`ComparisonSetSchemaTests`; the data project's README. Outside the track, lines added only:
`app.routes.ts` (the route's `CONTEXT_LIST`), `core/bridge/bridge-events.ts` (`comparisons.changed`
among the types the page listens to - the service's event reaches no page otherwise),
`library/record-library.ts` (a `cxListSection` content slot), `library/record-library-store.ts`
(`choose(records)`) with a test, `tools/build-icon-sprite.mjs` and `public/icons.svg` (alert-triangle,
bookmark, copy, device-floppy, dots, plus, sort-ascending, sort-descending, tag - 56 icons; on a
conflict, merge the name lists and run the script), `BridgeEventTypes.cs` (`ComparisonsChanged`),
both hosts' `Program.cs` and `GuardedApiFactory` (`AddCapFrameXComparisons()`),
`SchemaMigrationTests` (two table names).

**Design decisions.**
- **The comparison is the library's selection, in the order chosen**, and the n-th capture keeps
  the n-th series colour in the list and every chart. Everything else - labels, metrics, order,
  baseline, range, curve, the open set - is `ComparisonState` (root, plain signals), so leaving the
  view and coming back finds it as it was. What is asked of the service is `ComparisonData`, which the
  view provides: a loader per kind of request (`KeyedRequests`) asks for each record's detail,
  analysis and frames side by side, only for a record that was added, and cancels what was taken out.
  Nothing is read while another view has the shared selection.
- **Labels are 1.x's two choices** (`EComparisonContext`: date and time, CPU, GPU, RAM, comment, GPU
  driver, API) plus the game, joined ("8P + 16E · RTX 5090"). The default is the comment, not 1.x's
  date and time, because the mockup names its captures so and a comparison is usually of one game
  with one setting changed; a capture whose facts say nothing is named by when it was taken. A name
  typed for one capture in the comparison wins and is saved with a set (the item's `Label`).
- **The numbers are each record's own analysis** (`/api/records/{id}/analysis`), asked for the
  metrics shown, **without outlier removal**, as 1.x's comparison computes
  (`GetFrametimeTimeWindow(..., ERemoveOutlierMethod.None)`); the GPU-busy metrics are not offered,
  as in 1.x. No endpoint for several records was needed: the requests run in parallel. Changing a
  metric asks every record again and keeps the old bars meanwhile, so nothing blinks.
- **Bars, order and baseline as 1.x has them.** Up to three metrics (average, P1, P0.2 by default) on
  one scale ending at a round number; ordered by the first, second or third metric, the comment, the
  CPU or the GPU (labels with their numbers as numbers, 1.x's alphanumeric comparer), highest first,
  optionally grouped by game - and by the order chosen, which a set keeps. A capture without the
  value goes last either way. 1.x's relative mode (hover or pin a bar, read every value as a share of
  it) became a baseline: the first chosen unless another is picked; every other row says how far its
  first metric lies from it ("−1.6 %"), and the table says it for every metric.
- **One chart for several captures, beside `cx-chart`.** Captures have their frames at different
  instants; joining them onto one x axis would make eight curves of 800k points each, mostly gaps.
  `cx-multi-chart` uses uPlot's second data mode (a pair of arrays per curve) and otherwise behaves as
  `cx-chart`: drag to zoom, a marked range washed out around, token colours that follow theme and
  skin, a readout that finds each curve's frame by bisection, a draw mark for the gate. The overview
  under the frame-time chart is the analysis view's brush over the longest capture.
- **A range cuts the same seconds out of every capture**, as 1.x's range slider does, through the
  analysis' own `start`/`end`; it is set from the chart, as in the analysis view.
- **The URL holds the tab and the open set** (`?set=…&tab=lshape`); a link opens the set on its saved
  tab unless the URL names one; through the rail the view opens what was open. **The records of an
  unsaved comparison are not in the URL**: they are the selection the three views of this round
  share, and a URL of this view that rewrote it would decide the open question of one selection or
  three; what is meant to outlast a reload or to travel is a saved set; and eight ids are an address
  of 300 characters.
- **Saved sets** (`/api/comparisons`: list, get, create, patch, duplicate, delete). A set stores
  references and the view's arrangement (`OptionsJson`, `SchemaVersion`), never numbers. Names are
  unique whatever their case (a `NOCASE` unique index, checked first for a readable 409). A save names
  the revision it was made against and is refused when the set was saved meanwhile, in another
  window, rather than written over. Every change is announced as `comparisons.changed`.
- **A deleted record stays in its sets.** `ComparisonSetItem.RecordId` has no foreign key: deleting
  a capture must not change a saved comparison behind the user's back. The item is read back without
  a record, counted as missing in the list, and keeps the caption it was saved with; the view names
  it and offers to take it out, and until then a save keeps it.
- **"Modified"** compares what a save would write with what was saved: records, their names, metrics,
  labels, order, baseline, range. Another tab or the frame rate instead of the frame times is saved
  with a set but does not make it modified. Clearing every capture closes the open set.
- **The CDK keeps a menu's context from its first opening** (`CdkMenuTrigger.getMenuContentPortal`
  reuses the portal while the template is the same). A row menu bound to a set kept the set's name
  from before a rename; the menus are bound to ids and look the object up when an entry is chosen.

**What the gate found.** The first build passed the plan's two numbers - medians of 59.9 and
59.5 fps - and still missed every other frame of a pan: 77 to 79 of about 210 frames over 20 ms, the
worst 150 to 200 ms. The median hid it, as it had hidden the list's pages; the test now also fails
on more than five frames over 20 ms. A CPU profile of the pan was 87 % idle, and walking only the
visible stretch of each curve changed nothing: the cost was rasterising stroked paths of thousands of
antialiased segments (one curve: 1 slow frame; two: 34; four and eight: 41, on 60 pan steps). Where a
curve has more points on screen than the plot has pixels, it is now drawn as one filled 1-pixel-wide
column per pixel from its lowest to its highest value - the envelope uPlot strokes for a crowded
column, as an axis-aligned fill - and as uPlot's line where it has room. Afterwards: 0 or 1 slow frames
for 1, 2, 4 and 8 curves.

**Verification.**
- **Chart gate, eight runs of 100,000 frames** (`e2e/comparison-gate.spec.ts`, headless Edge on
  Intel Arc B390 through ANGLE/D3D11, 1280x800, stubbed data), three runs: first paint 57.9 to
  73.8 ms after the last series arrived (20.6 to 25.9 ms building uPlot and drawing 800,000 points;
  budget 150 ms); drag-zoom 59.9 fps median, 1 frame over 20 ms (the release, 66.5 to 66.9 ms); pan
  with the overview 59.9 fps median over 231 to 253 frames, 0 to 1 frames over 20 ms, worst 17.3 to
  38.3 ms, 77 redraws. In the full run and the final one: first paint 63.6 and 73.4 ms, zoom 0 and 1
  frames over 20 ms, pan 3 and 1. **Budget met**; section 2.5 of the UI plan now records it.
- `ng build` without warnings; initial 360.99 kB raw / 99.24 kB transfer (360.95 / 99.23 at the base),
  the comparison chunk 74.6 kB raw / 18.5 kB transfer. `ng lint` clean. `ng test` 253 passed (226 at
  the base: labels, order and formatting, the loader, the chart's column folding, `choose`).
- `npx playwright test` with `CX_E2E_CHANNEL=msedge CX_E2E_PORT=4241`: 171 passed, 7 skipped (152 / 7
  at the base; the seven need the real service), the kit project included.
  `comparison.spec.ts` (18): choosing and colours, the label menu, renaming and removing, the bars with
  their requests, order and baseline, the metric chips, the tabs and the URL, frame times and frame
  rate with a range, the table beyond eight captures, saving, saving again, closing, opening,
  renaming, duplicating and deleting a set, a link to a set with a deleted capture, a taken name and a
  set saved meanwhile, axe with captures and without (contrast recorded, not failed), and six looks
  at 1280x800 that fail when the page scrolls sideways or the workspace scrolls.
- `dotnet test`: `CapFrameX.Service.Windows.sln` 990 passed, 6 skipped (963 / 6 at the base: 16
  endpoint tests, 5 application tests, 6 schema tests); `CapFrameX.Service.Linux.sln` 791 passed (764).
- Looked at, 1280x800: the bars with the saved sets open in Windows, GNOME and KDE Plasma, dark and
  light, beside `comparison.html` rendered the same way; the frame-time chart with a range, the
  L-shape, the table of ten captures, a set modified, a set with a deleted capture, eight runs of
  100,000 frames.

**Known gaps.**
- **Nothing ran against the real service**: no set was written to the real database, the migration
  was applied only to test databases, and no real capture was compared - the numbers in the pictures
  are the fixture's, not the service's. The gate measured stubbed frames.
- **The migration was scaffolded without the `dotnet-ef` tool**, which is not installed here, through
  EF's design-time services from a throwaway console project (README of the data project). The tests
  migrate real SQLite files with it; `dotnet ef migrations list` was not run.
- **Not built**: the mockup's **Variances** tab (1.x's `GetVariancePercentages` has no endpoint; numbers
  computed in the page would not be the provider's), the **Export** button, 1.x's custom chart title,
  legend font size and per-record colour picker, and **"source: display changes"** (1.x can compute a
  comparison from display times; the analysis endpoint computes from presents, which the view says).
- **The last opened set is not reopened after a restart** of the application (CEF plan section 6): it
  would need a setting of this view, which was left out to keep the shared settings types untouched.
  Within a run the set stays open across views and in the URL.
- The selection is still one for every view; this view closes its open set when the selection is
  cleared, which another view's "clear" would do as well.
- The frame-time curves of up to eight captures; a ninth and later capture is in the bars and the
  table only (the legend says how many).

## 2026-12-08 - The second round joined, and a choice of records per view

**Scope.** The three branches of the second round merged into `release/2.0.0`, one merge commit per
track, each built and tested before it was committed, and the decision the round had left open:
whether the views that work on several records share one choice. What each track built is in its
own entry above.

**Order, and where the branches met.**
- **Report**: no conflict.
- **Aggregation**: the settings types (the report section beside the aggregation section), the
  mockup's list of views and its generated page, this log.
- **Comparison**: both hosts' `Program.cs`, the icon sprite, this log.

The mockup page is generated from its sources and was generated again rather than merged. The icon
sprite was regenerated as in the first round; two tracks had added `alert-triangle` in different
places of the name list, which merges without a conflict and would have put one id into the sprite
twice. The list is sorted now and holds every name once (60 icons).

**Design decision: every view has a choice of its own.** The chosen records lived in the library's
store once, so Comparison, Aggregation and Report shared them. With all three views built, their
code says what that costs: a comparison of four captures, opened from a saved set, is four runs of
different scenes to the aggregation, which refuses them and offers "Clear" - and its clear emptied
the one choice there was, the comparison's with it. Read from the code, not tried in the browser
before the change. 1.x keeps a list per view. The store
now keeps a choice per scope: `RecordLibraryStore.selection('comparison')` hands a view its own
(`records`, `ids`, `toggle`, `clear`, `choose`), and the list is told the same name
(`<cx-record-library selection="multiple" scope="comparison">`). A scope is named on both sides
rather than switched in the store, so nothing depends on which view is open or on what was created
first: a saved set that opens while the view is still being built chooses into the comparison's
scope and no other. An edit and a delete reach a record in every choice. The scope without a name
remains for a caller that names none.

**Files.** `library/record-library-store.ts`, `record-library.ts` and the store's spec; the stores
and views of `features/comparison`, `features/aggregation` and `features/report` (the scope, where
they read and change the choice); `e2e/selection.spec.ts` (new); in the merges
`tools/build-icon-sprite.mjs`, `public/icons.svg`, `dev/kit-view.ts` (its icon list),
`dev-plans/mockups/src/mockup.js` and the generated page.

**Verification on the joined state.** The service was running on the machine, so the browser tests
ran on a port of their own (`CX_E2E_PORT=4219`).
- `ng build` without warning, initial 361.64 kB raw and 99.48 kB transfer. `ng lint` clean.
- `ng test`: 292 passed. Three of them are new, for the choice per scope: two scopes that do not
  see each other, a range that starts where its own scope chose last, an edit and a delete that
  reach every choice.
- `npx playwright test`: 204 passed, 7 skipped (those need the service on the default port). One
  is new: two captures chosen in Comparison are not chosen in Aggregation or in Report, and are
  still chosen on the way back.
- `dotnet test`: Windows solution 1113 passed and 6 skipped, Linux solution 914 passed. Run before
  the change to the choice, which touched the frontend only.
- Looked at, from the pictures the browser tests keep: Comparison with a saved set open (Windows
  dark), Aggregation with an outlier and a capture of another game (GNOME light), the Report over
  eighteen captures (KDE dark).

**Known gaps.**
- **Nothing ran against the real service.** It was running in the build of the first round, which
  has none of the three new endpoints; the views were not opened against it. No comparison set was
  written to the real database, no aggregate into the real capture folder, no report asked over
  the real library.
- **Comparison**, as its entry says: no Variances tab (it needs an endpoint), no export, no
  "display changes" source, and the last set is not opened again after a restart.
- **The options of the three views are in the views only**: the settings have no page for them.
- **`ui/menu-keep-open`** came with the report's column picker and fixes two habits of the CDK menu
  (a ticked entry closed the menu; a submenu just opened by the pointer closed again on a click).
  The other menus with ticked entries do not use it yet.
- Not built: Overlay and Cloud.

## 2026-12-16 - Four settings pages, the comparison's export, and windows down to 1024 x 640

**Scope.** Frontend only; the service is untouched. Three things the views of the first two rounds
had left open and that needed nothing new from the service: a settings page for each section of
settings a view keeps, the export the comparison's mockup has had from the start, and the layout
in a window narrower or shorter than the 1280 x 800 the views were drawn for.

**Settings pages: Capture, Aggregation, Report, Sensors.** `/api/settings` has carried the four
sections since the tracks that built their views; the frontend's types named only the report's.
- **Capture** is the one that adds something. Of the seventeen capture settings the capture view
  shows ten - the ones a benchmark session changes between runs. Seven could not be set anywhere:
  the hotkey that empties the run history, how many runs make a history, its second and third
  metric, how far from the median an outlier lies, which metric that is measured on, and whether an
  outlier is captured again or only marked. The page has all seventeen, in four cards. A hotkey is
  typed as text and checked by the service, as in the capture view; one it refuses goes back to
  what it was and the error surface says why.
- **Aggregation**: the four options of the aggregation view, which keeps them in the settings as
  1.x does.
- **Report**: the row of averages, where power comes from, and the columns in their order, by
  name. Choosing and moving columns stays at the table, which shows what a choice does; the page
  leads there and puts the columns back to those of a fresh installation. The names come from a
  report of no records, which is the catalogue alone.
- **Sensors**: the polling interval, how many sensors captures log, how many the user switched
  away from their default, and the way back. Choosing sensors stays on the sensor view's Selection
  tab; the page links to it (`/sensor?tab=selection`, which the view now reads once when it opens).
  Reading the catalogue for the counts takes no lease, so nothing is polled for this page.

Every page writes through the settings (`PATCH /api/settings`, one section per patch) and resets
from `/api/settings/defaults`, as the pages before them. A service without a section - an older
one, or one that does not capture - gets a sentence instead of an empty page, and no reset button.

**Design decision: a page per view, though the mockup lists none for two of them.** The mockup's
categories are General, Appearance, Capture, Analysis, Overlay, Sensors, Hotkeys, Paths and
storage, Account and cloud, Updates and About. Aggregation and Report are not among them, and each
keeps a section of settings. They stand after Analysis, named as their views are, rather than as
cards on a page of another name where nobody would look for them. The capture's two hotkeys are on
the Capture page until the Hotkeys page has more than those two to show.

**Design decision: a page asks for what only it needs.** The settings store asks four things when
the settings open. The metric list, the sensor catalogue and the report's columns are asked by the
page that shows them, when it is opened, and silently: without them a picker still shows what is
chosen, and a column is listed by its key.

**What the pages share.** `core/metrics/run-metrics.ts` is what a run can be measured by besides
its average - 1.x's list without the average and the GPU-busy metrics - which the aggregation
view's options card had written out for itself and now takes from there, as the two pages do. No
feature imports another one, so what two of them need lives in `core/` or `data-access/`: the
offered polling intervals moved to `data-access/sensor-contracts.ts`, where the outlier percentages
of the aggregation already were.

**The comparison's export.** The header has the mockup's Export button, a menu of three:
- **Chart as PNG**: the chart of the open tab - frame times or frame rate, L-shape, distribution;
  on the Bars tab the frame times under the bars. `cx-multi-chart` gained `toPng`, as `cx-chart`
  has one, with a difference: the picture carries a title and a legend above the plot and the unit
  of the y axis, drawn onto the canvas. On screen the legend is the card's, in the DOM, and the
  analysis's picture leaves it out because one capture needs none; a picture of four curves that
  does not say which is which is of no use to whoever receives it. The table's tab has no chart,
  and the entry is disabled there. 1.x saves these charts as SVG or PNG; SVG is not offered, since
  the chart is a canvas.
- **Table as CSV** and **Copy table**: every capture in the order on screen, under the label it
  has in this comparison, with the game, when it was captured, which one is the baseline, the value
  of every metric, its difference to the baseline in percent, the share of the time lost to
  stutters and the frames analysed. The numbers are the ones the table shows, rounded as it rounds
  them (`comparison-export.ts`, plain functions with a spec). CSV with a point, the clipboard with
  the reader's decimal separator, as the report writes its two. 1.x has no table to export.

A file is named after the open set, else the one game of the captures, the chart, and when it was
exported.

**Windows down to 1024 x 640.** Pictures of every view at 1024 x 640 and 1100 x 620 showed no
view scrolling sideways and six places that broke:
- Analysis and Comparison: the tools at the end of the tab row lay over the tabs. At 1024 the
  comparison's Table tab was wholly under "Sort" and could not be clicked.
- Capture: the four fields of the settings card were squeezed until "F11" and "20" were cut off,
  the heading of the live chart broke into three lines, and the run history, taller than the row it
  was given, lay over the log.
- Aggregation: the run table lost its first column - the names - to the fixed widths of the others,
  and in a short window shrank to a single row.
- Analysis: the frame pacing card cut the names of its shares down to a letter.
- Sensors: a chart's heading was cut to "TEMPER…".

**Design decision: measure, do not set a width, where the content decides.** The tab row is now a
kit component, `cx-tab-row`: the tabs as its content, the tools in an element marked `cxTools`. It
measures whether both fit - where the last tab ends, how wide the tools of the open tab are, how
wide the row is - and puts the tools on a line of their own under the tabs where they do not. In a
wide window it draws exactly what the two views drew before. A width set in a stylesheet would have
been wrong for the next tab, the next language and the other fonts of GNOME and Plasma.

**Design decision: ask the workspace, not the window.** Where a view lays cards side by side, how
many fit depends on how wide the workspace is, and the list beside it is as wide as the user
dragged it. `cx-workspace` is a query container of that name, and the views' stylesheets ask it:
under 760 pixels the aggregation's options go under its runs, the comparison's table under its
chart, the analysis's latency card under the other two; under 700 the two sensor charts under each
other. The capture's settings card asks its own width and lays its fields out in three columns,
then two, with the sound in a row of its own.

**Design decision: a view scrolls before a card gives way.** The capture's and the aggregation's
grids took the height the window left and shrank with it, to a floor that was a number. The
capture's first row is now as tall as the run history needs, which grows with the runs of a
history - and that was a fault at the size the view was drawn for as well, which no test had met
because the tests' history has three runs: with the old rules put back over the page and a history
of ten, the card's content ran 99 pixels beyond its box at 1280 x 800, onto the log. A test now
has ten. The log fills the height the settings card gives its row and scrolls inside it, however
long it gets. The aggregation's run table keeps its heading and three runs at the least (all of
them, in a narrow workspace, where the page scrolls anyway and a table scrolling inside it would be
two scroll bars for a handful of runs). Where that is more than the window has, the workspace
scrolls.

1024 x 640 is what a 1366 x 768 display leaves at 125 % scaling. It is in the UI plan (4a, 6.2) as
the smallest size the host gives the Full window; a browser tab can be made smaller and is then on
its own.

**Files.** New: `features/settings/{capture,aggregation,report,sensors}-page.ts` and
`settings-fields.ts`; `core/metrics/run-metrics.ts` with its spec;
`features/comparison/comparison-export.ts` with its spec and `comparison-export-menu.ts`;
`ui/tab-row/tab-row.ts` with its spec; `e2e/narrow.ts`. Changed: the settings' routes and
categories; `data-access/contracts.ts` and `sensor-contracts.ts`; `visualization/multi-chart.ts`
and its geometry; `ui/workspace/workspace.ts`; the views and cards named above; `dev/kit-view.ts`;
`e2e/shell-stub.ts` (the four sections and what their pages read) and the specs of the six views;
the UI plan (2.4, 4, 4a, 6.2).

**Verification.** No service was running; the browser tests answer the API themselves and ran on a
port of their own (`CX_E2E_PORT=4219`).
- `ng build` without warning, initial 361.58 kB raw and 99.17 kB transfer. `ng lint` clean.
- `ng test`: 308 passed. Sixteen are new: the metric choices, the export's CSV, text and file
  names, the rows of a legend, and when the tools of a tab row stack.
- `npx playwright test`, the whole suite with the kit page: 228 passed, 7 skipped (those need the
  service on the default port), **3 failed**. One test was added to the capture's spec after that
  run; that spec ran again, 32 passed. Twenty-eight tests are new: the four pages (what they show,
  what a change sends, a refusal, the reset, a service without the section, axe, the compact
  window), the export (CSV against the table on screen, the picture's size and name, the
  clipboard), the tab the sensor view starts on, and each of the six views at 1024 x 640.
- **The three that failed are the frame rate gates** - the list of 5000 records, the report of 200
  captures, the comparison's chart of eight runs - each with a median of 40.5 frames a second
  where it wants 58, 55 and 50. They fail the same way without this change: the working tree was
  set aside, the build of the commit before it tested, and the three failed with 40.5 to 40.7. The
  cause is the machine at the time of the run, not the page: on an empty page the same browser
  handed out an animation frame every 24.5 ms, 40.8 a second, while the display reported 60 Hz. The
  machine ran on battery at 61 %, which is the likely reason and was not tested by plugging it in.
  The same three passed on this machine in the run the entry of 2026-12-08 records. **So what this
  change does to those three numbers is not measured**: a browser that draws 40 frames a second
  cannot show whether a view could draw 60. They have to run again on mains power.
- `dotnet test` was not run: no file of the service changed.
- Looked at, from the pictures the browser tests keep: every view at 1024 x 640, the four settings
  pages at 1280 x 800 and the Capture page in the compact window, the Export menu, and the exported
  picture of four frame time curves with its title, legend and unit.

**Known gaps.**
- **Nothing ran against the real service**, as after the second round: the pages were not opened
  against it, no setting was written to the real configuration, no hotkey typed here was pressed.
  That the service takes the four sections in a patch, has their defaults and answers a report of
  no records with its columns was read from its code (`AppSettingsPatch`, `SettingsController`,
  `ReportBuilder`), not seen.
- **Not looked at in the GNOME and KDE looks or the light theme**: the new pages and the stacked
  layouts. They are built from kit components that the kit page shows in every look; the browser
  tests of the pages run in the Windows look.
- **Below 1024 x 640 nothing is promised**, and the host that would hold the window to that size
  does not exist yet.
- **The picture of a chart has no bars.** The bars of the first tab are DOM, not a canvas, and are
  in no picture; the table says what they say.
- Still open from before: the comparison's Variances tab, its "display changes" source, opening the
  last set again after a restart; settings pages General, Overlay, Hotkeys, Account and cloud,
  Updates; Overlay and Cloud.

## 2026-12-16 - Tidying up: two menus that stay open, the last set after a restart, the other looks

**Scope.** Three small things the entries before this one list as open. One of them needed the
service: a field in its settings.

**Menus that hold two choices stay open.** `ui/menu-keep-open` came with the report's column picker;
the entry of 2026-12-08 says the other menus with ticked entries do not use it yet. Looked at one
by one, most of them should not. A menu of one choice - the run of a record, the y scale, the
polling interval, the baseline, the app mode - closes with the choice, and that is right. Two menus
hold two choices that are made together, and closed after the first:
- the comparison's **Label** menu: what names a capture first, and second;
- the comparison's **Sort** menu: by what, and which way.

Both keep open under a click now, with the rows behind them already renamed or reordered; a click
beside the menu or Escape closes it. The rule is written where the directive is: on the entries of
a list to tick, and on the radio entries of a menu that holds more than one choice made together.
The directive needed no change - it announces the entry's `cdkMenuItemTriggered` itself, and a
radio entry's tick follows the caller's `cdkMenuItemChecked` as a checkbox entry's does.

**The set that was open last opens again after a restart.** The architecture plan asks for it
("Remember the last opened saved set and restore its saved revision when the Comparison view is
opened after restart") and rules out the page's storage for what belongs to a saved set. So the
service remembers it: a `comparison` section of the settings with one field, `lastSetId`.
- **Service.** `ComparisonSettingsDto`, `ComparisonSettingsPatch` (`lastSetId` to remember,
  `forgetLastSet` to let go - a field left out is left alone, so letting go needs a word of its
  own) and `PersistedComparisonSettings`, built as the window's section is. The settings are
  checked without the database, so whether the set exists is not asked; the empty identity is
  refused. Deleting a set through `/api/comparisons` forgets it if it is the one remembered, so the
  settings do not point at a set that is gone.
- **Frontend.** `SavedSets` tells the service when the open set changes - opened, saved as a new
  one, let go, deleted - and only then (`ComparisonState.rememberedSetId` is what it was told
  last). `ComparisonNavigator` puts the remembered id into the address the first time the view is
  opened in a run, from where it opens like any other set.

**Design decision: once per run, and only where nothing says otherwise.** An address that names a
set, a set already open and captures already chosen all win over what was open yesterday. After
the first time the view was opened, what is open is the application's own state again: a set the
user let go of stays closed when the view is left and entered again, whatever the settings still
say on their way. A remembered set that turns out to be gone is opened quietly - nobody asked for
it by hand, so nobody is told it failed - and the service is told to forget it.

**Design decision: the note is silent.** Telling the service which set is open is the view's
bookkeeping. It goes through a request of the comparison's own client that reports no failure,
rather than through the settings' `save`, whose failures reach the error surface: a service that
cannot keep the note - an older one - costs the user nothing they asked for.

**The other looks.** The four settings pages and the five narrow layouts of the entry before this
one had been looked at in the Windows look only. Their tests now run in three looks - Windows
dark, GNOME light, KDE dark (`LOOKS` in `e2e/narrow.ts`) - and the pictures were looked at. The
pages and the layouts hold in all three.
- **Found on the way, and older than both rounds:** in the GNOME look the header is only as wide
  as the workspace and ends in the state of the service and the window buttons. Its three columns
  were `1fr auto 1fr` around a search field of a set width, so at 1024 pixels the end, which was
  wider than its column, lay over the search by 108 pixels: "Service connected" on top of
  "Ctrl K". Neither side gives way below what it holds now, and the search between them is centred
  while there is room and narrower where there is not. A test checks it in the three looks at
  1280 and at 1024; put against the header as it was, it fails in the GNOME look.

**Files.** Service: `Contracts/Comparison/ComparisonSettingsDto.cs` and
`Application/Comparison/PersistedComparisonSettings.cs` (new), `AppSettingsDto`, `AppSettingsPatch`,
`PersistedSettings`, `SettingsValidation`, `SettingsStore`, `ComparisonsController`; tests
`ComparisonSettingsTests` and `ComparisonSettingsEndpointTests` (new). Frontend:
`features/comparison/{label-menu,order-tools,saved-sets,comparison-navigator,comparison-state}.ts`,
`data-access/{contracts,comparison-contracts,comparison-client}.ts`, `ui/menu-keep-open` (its
comment), `core/shell/shell-header.ts`; `e2e/narrow.ts`, `e2e/shell-stub.ts` and the specs of the
six views.

**Verification.** No service was running; the browser tests answer the API themselves and ran on a
port of their own (`CX_E2E_PORT=4219`).
- `ng build` without warning, initial 361.92 kB raw and 99.24 kB transfer. `ng lint` clean.
- `ng test`: 308 passed, as many as before; this round added no unit test.
- `npx playwright test`, kit included: 255 passed, 7 skipped (they need the running service), none
  failed; 24 more than the full run of the entry before this one, counted by comparing the titles
  of both runs. Five open the set from before a restart, ten are the five narrow layouts in two
  more looks, eight the four settings pages in two more looks, and one - the capture's history of
  many runs - belongs to the round before and was written after its full run. The tests of the
  two menus were rewritten, not added, and the header is checked inside the analysis' narrow test.
- **The three frame rate gates passed in that run**, each at a median of 59.9 frames a second: the
  comparison (zoom and pan, first paint 59.5 ms after the last of 8 x 100000 points), the library
  of 5000 records and the report of 200 captures. So the two rounds' changes are measured now, and
  they hold. The machine was still on battery (56 %), which corrects the entry before this one:
  the battery is not what held the browser at 40 frames a second an hour earlier. What did is not
  known.
- `dotnet test CapFrameX.Service.Windows\CapFrameX.Service.Windows.sln`: 1129 passed, 6 skipped.
  `dotnet test CapFrameX.Service.Linux\CapFrameX.Service.Linux.sln`: 930 passed. Sixteen are new:
  ten in `ComparisonSettingsTests`, six in `ComparisonSettingsEndpointTests`.
- Looked at, in GNOME light and KDE dark: the Capture settings page and the narrow layouts of
  Analysis, Comparison, Capture, Aggregation and Sensors. The Aggregation, Report and Sensors
  pages were checked by their tests in the three looks, not by eye.

**Known gaps.**
- **Nothing ran against the real service**, as before: no set was opened, remembered and found
  again across a real restart of the service and the page. The parts are tested each on its side -
  the service keeps and forgets the id through its API, the page reads and writes it against a
  stub - and the wire names are pinned by a service test that sends what the page sends.
- **Why the browser drew only 40 frames a second** in the entry before this one is open. The gates
  passed here, on the same machine in the same state as far as it was looked at; a failing gate is
  still to be put against an empty page first.
- **A set deleted in another window while it is open here** stays on screen, as before; the
  service has forgotten it, and this window's next note - when the set is let go of - says the
  same again. Read from the code, not tried with two windows.
- Still open: the comparison's Variances tab and its "display changes" source; settings pages
  General, Overlay, Hotkeys, Account and cloud, Updates; Overlay and Cloud.

## 2026-12-16 - The shared core asks no operating system: ports for the platform, the installation and earlier captures

**Asked for.** Separate paths for Windows and Linux for the game's performance data and for the
hardware telemetry, behind general interfaces, with several platforms in mind also for the
installation that comes later. This entry is the shared side of it; the Linux sources for frames
and sensors have the entry after this one.

**What was there.** The two ports the request names existed and were general: `IFrameSource` and
`ITelemetrySource` in `Service.Core/Platform`, with PresentMon and the LibreHardwareMonitor port
behind them on Windows. What was missing was around them:
- **The shared API asked the operating system itself, in four places** - against the rule of the
  architecture plan (1 and 4) that composition is the host's and shared code has no OS checks:
  `AppController` and `CapabilitiesController` named the platform and the architecture from
  `OperatingSystem`/`RuntimeInformation`; `CapabilitiesController` worded two fixed entries
  (`monitoring.pawnio`, `overlay.rtss`) by `OperatingSystem.IsWindows()`; `ImportController` offered
  CapFrameX 1.x's folders only `if (OperatingSystem.IsWindows())`, through a method of the shared
  application layer marked `[SupportedOSPlatform("windows")]`; `RecordIndexPlanner` chose its path
  comparer by `OperatingSystem.IsWindows()`.
- **Nobody noticed because the architecture test covered three of the seven shared assemblies**
  (Contracts, Core, Application), and looked for the platform attribute on the assembly only.
- **Nothing described an installation.** `CaptureSounds` looked for its files beside its own
  assembly (`AppContext.BaseDirectory`), which holds on Windows and in a build output and not in a
  Linux package that keeps binaries and shared files apart.
- **A capture's process got `.exe` appended** in the shared record writer, whatever the platform.

**Ports added** (`CapFrameX.Service.Shared/src/CapFrameX.Service.Core/Platform`):
- **`IPlatformInfo`**: the platform's id (`PlatformIds` in the contracts: `windows`, `linux`), its
  description of itself, the process architecture, and the extension its programs carry. All the
  shared core knows about the platform; `WindowsPlatformInfo` and `LinuxPlatformInfo` say it.
- **`IAppPaths.PathComparer`**: how the platform tells two paths apart. A default member - case
  counts - that `WindowsAppPaths` overrides; the record index gets it through
  `RecordIndexOptions.PathComparer`, the import's suggestions as a parameter.
- **`ILegacyCaptureLocator`**: where an earlier CapFrameX kept captures. `CapFrameX1CaptureLocator`
  in `Windows.Platform` now holds what the shared `ImportSources` knew about 1.x (its settings file
  in the roaming profile, the `MyDocuments\` token); the shared part keeps what is the same
  everywhere - a folder is offered once, only with captures in it, never the watched one. The Linux
  host registers none: the Avalonia application's captures are CSV with a sidecar, which no importer
  of this service reads yet.
- **`IInstallation`** with `InstallationManifest` and `Installation` (architecture plan 3.4, new):
  kind (`system`, `user`, `portable`, `unmanaged`), packaging, program folder, folder of the shipped
  read-only files. Read by each host from `installation.json` beside the binaries.
  `CaptureSounds` takes its files from `ResourceDirectory`; `/api/app/paths` reports
  `programDirectory`, `installation` and `packaging`.

**Design decision: the package says what it is.** The installation is not guessed from the folder
it lies in (an MSI can be installed anywhere, and a path under `/usr` proves nothing). An installer
or a distribution package writes the manifest; without one the installation is `unmanaged`, which
is what every build is today, as no installer for 2.0 exists. One format for every way of
installing on both platforms is what lets installers come later without the service learning about
any of them. Portable mode keeps its own marker - it decides where the service writes, which a host
has to know first - and wins over a manifest. A first draft let an AppImage make itself known
through the variable its runtime sets; dropped, because the packaging step can write the same file
and a second mechanism would have been one to keep in step.

**Design decision: a host that forgot a port does not start.** `MapCapFrameXApi` asks for
`IPlatformInfo` and `IInstallation` and throws with the name of the missing one. The shared core
cannot fall back on a default for either without asking the operating system.

**Design decision: the process is named as its platform names programs.** `game.exe` on Windows, as
in every 1.x record; on Linux nothing is added, so a native game keeps its bare name and a game
that runs through Proton the `.exe` it is reported with.

**Design decision: what one platform lacks is said by the hosts.** `overlay.rtss` moved from the
API's fixed list into `WindowsPlatformCapabilities` (planned) and `LinuxPlatformCapabilities`
(unavailable), beside PMD and HWiNFO; both hosts list the same three ids, each pinned by a test on
its side. `monitoring.pawnio` is gone: `telemetry.lowlevel`, which the telemetry source reports
about itself, says the same with the real reason. No view read either id.

**Visible from outside.** `/api/capabilities` no longer lists `monitoring.pawnio`, and lists
`overlay.rtss` only where a host reports it; `/api/app/paths` has three more fields; a service
without a declared installation finds its sounds beside its binaries as before.

**The architecture test** (`SharedCoreBoundaryTests`) now runs over all seven shared assemblies and
checks platform attributes on the assembly, on types and on members, and that no method is
implemented by a native library. The list of ports is spelled out, so a new one fails there until
somebody looked at both composition roots. Tried: with `OperatingSystem.IsWindows()` put back into
`CapabilitiesController`, the test for `CapFrameX.Service.Api` fails.

**Files.** Shared: `Core/Platform/{IPlatformInfo,IInstallation,InstallationManifest,Installation,
ILegacyCaptureLocator}.cs` (new), `IAppPaths.cs`, `Contracts/App/{PlatformIds.cs (new),
AppPathsDto.cs}`, `Application/Records/{ImportSources,RecordIndexOptions,RecordIndexExtensions,
RecordIndex}.cs`, `Application/Capture/{CaptureSounds,LegacyCaptureRecordWriter}.cs`,
`Records/RecordIndexPlanner.cs`, `Api/Controllers/{App,Capabilities,Import}Controller.cs`,
`Api/CapFrameXApiExtensions.cs`. Windows: `Windows.Platform/{WindowsPlatformInfo,
CapFrameX1CaptureLocator}.cs` (new), `WindowsAppPaths.cs`, `WindowsPlatformCapabilities.cs`
(renamed from `WindowsSensorSourceCapabilities.cs`), the host's `Program.cs`. Linux:
`Linux.Platform/LinuxPlatformInfo.cs` (new), `LinuxPlatformCapabilities.cs` (renamed from
`LinuxSensorSourceCapabilities.cs`), the host's `Program.cs`. Tests: `Shared.Tests/Architecture`,
`Shared.Tests/Platform/{InstallationTests,ImportSourcesTests}.cs` (new), the sounds and record
writer tests, `Records.Tests/RecordIndexPlannerTests.cs`, `Api.Tests/{TestPlatform,
PlatformEndpointTests}.cs` (new) with the five test hosts and the import tests,
`Windows.Platform.Tests/{WindowsPlatformTests,CapFrameX1CaptureLocatorTests}.cs` (new),
`Linux.Tests/Platform/LinuxPlatformTests.cs` (new).

## 2026-12-16 - Linux's own sources for frames and sensors, written without a Linux machine

**Scope.** The Linux host registered an `UnavailableFrameSource` and a telemetry source that only
said it did not exist. Both ports now have a Linux implementation, so each platform has its own
path for the game's frames and for the hardware's readings behind the same two interfaces. The
ports and the shared side are the entry before this one.

**The condition this was written under.** The development machine is Windows without WSL. Nothing
here ran on a Linux kernel, against the real capture daemon or a real Vulkan layer. What the tests
show is that the code does what it was written to do against a daemon the tests play and against
file systems in memory; whether real kernels, drivers and the daemon behave as it assumes is not
shown by anything in this entry. The telemetry source was moreover written before the validation
the Linux plan (4) makes its condition; that validation is still what decides about its readings.

**Frames** (`CapFrameX.Service.Linux.Capture`):
- `FrameSource/LayerFrameSource.cs`: the port's semantics, as `PresentMonFrameSource` has them -
  nothing runs until the source is watched, the last user stops it, statistics from the shared
  `PresentActivityTracker`, unbounded channels to the subscribers, a subscription ends with its
  process. It talks to the layer side through `ILayerLink` only. A lost link ends the subscriptions
  and empties the list, and is tried again once per second while something watches.
- `Daemon/DaemonLayerLink.cs`: the link of phase L1, a client of the old `capframex-daemon` over
  its Unix socket (`DaemonSocketPath`: `$HOME/.config/capframex/capframex.sock`, where daemon and
  layer build it themselves). Phase L3 replaces this class and nothing else.
- `FrameSource/ProcFsProcessInspector.cs`: whether a process runs and where its executable is.
- **Found in what had been salvaged:** `LayerProtocolReader` compacted its buffer while a payload
  it had handed out still pointed into it; three frames in one read decoded as 2, 3, 3. Fixed, with
  a test that fails on the reader as it was.
- **A frame's time is its CPU start.** The layer stamps the present call (`CLOCK_MONOTONIC`,
  `timing.c`) and reports the distance to the present before; the mapper takes that distance off,
  so `FrameSample.TimeInSeconds` is what the contract says and what PresentMon reports. Passed on
  unchanged, a capture on Linux would have begun one frame earlier than on Windows. The mapper as
  salvaged rebased time onto the first frame, which the shared capture cannot compare with the
  moment a capture was asked for.
- **The old daemon is not fit for more than bring-up**, read from its C sources and listed in the
  Linux plan (3.1): it passes on only the first frame of each read, cuts names at 15 characters,
  serves 16 connections, and keeps an ignore list of its own.

**Sensors** (`CapFrameX.Service.Linux.Telemetry`, new project):
- `LinuxTelemetrySource` over one reader per kernel interface (processor load, clocks and
  temperatures; RAPL package power; graphics cards by kernel driver; memory; every other hwmon
  chip), each adding its sensors with the function that reads them. Every file access goes through
  `ILinuxFileSystem`; fixtures cannot be folders on disk, because names such as `intel-rapl:0` are
  no file names on Windows.
- Constructing reads nothing, discovery lists and reads names only, and a read touches exactly the
  files behind the requested ids, each once (`ReadPass`).
- **Names, types, units and ids are the Windows source's** where a reading has a counterpart, by a
  copy of `LhmSensorMapping`'s rules (`LinuxSensorRules`; the trees do not reference each other),
  so the shared report and the sensor statistics read a capture from Linux as one from Windows.
  `CaptureCompatibilityTests` hand the shared code what the Linux source offers.
- Ids name a device by where it sits - a PCI address, a package number - never by `hwmon3` or
  `card1`, which change between boots.
- **Privilege.** RAPL's energy counters are readable by root alone on current kernels. Where they
  cannot be read, CPU package power is not offered and `telemetry.lowlevel` says that the kernel
  keeps them to root and that the privileged helper does not exist yet.
- **NVIDIA on NVIDIA's own driver has no sensor** the kernel publishes, and NVML is not read: the
  card shows in the source's description and reader statuses with that reason, not in the
  catalogue.

**Shared code this needed.**
- `CaptureProcessList` asked an unavailable frame source once and never again while the list
  stayed demanded. PresentMon is there or not; what the Linux layers are reached through can start
  after the capture view was opened. The question is now asked again with every poll for as long
  as the demand lasts, and `IFrameSource.Availability` says that it may change.
- `WellKnownMetrics` called the memory metrics megabytes; both sources deliver gigabytes, as
  LibreHardwareMonitor's data sensors are. The comment was wrong, not the sources.

**How it was made.** Two subagents in worktrees of their own, one per source, while the shared
ports were written here. The frame source came back with a report; its diff was read in full for
the source and the daemon client, and its reading of the daemon's `recv` handling, client limit,
process names and present timing flag was checked in the C sources. The telemetry agent ended
before its report - the usage limit - with its work complete in its worktree: 140 tests green
there. Of its code the source, the abstractions, the naming rules, the RAPL reader, the NVIDIA
placeholder and the real file access were read, and the catalogue the AMD fixture expects; the
readers for the processor's hwmon drivers, the AMD and Intel graphics drivers, the generic hwmon
chips and memory were **not read line by line**, only run through their tests.

**Verification** (both entries of this day). No service was started.
- `dotnet test CapFrameX.Service.Windows\CapFrameX.Service.Windows.sln`: 1195 passed, 6 skipped
  (1129 before).
- `dotnet test CapFrameX.Service.Linux\CapFrameX.Service.Linux.sln`: 1162 passed (930 before).
  `CapFrameX.Service.Linux.Tests` went from 35 to 213.
- Both solutions build; the warnings are the ones from before (CA1416 for `PosixSecretFileWriter`
  in the Linux host, xUnit2000 and xUnit1031 in two older tests, the nullable warnings of the
  LibreHardwareMonitor port).
- The daemon client is tested against a daemon the tests play over a real Unix domain socket,
  which Windows has.

**Known gaps.**
- **Not run on Linux**, as said above: neither source, nor the Linux host with them wired in.
- **Neither host was started with the new wiring.** The Windows service needs administrator
  rights to start; the Linux host does not run on Windows (`PosixSecretFileWriter`). The
  registrations were built and read, not executed. A host that forgot a port would stop at
  start-up with its name.
- **`ISystemInfoProvider` is still missing**: a capture taken by this service names no processor,
  graphics card, memory or driver, on either platform.
- **`IPlatformLifecycle`** - single instance, tray, autostart - is not there; it comes with the
  installer and tray work. `IInstallation` describes an installation; nothing installs one yet.
- **Linux, not built:** NVML, the privileged helper, DRM fdinfo, `gpu_metrics`, hotkeys, the
  overlay, the service as the layers' own server (L3).
- **Proton games** are listed under names cut at 15 characters and with Wine's preloader as their
  executable, so the game catalogue and the rule "installed in a game library" do not work for
  them yet; `/proc/<pid>/cmdline` would name the game's executable.
- The game library folders the automatic target selection knows (`CaptureTargetResolver`) are the
  Windows stores'. Steam's folder matches on Linux too; Heroic, Lutris and Bottles are not listed.
- The frontend does not show the three new fields of `/api/app/paths`.

## 2026-12-16 - The Linux frame source for real: layer and daemon taken over, protocol 2, run on a Linux machine

**Scope.** The owner's instruction: Windows keeps PresentMon; on Linux the frame times come from
the global Vulkan layer and the daemon of the side project `capframex-linux/`, taken over and
improved where needed, and tested on the Linux test machine over ssh. That machine is what the
entry before this one did not have: Pop!_OS 24.04, kernel 7.2, COSMIC on Wayland, an RTX A2000
(driver 595) beside the UHD 770 of an i5-12600HX (Mesa 26.1), reached as `ssh linuxpc`.

**The side project as it was, measured first.** Built and run unchanged, with vkcube at about
2,470 FPS on the RTX A2000 and MangoHud logging in the same process:
- The layer did not build against the distribution's Vulkan headers (1.3.280): it names
  `VK_EXT_present_timing`, which they do not know. It built with a stand-in type.
- **A daemon that does not read stops the game.** With the daemon paused for 5 s (SIGSTOP) vkcube
  delivered one frame of 4,889.75 ms. The layer sends every frame with a blocking `send`, and one
  `malloc`, from inside `vkQueuePresentKHR`.
- The daemon did not end on SIGTERM: it logged "Shutting down..." and stayed, waiting for a thread
  that sat in a read. Its socket (mode 0666) and a shared memory file stayed behind.
- Frames lost on the way: 25 of 24,695 (0.1 %). The daemon takes one read as one message, which
  the previous entry called the reason not to keep it; on an idle machine it loses little.
- 54 lines of the layer in the game's stderr in 10 s, unasked.
- The frame times were right: mean 0.4049 ms, MangoHud 0.4052 ms.

Reading the sources added: one time stamp shared by all swap chains of a process, so two swap
chains distort each other's frame times; the device of a `vkCreateDevice` taken from "the first
instance"; fixed tables of 16 instances, 16 devices and 8 swap chains searched under locks, with
pointers into arrays that are shifted on removal; a reconnect that closes a socket another thread
still reads; a process name from `comm`, 15 characters; a daemon with 16 connections for layers and
clients together, one subscription per connection and blocking sends to its clients; a process
monitor on the kernel's netlink connector that announced "games" by path heuristics, beside the
layers that announced themselves.

**What was built** (`CapFrameX.Service.Linux/native/`, its README has build, test and install):
- `protocol/capframex_protocol.h`, version 2, the one definition. Two sockets in
  `~/.config/capframex`: layers speak datagrams (`SOCK_SEQPACKET`), clients a stream. A datagram
  is queued whole or not at all, which is what lets the layer send without waiting and without
  ever being left with half a message; every datagram is one message. Fixed-width fields in
  natural alignment, sizes in multiples of 8, the same for a 32-bit layer.
- `layer/` (`layer.c`, `link.c`): objects are found by their dispatch key, so a queue leads to its
  device and a physical device to its instance without tables; swap chains are a list, each with
  its own times and frame counter, and a swap chain created with an `oldSwapchain` continues that
  one's times. Per present: two clock readings, one lock, a few stores. No thread, no allocation
  and no output per frame. Frames are built only while the daemon asked for them, buffered up to
  63 or 10 ms, and sent with a non-blocking `send`; what the socket does not take is dropped and
  counted, and the next message says how many. The connection is made when a swap chain is
  created, a missing daemon is asked for once per second, the daemon's word is read every 50 ms -
  all from inside presents. A forked child drops the parent's socket; the socket is closed when
  the loader unloads the library; a socket that got one of the standard stream numbers is moved.
  The display timing paths were removed: `VK_GOOGLE_display_timing` was called without the
  application having enabled it and is offered by no driver of the test machine, and
  `VK_EXT_present_timing` was reported and never queried.
- `daemon/` (`main.c`, `server.c`, `process_info.c`): one thread, one epoll loop, nothing blocks.
  It accepts only the user's own processes (socket mode 0600 and `SO_PEERCRED`) and takes the
  process id from the kernel. Layers and clients without number limits that matter (512 and 32);
  a client subscribes to any number of processes; a layer is told to stream while at least one
  client subscribed to its process. What a client does not read is kept up to 8 MB, then the
  client is disconnected. Every length is checked and a peer that breaks the protocol is dropped.
  One daemon per directory through a lock file, so a socket left by a killed daemon is recognised
  as a leftover; SIGTERM ends it in order. A process is described from `/proc`: executable, the
  launcher chain (kept from the side project), and under Wine the Windows program from the command
  line - by name and, through `WINEPREFIX` and the prefix's drive links, as a real path. Gone: the
  netlink process monitor, the shared memory list, the daemon's own configuration and ignore list
  (the shared capture owns the ignore list).
- `tests/`: `protocol_layout` (the compiled layout against `protocol-layout.txt`), `process_info`
  (names, Wine programs, a prefix built in a temporary directory), `daemon_test.py` (18 tests that
  play layers and clients against the built daemon). `tools/cfx-frames.py` reads the daemon as the
  service does. `packaging/`: a systemd user unit and install/uninstall scripts for one user.
- Removed from `capframex-linux/`: `src/daemon`, `src/layer`, the CMake build and `scripts/`. The
  Avalonia GUI stays there, marked as unable to run; the Linux plan (2) removes it.

**Measured on the test machine with the new parts.**

| Run | Result |
|---|---|
| vkcube (Wayland), RTX A2000, MAILBOX, 10 s | 24,528 frames received, 24,528 presented, 0 missing, 0 out of order; mean 0.4081 ms (MangoHud 0.4074 ms over a longer stretch), same 22.7 ms spike in both |
| same, daemon paused 5 s | game unaffected (longest frame 24.0 ms; MangoHud 2,462 FPS); 13,773 received, 10,810 missing, 10,810 reported as dropped by the layer |
| same, no client | daemon received 0 frames |
| same, daemon started 3 s after the game | 24,623 of 24,623 |
| same, daemon restarted in the middle | 7,420 of 7,420 before, 7,439 of 7,439 after; the daemon ended with exit code 0 |
| UHD 770, MAILBOX | 60,121 of 60,121 at 7,506 FPS |
| UHD 770 and RTX A2000, FIFO | 479 of 479 and 480 of 480 at 59.7 FPS (MangoHud 59.7 and 59.2) |
| vkcube (X11), FIFO, both GPUs | 813 of 813 and 717 of 717 (MAILBOX is not offered to X11 clients on the NVIDIA GPU, with or without the layer) |
| vkmark, four scenes, up to 37,000 FPS | 191,669 of 191,669 |
| The Last Caretaker through Steam and Proton, layer installed for the user | 732 of 732 (and 696 of 696); `VoyageSteam-Win64-Shipping.exe`, path below `steamapps/common/Voyage`, engine `vkd3d`, launcher `Steam`; `comm` reads `GameThread` |
| frame rate without layer / idle layer / streaming layer, three rounds | 2,449 / 2,453 / 2,449 FPS, spread between rounds 0.5 % |
| cost while streaming 2,500 FPS | 95 `sendto` and 18 `recvfrom` per second in the game, 0.2 % of one core in the daemon |
| a daemon that turns the layer away (another protocol version) | one connection in 9 s |
| lines of the layer in the game's output | 0 |

Under AddressSanitizer and UndefinedBehaviorSanitizer: the daemon's 18 tests pass. The runs of
vkcube "with the sanitized layer" that stood here had loaded the installed layer instead; the
next entry says how that showed and has the runs that count. The protocol layout compiled for 32 bit is identical, and the layer builds for 32 bit.
The daemon's test passes 189,000 frames in 0.12 s without a loss and unchanged (SHA-256).

**The service's end** (`CapFrameX.Service.Linux.Capture`):
- `Protocol/`: the version-2 messages a client reads and writes. `LayerProtocol` holds every size
  and offset as a named field; `LayerProtocolLayoutTests` reads `native/tests/protocol-layout.txt`
  and fails for a moved field, a new field, a new client message or another version.
- `Daemon/DaemonLayerLink.cs`: one connection instead of one per process. Hello, welcome (a
  refusal names both versions), then processes, gone and frames as they come; requests are queued
  to one writer and sent after the welcome. It counts what the layer dropped and what the frame
  numbers say is missing, warns once per process, and drops a connection whose stream cannot be
  read on. Every statement about the old daemon's limits is gone with them.
- `Protocol/LayerFrameMapper.cs`: a frame's time is the end of the previous present, PresentMon's
  CPU start. The first version took its start; with vsync the two lie most of a frame apart
  (16.8 of 17.0 ms in vkcube), and a capture's first frame is decided by that time.
- `FrameSource/`: `LayerProcess` carries what the daemon knows (Wine, engine, launcher, GPU, swap
  chain size, present mode). `LayerFrameSource` names the graphics API from the engine
  (`vkd3d` -> `D3D12 (vkd3d)`, `DXVK`, else `Vulkan`), takes the game's own path under Wine, and
  reports CPU time and swap chain as deliverable whether or not a game runs
  (`ILayerLink.Metrics`): "the layer does not deliver the CPU time" was what the capability list
  said without a game.
- `Program.cs`: the client socket, `CAPFRAMEX_SOCKET_DIR` included.

**A start that failed on Linux** (shared code). The service ended its first start on the test
machine with `SQLite Error 14: 'unable to open database file'`: nothing creates the data
directory, `~/.local/share/capframex`, and SQLite creates a file but no folder.
`DatabaseMigrationService` now creates the folder of its database first. Two tests in
`DatabaseMigrationServiceTests`; without the change both fail with that error.

**How it was made.** The native parts and their tests by hand, each step run on the Linux machine
before the next. The C# link by a subagent against the finished protocol, from a brief that named
the header, the layout file and the daemon's Python tests as the reference; its result was read,
changed in the two points above (the frame's time, the metrics of every frame) and then run
against the real daemon, which the subagent could not do.

**Verification.**
- On the Linux machine, native: `ctest` 3 of 3 (protocol layout, process info, the daemon's 18
  tests, which also ran three times in a row and under the sanitizers); the runs of the table.
- On the Linux machine, the service as a self-contained `linux-x64` publish, driven through its
  API with the layer installed for the user and the daemon as systemd user service:
  - first start on a machine without a data directory: starts, migrates, answers;
  - vkcube, RTX A2000, MAILBOX: listed, taken as target, 8 s captured: 19,751 frames over
    8.024 s, mean 0.4063 ms (MangoHud in the same run 0.4050 ms over a longer stretch);
  - vkcube, UHD 770, FIFO: 471 frames in 7.986 s, mean 16.99 ms, 16.82 ms of it in the present
    call, sync interval 1 in the record;
  - The Last Caretaker: listed as `VoyageSteam-Win64-Shipping.exe`, `D3D12 (vkd3d)`, FIFO; 12 s
    captured: 461 frames in 11.973 s, 38.4 FPS;
  - no daemon: capture unavailable with the reason and the command that starts it; daemon started
    under the running service with two games on the two GPUs: both listed within 2 s; daemon
    restarted: list empty for a second, then back; games ended: list empty.
- On Windows: `dotnet test CapFrameX.Service.Linux\CapFrameX.Service.Linux.sln` 1275 passed
  (Linux.Tests 324, before 213); `dotnet test CapFrameX.Service.Windows\CapFrameX.Service.Windows.sln`
  1197 passed, 6 skipped. The subagent reported its Daemon, Protocol and frame source tests 25
  times in a row without a failure and the layout test failing for seven kinds of change; neither
  was repeated here.

**Known gaps.**
- **No display times.** `MsUntilDisplayed` and the display change interval do not exist on Linux;
  the record format writes zeros into their columns. Filling them means the layer enables
  `VK_EXT_present_timing` for the application (Linux plan 3.3).
- **A record from Linux has no GPU, processor, operating system or resolution**: no system
  information provider on Linux yet. The layer knows the GPU the game renders on and the swap
  chain's size, the daemon passes both on, and the shared contracts have no place for them. The
  record's present mode reads `Unknown`: its column knows PresentMon's modes, not Vulkan's.
- **The capture was driven through the API**, not from the Angular UI, and no record of it was
  opened on Windows.
- **32-bit games** (the layer builds for 32 bit, was not loaded into one, and no script installs
  it), **AMD hardware, other distributions, Flatpak, gamescope, anti-cheat**: not run.
- **Who starts the daemon** is the install script's systemd user unit; no package exists, and the
  service does not start it itself.
- **The present mode is per process**: the daemon describes the newest swap chain, so a frame of
  an older swap chain with another mode is named after the newest.
- **A layer the kernel cannot name** (`SO_PEERCRED` without a process id, as from a PID namespace
  the daemon cannot see into) is listed under the id the layer gave itself and described from the
  daemon's own `/proc`, which may be another process.
- **A client beyond the daemon's 32** is closed without a word; the link can only say that the
  daemon closed the connection.
- **The telemetry source of the entry before this one ran on a kernel for the first time** as a
  side effect: it listed 14 devices (46 CPU sensors with core types, the Intel GPU, memory, NVMe,
  fans, battery) and said why the NVIDIA card has none. No value was read or compared.
- The Avalonia GUI is still in `capframex-linux/`; the process catalogue knows Windows names only.
- On the test machine the layer stays installed for the user and the daemon enabled
  (`packaging/uninstall-user.sh` removes both); `cmake`, `libvulkan-dev` and `gcc-multilib` were
  added from the distribution.

## 2026-12-16 - Display times on Linux: VK_EXT_present_timing behind a switch, and what it showed

**Scope.** The owner asked whether the current drivers support `VK_EXT_present_timing` and how it
can be tested. Both GPUs of the test machine list it (UHD 770 with Mesa 26.1.6, RTX A2000 with
driver 595.104.02, revision 3 each; llvmpipe does not). The Linux plan had said NVIDIA does not:
that was an inference from "two devices list it" and was wrong; it is corrected there.

**What was built.** A switch in the layer, `CAPFRAMEX_LAYER_PRESENT_TIMING=1` per program, off by
default (`native/layer/present_timing.c` and `.h`; `layer.h` now holds what the two files share).
With it the layer
- adds `VK_KHR_get_surface_capabilities2` (and `VK_KHR_get_physical_device_properties2` below
  Vulkan 1.1) to the instance and `VK_EXT_present_timing`, `VK_KHR_present_id2` and
  `VK_KHR_calibrated_timestamps` with their two features to the device, each with a fallback to
  what the application asked for if the creation fails;
- asks the surface what it supports, creates the swap chain with the timing and present id flags,
  sizes the driver's result queue (128) and calibrates the swap chain's time domain against
  `CLOCK_MONOTONIC`, again every two seconds;
- adds a timing request and a present id to every present that becomes a frame - the
  application's own id where it numbers its presents - and holds the frame back until the driver
  reported it, at most a second, in order;
- never asks while 96 answers are outstanding, so that the driver always has a free slot;
- uses a device on which the application enabled the extension itself as it is, and leaves alone
  a swap chain the application created for timing of its own.
Without the switch none of it runs. It needs Vulkan headers 1.4.335 or later
(`-DCFX_VULKAN_INCLUDE_DIR=`); against the distribution's 1.3.280 it compiles to stubs, which is
what the repository's build does today. `CAPFRAMEX_LAYER_DEBUG` takes a file path now, because a
game started by Steam has no stderr to read.

On the service's side `LayerFrameMapper` derives the interval between display changes from the
display times of two frames of a swap chain (`DaemonLayerLink` keeps the last one per swap
chain); a frame that never reached the display has none.

**Results on the test machine** (vkcube, 60 Hz panel, COSMIC on Wayland; frames read with
`tools/cfx-frames.py`, which now prints display statistics):

| Run | Result |
|---|---|
| Wayland, UHD 770, vsync | surface: supported, stages 0x5 (queue operations end, first pixel out), one time domain (stage-local, 29 to 50 ns from `CLOCK_MONOTONIC`); 360 of 360 frames with a display time; between display changes 16.699 to 16.714 ms; present to display 42 ms in the mean |
| Wayland, RTX A2000, vsync | the same stages; 361 of 361; 16.699 to 16.713 ms; present to display 42 ms |
| Wayland, RTX A2000, uncapped (2,450 FPS) | every present asked and answered (14,592); 353 of 14,337 frames reached the display, 59 per second, 16.700 to 16.713 ms apart |
| Wayland, UHD 770, uncapped (7,840 FPS) | 229 of 46,821 frames with a display time: the driver answers slower than the game presents, so only 3,047 presents were asked |
| X11 (XWayland), UHD 770 | surface: not supported |
| X11 (XWayland), RTX A2000 | surface: supported, stage "queue operations end" only - no display time |
| frame rate with the switch on | 59.9 FPS with vsync; 2,447 to 2,451 and 7,840 FPS uncapped, as without it |
| switch off, same build | no extension added, no display time, no line of it in the debug log |
| service, end to end, vsync | `frames.untilDisplayed`, `frames.displayChange`, `frames.renderComplete` available; record of 477 frames with all three for every frame, display changes 16.699 to 33.413 ms (one refresh skipped), median 16.706 |
| The Last Caretaker (Proton, vkd3d-proton) | runs as before (0 missing); the game enables the extension on its device itself and creates its swap chains with present id and present wait, not for timing; its surface is X11 and offers no display stage; `PROTON_ENABLE_WAYLAND=1` left Wine's X11 driver loaded |

**Two things that went wrong on the way.**
- **Runs of the build tree had tested the installed layer.** Since the layer was installed for
  the user, `VK_LAYER_PATH` and `VK_INSTANCE_LAYERS` loaded the installed library: the loader
  finds a layer by its name and the installed manifest first. It showed when the new code did
  nothing at all. The sanitizer runs of the layer in the entry before this one were such runs -
  they had exercised a library without sanitizers - and were repeated, with the installed
  manifest put aside and the loaded library read from `/proc/<pid>/maps`: stream with and
  without vsync, daemon restart and daemon stall on the UHD 770, with the switch on and off,
  without a report. The test scripts now do both by themselves.
- **One uncapped run on the RTX A2000 delivered next to no frames.** The layer logged two
  presents the driver had refused for lack of a result slot, and it had repeated them as the
  application made them - which nothing says a driver allows after that error. The cause in the
  layer: a rule that reset its count of outstanding answers when none had come for two seconds,
  after which it asked beyond the driver's slots. The rule is gone. The failure did not return in
  ten runs, six of them before the change, so the explanation is likely and not proven.

**Verification.** Everything in the table ran on the test machine. On Windows:
`dotnet test CapFrameX.Service.Linux\CapFrameX.Service.Linux.sln` 1279 passed (Linux.Tests 328);
the Windows solution was not run again, nothing it builds changed since its 1197. Native: `ctest`
3 of 3 with the distribution's headers (stubs) and the daemon's 18 tests under the sanitizers with
the new headers.

**Known gaps.**
- **X11 windows have no display times, and Proton games are X11 windows here.** Nothing in the
  extension helps; a game under Wine's Wayland driver or under gamescope was not seen.
- **"First pixel out", not "visible".** Neither driver offers the later stage; the time is when
  the image left for the display.
- **No independent reference.** Nothing on the machine measures display times; plausibility and
  the refresh grid were checked, not correctness.
- **The headers.** The repository builds the switch as stubs. Vendoring the headers or fetching
  them in the build is undecided.
- **It changes the application's Vulkan objects.** What an anti-cheat or a game that inspects its
  own swap chain makes of that is not known; neither was run.
- **Frames wait for their display time**, in the mean 42 ms with vsync and up to a second: an
  overlay fed from them would lag by that.
- **A driver that refuses a present** makes the layer repeat it once and stop asking on that swap
  chain. Whether the repeat is allowed is not known; the layer is built so that it should not
  come to it.
- 32-bit, AMD, other compositors: not run.

## 2026-12-17 - Linux telemetry on a real machine: read intervals, NVML without waking the card, the Intel GPU's load

**Scope.** `CapFrameX.Service.Linux.Telemetry` had been written without a Linux machine
(entry of 2026-12-16). It was run on the test laptop - ThinkPad P16, Core i5-12600HX, UHD 770 on
i915, RTX A2000 on NVIDIA's driver 595.104.02, Pop!_OS 24.04, kernel 7.2.15 - measured, and
changed where the machine said so. New: read intervals for slow sensors, an NVML reader for
NVIDIA's own driver, the load of an Intel GPU, a battery reader, and a probe tool. Nothing in the
shared core or the Windows service changed.

**What the first run showed.** The source listed the machine correctly: 14 devices, 72 sensors,
the processor's cores and threads under the right names, ids from PCI addresses. Two things were
wrong with it:
- **A read of all sensors took 45 ms.** Per read, alone: a fan behind the embedded controller
  3.2 and 4.9 ms, the ACPI thermal zone 2.2 ms, a memory module's temperature (I2C) 1.3 ms, an
  NVMe drive's 0.13 to 0.5 ms with single reads of 22 ms, everything of the processor and of
  memory 0.007 to 0.08 ms. Later: a core's temperature 0.14 ms when that core sleeps - the read
  is an interrupt to the core - against 0.009 ms when it is awake.
- **The NVIDIA card had no sensors**, as written.

**Read intervals.** A sensor of slow hardware is read at most once per interval and repeats its
value in between: 1 s for the processor's temperatures and the battery, 2 s for board chips (EC,
ACPI, Super-I/O, network), 5 s for memory modules, 10 s for NVMe and 60 s for SATA drives
(`ReadIntervals`, `KeptTexts`, `ReadPass.Text(path, interval)`). The catalogue says so in
`MinInterval`, which nothing in the shared core reads yet. A read that failed is not repeated
before its interval either. Files are read through a bare handle instead of a stream and a
reader. A read of all 92 sensors now takes 2.0 ms.

**NVML** (`Readers/Gpu/Nvidia`, `NvidiaGpuDriver`). `libnvidia-ml.so.1` is loaded with the
dynamic loader and its functions are called through their addresses; a function a library lacks
costs that reading. What it does to a card the kernel has suspended was measured first, with a
script over the same library:

| What | Result |
|---|---|
| `nvmlInit_v2` on a sleeping card | wakes it, takes 2.0 s |
| any query on a sleeping card | wakes it, takes 2.0 to 2.8 s |
| polling temperature, power, load, clock, clock reasons, encoder, decoder, power limit | the card sleeps after about 20 s all the same; the next query wakes it - a cycle of 23 s |
| polling memory, or the list of processes | the card never sleeps |
| connected, no query | the card sleeps after 15 s and stays asleep |
| closing the connection while the card sleeps | wakes it |
| power after a wake | 749.773 W for about a second, then 10.7 W; `nvidia-smi` shows the same |
| the total energy counter | 47 W over 5 s where the power said 10.7 W: not used |
| PCIe throughput | 41 ms per query: not read |
| memory, first version of the query | counts the driver's 349 MiB reserve as used; the second version says 3 MiB, as `nvidia-smi` |

So the reader looks at the device's `power/runtime_status` before every read and does not call
the library while it says `suspended`, `suspending` or `resuming`; it connects with the first
read that finds the card awake; it asks the memory of a card that may sleep and is idle once a
minute; it reports no power and no load for 2 s after a wake and never a power beyond five
times the limit in force. A sleeping card is listed with the usual readings, which have no
value. Names are NvidiaGpu's ("GPU Core", "GPU Memory Controller", "GPU Video Engine", "GPU
Power", "GPU Memory Dedicated", "GPU Power Limit", "GPU Thermal Limit"; the two limits are a new
sensor type, `factor`).

**The Intel GPU's load** (`DrmClientSampler`). Neither i915 nor xe has a file for it. The load is
what the user's DRM clients used of each class of engines, from `/proc/<pid>/fdinfo`, over the
time that passed: "GPU Core", "GPU Computing", "GPU Media Engine". Finding the clients means
looking at every process's open files, so that is done every 5 s (11 ms) and only new files are
looked at; one file per client is read (13 on this desktop, 0.6 to 0.9 ms), twice a second.
i915's throttle reasons read "GPU Power Limit" and "GPU Thermal Limit".

**Battery** (`BatteryReader`): charge level, voltage, discharge and charge rate from
`/sys/class/power_supply`; the battery's hwmon chip is no longer listed beside it.

**Probe** (`tools/cfx-telemetry-probe`): `list`, `read`, `watch`, `cost` over the source alone.

**Verification on the machine.**

| Reading | Source | Reference |
|---|---|---|
| CPU load, one core pinned busy | 100.0 % on "Core #3 P Thread #2", 6.50 % total | 100.0 %, 6.58 % (`/proc/stat`, own script) |
| CPU package / cores / platform power, counters made readable for the run | 18.52 / 12.90 / 23.06 W | 18.56 / 12.94 / 23.17 W (counters read by root) |
| clock of a busy P-core | 3800 MHz | 3804 MHz (APERF/MPERF x TSC frequency) |
| clock of a busy E-core | 3100 MHz | 2234 MHz by the same arithmetic - not settled |
| CPU package temperature | 41 C | 42 C `sensors`, 41 C thermal zone |
| NVIDIA under vkcube: load / power / clock / memory | 93.7 % / 26.9 W / 1950 MHz / 35 MiB | 92-98 % / 24.8-27.2 W / 1946-1972 MHz / 35 MiB (`nvidia-smi`) |
| Intel GPU load, cube uncapped / vsync | 98.3 % / 4.7 % | 98.5 % / 4.7 % (fdinfo read by a script; not in RC6 99.9 % / 11.9 %) |

- **The card's sleep.** Discovery with the card asleep left it asleep. Sixty reads of every
  sensor in 15 s: every NVIDIA value empty, the card asleep afterwards. Cube for 10 s, then 200 s
  of reads four times a second: the card went to sleep 13 s after the cube ended and stayed
  asleep until the probe exited, which woke it. In one earlier run the card came up again 1 to
  2 s after it had gone to sleep, with the probe connected and not asking; a run without any
  NVML client did not show it, nor did the 200 s run. Not explained.
- **Through the service** (self-contained publish, API): 15 devices and 92 sensors, NVML named
  in the source line, the card asleep after listing; a lease on the sensors and the history
  returned the values above; the card slept 10 s after the game with the service still reading.
- **Tests:** `CapFrameX.Service.Linux.Tests` 384 passed (328 before): `NvidiaNvmlTests` with an
  NVML that answers from memory and counts its calls, `DrmClientLoadTests`, `BatteryReaderTests`,
  `ReadIntervalTests`, `IntelGpuLimitTests`. Eight mutations of the new code: seven failed a
  test; reading every file of a client instead of one did not, and the test now counts the
  reads. `CapFrameX.Service.Linux.sln`: 1335 passed. The Windows solution was not run; nothing
  it builds changed.

**Known gaps.**
- **A record has no sensor data.** A capture through the service wrote 31,609 frames and no
  sensor entry: `ICaptureSensorLog` of the shared core has no implementation in any host, on
  Windows either. Sensors reach the API and its history, not a record.
- **The cost criterion is not met.** With a lease the service used 1.2 to 2.0 % of one
  processor at four reads a second - 1.95 % for one cheap sensor, 1.95 % for all 92 - and
  0.25 % without one. The tick costs, not the sensors; the probe alone spends 1.6 ms of
  processor time per wake. The processors idled at 800 MHz while this was measured. Whether a
  game's frame times notice was not measured.
- **CPU package power needs root** on this machine as on every current kernel; the helper is
  not built, and the reason is what the service shows.
- **Not run on hardware:** AMD (processor, graphics, `gpu_metrics`), Intel Arc and xe's form of
  the engine times, a desktop NVIDIA card with fans, a Super-I/O chip, a discharging battery.
  The amdgpu reader does not look at a card's power state before it reads.
- **The Intel GPU's load leaves out other users' processes**, and a process that opens the card
  is counted up to 5 s late.
- NVML reports no hot spot and no memory temperature for this card; per-process GPU time is not
  read; memory modules and the USB-C ports' chips are listed under their drivers' names.
- On the test machine the `msr` module was loaded for the reference and could not be unloaded
  again ("in use"); it is gone with the next boot. The RAPL counters are root-only again.

## 2026-12-17 - Captures log their sensors: the capture sensor log of the shared core

**Scope.** A capture written by 2.0 carried no sensor data on either platform: the capture asked
an `ICaptureSensorLog` at the start and the end of a run and nothing implemented it (known gap of
the entries of 2026-12-08 and of this morning). It is implemented in the shared core, so both
hosts have it. `CapFrameX.Service.Application` and its tests changed; no host has code for it.

**Design.**
- **`CaptureSensorLog` is one more consumer of the `SensorHub`.** From the start of a capture to
  its stop it holds a lease on every sensor the user logs (`DemandKeys.Sensor`), so they are read
  at the user's polling interval whether or not a view is open, and a sensor the view shows and
  the capture logs is read once. It reads once at the start, because the hub's timer comes an
  interval later and a load or a power from an energy counter has its first value with the
  second read.
- **It keeps the reads itself.** The hub's history ends ten minutes back and is timed on the
  wall clock. The hub now hands every read to listeners (`AddReadListener`, `SensorReadings`)
  with the value of `TimeProvider.GetTimestamp` taken when the source answered - the clock the
  capture cuts its frames by.
- **Time is the run's.** `CaptureWindow.Cut` reports when the run's first frame started
  (`FirstFrameSeconds`); the log is stopped with that and the run's length
  (`CaptureSensorWindow`) and returns the reads taken between the first and the last frame,
  counted from the first. 1.x counted from the start of its sensor logging and kept a read from
  after the stop. `MeasureTime` and `BetweenMeasureTime` are 1.x's, the first interval being the
  time since the first frame, so chaining the runs of an aggregated record adds up as before.
- **The record is 1.x's** (`CaptureSensorData`, pure): a sensor under its id with its name, its
  type as LibreHardwareMonitor spells it (`Load`, `SmallData`; 1.9.x picks a capture's GPU load
  by `Type == "Load"`, the catalogue has the types in lower case) and 1.x's hardware-independent
  identifier (`{hardware name}/{type}/{sensor name}`); a read without a value is NaN, a sensor
  without any is left out; times and values to four places.
- **Of several GPUs the one with the highest mean load comes first.** 1.x and the report take a
  capture's GPU load, clock, temperature and power from the first sensor of that name, and a
  notebook has "GPU Core" twice; the catalogue lists the integrated GPU first.
- **Getting ready.** The hub's first answer waits for the hardware to be found - 1.5 s with the
  Windows source on the development PC, unelevated. The capture therefore tells the log when it
  arms (`PrepareAsync`: the catalogue, no value read), and when sensor logging is switched on
  beside a presenting game. A log whose values still begin late says so in the capture log
  ("Sensor values begin 3.0 s into the capture."), as it says why a capture has none.
- **Stopped for every start.** The capture used to stop the log only while "log sensors" was
  still on, so switching it off during a capture would have left the sensors being read for
  good. The setting at the start decides now; the log is stopped whatever became of the capture
  (no run, a failure, the service's shutdown), and it is started off the thread that holds the
  lock the frames are read under.
- **Hardware names.** A capture of 2.0 has no system information yet, so the record's sensor
  statistics named hardware by its id ("intelcpu/0"). They take the name from the sensors'
  identifier where the record does not name the hardware (`CaptureSensorStatistics`), which also
  names a second GPU and a drive in 1.x's records.
- The architecture plan's demand table had an armed capture lease its sensors. It prepares
  them and leases them while it captures: a game that presents is no reason to read hardware.

**A defect found before the first run.** `CaptureSensorLogResult.None` was written as
`new(null)`, which the compiler binds to the record's copy constructor; it warned (CS8625), and
at run time the first capture without a run would have thrown. Written as `new(Data: null)`.

**Verification.**
- `CapFrameX.Service.Shared.Tests` 297 passed (251 before): `CaptureSensorDataTests` (the time
  line, 1.x's form, its own accessors and a round trip through the record format, the GPUs'
  order), `CaptureSensorLogTests` (the real hub on a counting source and a fake clock: what is
  read and when, a capture of twelve minutes, the leases after a stop), `CaptureSensorLoggingTests`
  (the capture's calls, and a capture with the real log), two tests of the hub's listeners.
  `CapFrameX.Service.Api.Tests` 218 (217): a capture through the API as a host composes it, into
  the record file, the index and `/api/records/{id}/sensors`.
- 28 changes to the new code, one at a time (the window's ends, the first interval, the type's
  spelling, the GPUs' order, the leases after a stop, the read at the start, the stop while the
  setting is off, the window's start, ...): each failed at least one test.
- `CapFrameX.Service.Linux.sln` 1382 passed, `CapFrameX.Service.Windows.sln` 1244 passed and 6
  skipped, as before.
- Two new tests failed now and then at first. The fake clock ran ahead of the log's first read,
  which was still under way on another thread, and the hub skips a tick while a read runs: a
  property of the tests, not of the log. They wait for the start to be through
  (`CaptureSensorLog.IsRecording`); six runs of both projects passed.
- **On the Linux machine** (self-contained publish, vkcube, 12 s captures, `cfx-capture-sensors.sh`):

  | What | Result |
  |---|---|
  | the record's sensors | the 12 logged by default (6 with the NVIDIA card asleep), 48 or 49 reads at 0.25 s (0.21 to 0.26), the first 0.01 to 0.04 s after the first frame, the last at 11.75 or 11.99 s of 12.0 |
  | the time line | a processor kept busy from 5.0 to 9.0 s after the start request: "CPU Max" reads 96 to 100 % from the read at 5.25 s to the read at 9.00 s and 8 to 19 % at the read before, in three captures |
  | cube on the NVIDIA card | the card first of the GPUs in the record: load 94.6 % (91 to 97), 26.7 W, 1955 MHz, 49 C, 0.034 GB; Intel GPU 4.4 % behind it |
  | cube on the Intel GPU, the card asleep at the start | asleep through the capture and after it; no sensor of the card in the record |
  | before and after a capture | no read while the game presents and the capture is armed; none from 5 s after the processing |
  | `/api/records/{id}/sensors` | "12th Gen Intel Core i5-12600HX", "NVIDIA RTX A2000 8GB Laptop GPU", "Intel UHD Graphics 770" with minimum, average, maximum |

  The card woke 0.4 s after the cube was started on the Intel GPU, before the capture armed, and
  12 s after a capture when the script's own time limit ended the cube: a Vulkan program's start
  and end wake the card whichever GPU it renders on (cube without any service: awake from 0.5 to
  22 s, asleep for the 127 s after, awake again at its end).
- **What it costs** (`cfx-capture-cost.sh`; the service warm after two captures, the cube at
  60 FPS on the Intel GPU, the NVIDIA card asleep, windows of 30 s, processor time of the service
  in % of one processor):

  | Round | armed | capturing with sensors | armed | capturing without |
  |---|---|---|---|---|
  | 1 | 2.00 | 4.07 | 1.17 | 1.07 |
  | 2 | 1.00 | 2.07 | 1.07 | 1.07 |
  | 3 | 0.97 | 1.90 | 0.97 | 0.97 |

  Capturing costs what being armed costs; logging the sensors adds about 1 % of one processor
  (the first round is still warming up). That is the hub's tick, as measured this morning
  without frames (1.2 to 2.0 %). A service that was just started spends 5 to 10 % of a processor
  in its first capture, which later captures do not show; the just-in-time compiler is the
  likely reason and was not measured. The records of the rounds alternate as set: 6
  sensors x 136 reads over 34 s, then no sensor data.
- **The Windows source**, without elevation and without a capture (a throwaway program over
  `LhmTelemetrySource`, the hub and the log on the development PC): hardware found in 1.5 s, the
  start 7 ms, 20 reads in 5 s, the first 6 ms after the start; "CPU Total", "CPU Max" and "CPU
  Package" under `/intelcpu/0/...` with the types `Load` and `Power`, which 1.x's accessors read.
  Three of the six sensors logged by default gave nothing without PawnIO, and the power read 0.

**Known gaps.**
- **The cost criterion of the validation plan stays unmet**: about 1 % of one processor for the
  sensors of a capture, against the plan's 0.5 %. Whether a game's frame times notice was not
  measured.
- **No capture with sensors was run on Windows.** The service runs elevated only; the shared
  code is the same and the Windows source was run with it as above, but a capture of a game
  through the elevated service with PawnIO is still to be looked at, the time of the hardware
  detection there included.
- **CPU package power is still missing on Linux** (root-only counters, no helper), so a Linux
  record has no "CPU Package" power and FPS per watt has nothing to divide by on the CPU side.
- **A record still has no system information** (processor, GPU, memory, driver, resolution): the
  port for it does not exist. The sensor statistics name hardware from the sensors; the record's
  own fields stay empty.
- Which sensors are logged is asked at the start of a capture; a change during it applies to
  the next one. `MinInterval` is still read by nothing: a drive's temperature is stored at every
  read although it changes every 10 s.
- A sensor of a slow source repeats its value between its own reads, and a load describes the
  interval before its read, so the first read of a run mostly describes the quarter second
  before it.

## 2026-12-17 - NVAPI beside NVML: the hot spot, the voltage, the bus load and the voltage limit on Linux (track "NVAPI")

**Scope.** The NVIDIA reader of the Linux telemetry source had NVML alone and so no hot spot, core
voltage, voltage limit, bus load, fan speed in revolutions or power topology, which the Windows
reader takes from NVAPI. NVIDIA's driver for Linux installs NVAPI as `libnvidia-api.so.1`. The
reader now uses it beside NVML, as the Linux service plan's 4.1 specified; one of two tracks
handed over that afternoon (plan 5.2). Touched: `CapFrameX.Service.Linux.Telemetry/Readers/Gpu/Nvidia/*`
(new: `INvapiLibrary`, `NativeNvapi`, `AbsentNvapiLoader`), `Readers/Gpu/NvidiaGpuDriver.cs`, the
source's internal constructor, one constant in `TelemetryReaderStatus.cs`; tests `FakeNvapi`,
`NvidiaNvapiTests`, one method in `LinuxMachine`. Nothing of the helper's track.

**Measured first, on the test laptop** (RTX A2000 Laptop, driver 595.104.02; validation plan 6a):
each NVAPI function the reader uses, asked alone four times a second for a minute while the card
was idle and awake, kept it awake - the thermal sensors, the voltage, the performance status, the
usages, the power topology, `GetBusId`, and the coolers while answering "not supported" every time.
Connected and not asked, the card slept 21.1 s after the connection. `NvAPI_Initialize` takes 2 ms
on an awake card and 2.04 to 2.29 s on a sleeping one, which it wakes; `NvAPI_Unload` of a sleeping
card took 2083 ms and woke it; the end of a connected process woke a sleeping card in all three
runs; loading the library and looking up every interface without connecting left it asleep. So the
rule became one for every call, not one per call.

**Design.**
- **NVML stays the source of everything both report**; NVAPI adds, under the Windows reader's
  names and numbers, "GPU Hot Spot" (`temperature/1`, thermal sensor 1, `gpu.temp.hotspot`), "GPU
  Bus" (`load/4`), "GPU Power" and "GPU Board Power" (`load/5`, `load/6`, % of the design power),
  "GPU Voltage" (`voltage/0`), each fan's speed (`fan/n`: "GPU Fan", or "GPU Fan 1", "GPU Fan 2"),
  "GPU Voltage Limit" (`factor/2`). None is logged by default.
- **Asked only while the card works.** On a card the kernel may suspend, NVAPI is asked while
  NVML's core load is above zero and for 5 s after, never while the card sleeps or settles; a card
  that never sleeps is asked whenever its sensors are. NVAPI is connected, and its interfaces are
  looked up, by the first read that may ask it or by a discovery that finds the card awake; loading
  the library looks up only `nvapi_QueryInterface`.
- **What a card has is asked once**, with the Windows reader's structure versions; an interface
  that answers anything but success costs its sensors, and a status of the new reader name
  `gpu.nvapi` says which and why. It is apart from `gpu` so that the source line never lists a card
  whose NVML sensors work among those without sensors. A card that has slept since the start is
  listed with the usual four readings until a discovery finds it awake.
- The card's GPU is found by its PCI bus, asked once per connection. A lost connection ("not
  initialized", "no NVIDIA device", an invalid or invalidated handle) is unloaded and made anew by
  the next read. The source's end unloads only while a card is awake.
- No hot spot for the GeForce RTX 50 series, told by its name as the Windows reader tells it: its
  sensor 1 is the core. No memory junction at all: on this card nothing showed which of its nine
  thermal sensors it is (`nvidia-smi`: "N/A"), and the Windows rule for its generation names a
  sensor the card does not have.
- Status texts come from a table in managed code; `NvAPI_GetErrorMessage` would be one more call
  into the driver. Only functions that read are bound.

**Verification.**
- `CapFrameX.Service.Linux.sln`: 1425 passed (1382 before). `NvidiaNvapiTests` 43, with a
  `FakeNvapi` that answers from memory, counts its calls and hands out new handles with every
  connection. 21 changes to the rules, one at a time: 19 failed a test, two of them only after a
  test of a connection lost during the first questions was added and the fake's handles changed
  with each connection; two are equivalent (asking a settling card, which the work rule already
  excludes; offering coolers that answered "not supported", whose count is then 0).
- On the test laptop (`~/cfx/track-a/cfx-nvapi-verify.sh`, self-contained publishes of the probe
  and the service, a uprobe on `nvapi_QueryInterface` in a tracing instance of its own, removed
  after each run, every run under the machine's lock):

  | What | Seen |
  |---|---|
  | the probe under the cube, `cfx-nvapi-watch.py` beside it | hot spot 60.3 / 60.7 C against 60.1 to 61.1 C, voltage 1.081 against 1.0813 V, bus 40 to 42 against 40 to 41 %, voltage limit 1 against status 0x4; NVML's core 48 to 52 C, 91 to 98 %, 26.5 to 27.1 W |
  | NVAPI after the cube | values until 5 s after the load; the card asleep 21 s after the cube ended and until the probe ended |
  | a capture of 10 s with the four selected for logging | the record carries GPU Hot Spot 70.5 C (69.8 to 71.2, reference 71.1 to 71.4), GPU Voltage 1.081 V, GPU Bus 40.8 %, GPU Voltage Limit 1, beside NVML's 60.8 C, 93.0 %, 29.1 W |
  | the service, a lease on all 17 NVIDIA sensors, the cube for 12 s, then nothing | the card asleep 16 s after the cube and for the 194 s until the service stopped; the stop woke it |
  | the probe reading every NVIDIA sensor, card asleep / awake and idle at the start | 240 reads without a value, the card asleep for the 60 s / NVAPI asked at the discovery only, the card asleep 21 s later |
  | `nvapi_QueryInterface` | 11 calls in each of the four runs with a connection, all with the card `active`; none with the card asleep throughout |
  | the probe with `libnvidia-api.so.1` hidden (a private mount namespace) | 92 sensors and the source line equal to the probe of the commit before; one status line more, naming the missing library |

- The settings file the capture run changed was restored afterwards; the record and its database
  entry stayed in the machine's capture folder.

**Known gaps.**
- **A capture's NVIDIA readings began about 2 s late.** Nothing reads the card before a capture,
  so the first read took it for just woken: NVML gave load and power no value for 2 s (9 of 40
  reads in the capture above) and NVAPI waited for that load. Closed the same evening (next entry).
- **Not run on a card that has fans or a power topology**: the fans in revolutions, the tachometer
  and the power shares are tested only against the fake. Neither two NVIDIA cards in one machine
  (connecting lists both; whether that wakes the other card is unknown) nor the RTX 50 rule was run.
- **The memory junction** is not offered; its sensor on this and on current cards is open.
- Since which driver version the library is installed was not looked up (the README of 550.54.14
  lists it).
- The service's end wakes a sleeping card once, as it did with NVML alone.

## 2026-12-17 - A capture's first two seconds: when an NVIDIA card woke, from the kernel (track "NVAPI")

**Scope.** The gap the previous entry left: a capture's NVIDIA readings began about 2 s late,
because the reader took a card it first found awake for one that had just woken. Touched:
`Readers/Gpu/Nvidia/NvidiaCard.cs`, `NvidiaNvmlTests`, `NvidiaNvapiTests`.

**Design.** The settling of 2 s after a wake stays - the power read 749.773 W and the load 4 % in a
card's first second awake - but when the card woke is taken from the kernel.
`power/runtime_suspended_time` counts a device's time suspended in milliseconds and stops when a
resume begins; reading it leaves a sleeping card asleep (both measured, validation plan 6a). Every
look at the card keeps the count. At the first look that finds the card awake, the time since the
previous look, less the time suspended in between and 2 s for the resume (1.70 to 1.76 s measured),
is how long it has been up, and the settling counts from then. A card that slept and woke between
two looks that both found it awake settles again; before, such a card did not settle at all.
Without the count, or at the very first look, the card settles from the read that finds it awake,
as before. A card that woke more than once since the previous look is taken to have been up longer
than it was.

**Verification.**
- `CapFrameX.Service.Linux.sln`: 1430 passed (1425 before). Five changes to the rule, one at a
  time (the count unused, no allowance for the resume, the time suspended not subtracted, a sleep
  between two awake looks not seen, every look taken for a wake): each failed a test.
- On the test laptop (`~/cfx/track-a/cfx-nvapi-verify.sh`): a capture of 10 s with the card awake
  for 7 s at its start, nothing read before it - all 40 reads of every NVIDIA sensor in the record
  (before: 31 of 40 for load, power and the NVAPI sensors), hot spot 62.1 C, voltage 1.081 V, bus
  41.2 %, load 93.3 %, 27.4 W. The probe reading four times a second through a wake by the cube:
  load, power and the NVAPI values first 2.25 s after the first read that found the card awake,
  as before.

**Known gaps.**
- A capture that starts within about 4 s of the card's second wake since the reader last looked
  at it is taken to have been up longer than it was and may get a first second's values. Closed
  later that evening (next entry).
- AMD cards in a hybrid laptop are still not looked at for any of this (validation plan 6a).

## 2026-12-17 - Two wakes between two reads: NVML's load samples tell the last one (track "NVAPI")

**Scope.** The gap the previous entry left: the kernel's count of a card's time suspended cannot
tell two wakes since the reader's last look from one, so a read soon after a second wake took the
card for up long before. Touched: `INvmlLibrary` / `NativeNvml` (`nvmlDeviceGetSamples`),
`NvidiaCard`, `ReadPass` (one method, `UtcNow`), `FakeNvml`, `NvidiaNvmlTests`.

**Measured first** (validation plan 6a): the kernel has no time of the last runtime wake - the
card's wakeup statistics are disabled, the root port's stay at 0. NVML's load samples have it: one
every 200 ms while the card is up, the first 0.06 s after "active", none while it sleeps, and the
earlier wake's kept beside the new ones, times in microseconds since the Unix epoch.

**Design.** At the first look that finds a card that may sleep awake, NVML is asked once for the
times of its load samples. The last run without a gap of more than a second began when the card
came up last; a run that ended more than a second ago tells nothing. The shorter of that time and
the kernel count's counts; with neither, the card settles from the read. The samples cost one call
per wake of a card that may sleep; a card that never sleeps is not asked.

**Verification.**
- `CapFrameX.Service.Linux.sln`: 1434 passed (1430 before). Eleven changes to the rule of when a
  card woke, one at a time, each failed a test (the six new ones: the samples not asked, no gap
  seen, stale samples trusted, the longer time taken, the samples over the count, the samples asked
  with every read).
- On the test laptop (`~/cfx/track-a/cfx-double-wake.sh`): the probe read once with the card
  asleep and once 40 s later; in between the card woke, slept and woke again, "active" about 1 s
  before the second read. This build: no power and no load at the second read. The build before:
  12.223 W and 0 % (4.2 W idle). A capture of 10 s with the card up for 7 s at its start: all 40
  reads of every NVIDIA sensor, as with the count alone. Read four times a second through a wake:
  load, power and NVAPI first 2.25 s after the first awake read, as before.

**Known gaps.**
- Without NVML's samples (a driver that has none, samples that stopped) the count alone decides,
  with its overestimate after several wakes.
- AMD cards in a hybrid laptop are still not looked at for any of this.

## 2026-12-17 - The telemetry helper, stage 1: RAPL power and the Intel GPU's PMU through perf (track B)

**Scope.** The privileged helper of the Linux service plan, section 5.1, stage 1: a C program
that reads what the kernel keeps from an ordinary user - the RAPL energy counters and the Intel
GPU's engine counters - as perf events with `CAP_PERFMON` alone, its systemd units and scripts,
and the service's side of it. On the test laptop (Core i5-12600HX, UHD 770 on i915, RTX A2000,
Pop!_OS 24.04, kernel 7.2.15, systemd 255) a Linux record now has "CPU Package" power. Nothing in
the shared core or the Windows service changed; `Readers/Gpu/Nvidia` and `NvidiaGpuDriver`
(track A) were not touched.

**Design.**
- **`native/helper`** (`capframex-telemetry-helper`, C11, libc alone): one epoll loop. The
  catalogue comes from sysfs alone - the events of perf's `power` PMU, the `-busy`,
  `actual-frequency` and `rc6-residency` events of an `i915` PMU, the engine ticks and C6 of an
  `xe` PMU (from the documentation; no xe machine) - and nothing is opened before a client
  subscribes; a subscription's counters are closed with it. Each connection's subscription has a
  timer on a grid of `CLOCK_MONOTONIC` at the interval asked for, never under 100 ms; the first
  message is pending, then every value is the average between two grid points, an integer in its
  kind's unit (0.01 W, 0.1 %, MHz). At most four clients, only of the uid the instance serves
  (`SO_PEERCRED` beside the socket's 0600), any protocol violation ends the connection, a client
  that does not read loses messages instead of holding the helper up, 10 s after the last client
  the process leaves. Its own seccomp filter refuses opens for writing, `ioctl` and positional
  writes (`filter.c`). The test build `cfx-helper-test` adds sysfs and counters from files; the
  installed program has no such option.
- **Protocol 1** (`capframex_helper_protocol.h`): HELLO -> CATALOG (in parts of 64, with version,
  acceptance and access bits), SUBSCRIBE (interval, ids) -> VALUES (time, interval covered,
  sequence, a reading with status per id), UNSUBSCRIBE; little-endian, sizes multiples of 8,
  `tests/helper-protocol-layout.txt` checked by CTest and by `HelperProtocolLayoutTests`.
- **Units** (`capframex-telemetry-helper@.socket` / `.service`, instance = uid):
  `ListenSequentialPacket=/run/capframex-telemetry-helper/%i/helper.sock`, `SocketUser=%i`, 0600;
  `DynamicUser=yes`, `CAP_PERFMON` as ambient and bounding set, `NoNewPrivileges`, `ProtectSystem=
  strict`, `ProtectHome`, `PrivateTmp`, `PrivateDevices`, `PrivateNetwork`, `RestrictAddressFamilies=
  AF_UNIX`, the kernel protections, `SystemCallFilter=@system-service perf_event_open` minus
  `@privileged @resources pwrite* ioctl`. `install-helper.sh` / `uninstall-helper.sh` (root).
- **Service side** (`Telemetry/Helper`): `ILinuxTelemetryHelper` with `HelperClient` over the
  socket and `AbsentTelemetryHelper` for file systems in memory. Discovery asks sysfs
  (`PerfEventSources`) and whether the socket exists, never the helper. A read connects, subscribes
  what is asked, and hands out the time-weighted mean of the messages since the previous read; the
  interval follows the reads, unread values leave after 1 s or twice the read spacing, and so does
  the connection. Failures wait 10 s; a closed connection is retried at once, the second time
  counts as a failure. `RaplReader` takes powercap where it may, the helper otherwise, under the
  same ids; `IntelGpuDriver` takes the loads from the PMU (`HelperEngineLoads`, engines of a class
  at their mean, the busiest class is "GPU Core") and the DRM clients where there is no helper or
  it stopped answering, and gives the integrated GPU "GPU Power" from `energy-gpu`.
  `LowLevelAvailability` follows the helper's state; the description ends in ", telemetry helper".

**Verification.**
- **Tests:** the Linux solution 1444 (62 new: protocol layout, client against a helper in memory,
  readers against a fake helper - every fallback and reason), all passing; CTest 6 of 6 on the
  laptop (`helper_test.py`: 13 cases against `cfx-helper-test`). Each rule changed once in a copy,
  each time a test failed: 18 of the helper, 22 of the service's side.
- **On the laptop** (`~/cfx/track-b`: `cfx-helper-rapl-compare.py`, `cfx-helper-gpu.sh`,
  `cfx-helper-gpu-why.sh`, `cfx-helper-gpu-other.sh`, `cfx-helper-lifetime.sh`,
  `cfx-helper-lease.sh`, `cfx-helper-cost.sh`, `cfx-helper-checks.sh`):

  | What | Result |
  |---|---|
  | the process | dynamic user uid 63769, `CapEff` 0x4000000000 (`CAP_PERFMON`), `NoNewPrivs` 1, seccomp 2; `ldd`: libc only |
  | package power against root's powercap, same 33 s | idle 4.023 / 4.023 W, four processors busy 30.014 / 30.014 W, cores 22.066 / 22.065 W, platform 51.263 / 51.264 W |
  | Intel GPU load, cube uncapped | PMU 99.94 %, DRM clients 98.94 %; "GPU Power" 4.68 W |
  | Intel GPU load, cube with vsync | PMU 9.72 %, DRM clients 5.01 % - see the gaps |
  | another user's cube (root, Intel ICD only) | the user's DRM clients 1.51 %, every user's 98.52 %, the PMU 99.76 % |
  | 10 ms subscription | answered every 100.0 ms on grid points, the first message pending |
  | another user | `sudo -u nobody`: `EACCES` |
  | lifetime | no process after the service's start or while armed; started 0.04 s into a capture; gone 10.0 s after its last client, 15.9 s after a lease was released |
  | helper killed under reads | two reads without a value, then a new helper |
  | cost | the helper 0.022 to 0.027 % of one processor while alive; the service armed 1.1 to 1.5 %, capturing with sensors 2.2 % (3.5 % first round), without 1.1 to 1.3 % |
  | a capture's record | "CPU Package" power in 46 of 48 reads, mean 12.7 W; GPU load from the PMU |
  | NVIDIA card | suspended through 30 s of the helper reading all values every 250 ms |

**Known gaps.**
- **The GPU load under vsync differs by 4.7 points** from the DRM clients' (plan 5.1 asked for
  2): the PMU's engine busy time is about twice the contexts' run time at 60 FPS, the same at
  full load. Both were checked against independent readings (raw PMU 9.31 %, root's clients
  5.09 %); which corresponds to Windows' GPU load is open. The helper's is kept.
- **"None 15 s after the last lease"** is 15.9 s: the hub's 5 s grace and the helper's 10 s leave
  no room; about 11 s after the last read.
- `xe` and AMD processors (whose RAPL PMU has `energy-pkg` and, on newer kernels, a `power_core`
  PMU the helper does not read) ran on no machine; nor did a kernel with `perf_event_paranoid` 3
  or 4 (Debian's and Ubuntu's patches), where `CAP_PERFMON` may not suffice, or Secure Boot's
  lockdown.
- The helper's stage is in its catalogue and the description, not in the `telemetry.lowlevel`
  capability.

## 2026-12-17 - The telemetry helper, stage 2: Intel's registers, read-only, once a second (track B)

**Scope.** Stage 2 of plan 5.1 on the program of stage 1: a second unit that reads a fixed table
of an Intel processor's model-specific registers and the kernel's ring clock file, and the
processor's new sensors on the service's side - "CPU Core" voltage, each core's VID, "Bus Speed",
"Uncore Ring Clock" and the eleven performance limit reasons, named as `IntelCpu` and
`IntelPerfLimitReasons` name them on Windows. AMD (stage 3) and `/dev/mem` (stage 4) are not part
of it.

**Design.**
- **`--lowlevel`** (`helper/registers.c`): the catalogue from CPUID (vendor, family, model) and
  sysfs (online CPUs, their package and core); per package `core-voltage`, `bus-clock`,
  `uncore-clock` and, on the models the Windows reader lists, the `limit-*` status bits; per core
  `core-vid`. A value is decoded in the helper, never handed out as a register; a VID of 0 is no
  value. Registers are read through `/dev/cpu/N/msr` opened `O_RDONLY` when a value of that CPU is
  subscribed, at most once a second (the catalogue's interval, which the helper grants), each
  register once per sample however many values decode it. The bus clock is the time stamp
  counter's rate (`rdtsc` over the sample) over the ratio in 0xCE. The filter of stage 1 already
  refuses an open for writing and the WRMSR ioctl; this file has no write call.
- **Unit** `capframex-telemetry-helper-lowlevel@.socket` / `.service`: `CAP_SYS_RAWIO` (the msr
  driver) and `CAP_DAC_READ_SEARCH` (the device and the file are root's 0600/0400),
  `DeviceAllow=char-cpu/msr r`, `DevicePolicy=closed`; `install-helper.sh --lowlevel` adds it and
  `modules-load.d` for `msr`.
- **Service side.** `IntelRegisterReader` lists the sensors from the family and model of
  `/proc/cpuinfo` (`CpuIdentity` reads them now) and the uncore driver's directory, asks nothing,
  and reads through a second `HelperClient` on `lowlevel.sock`. Voltage and factor indices are the
  Windows ones; "Bus Speed" and "Uncore Ring Clock" take n + 1 and n + 2, because "CPU Max" already
  holds clock 0 here. `MinInterval` 1 s. The client keeps a value for three of the intervals the
  helper grants, not only of those it asked for.

**Verification.**
- Linux solution 1459 tests (15 new), CTest with 18 helper cases (5 new for the registers against
  made-up ones), every rule of the table (7) and of the reader and client (9) changed once with a
  failing test. A lesson of the mutation runs: putting the original back with `mv` kept the old
  time stamp, and MSBuild then took the mutated build for current; only a build without
  increments showed the true state.
- On the laptop (`cfx-helper-regs-compare.py`, `cfx-helper-regs-bracket.py`, `cfx-64f-scan.py`,
  `cfx-helper-strace.sh`, `cfx-helper-lowlevel-service.sh`): the process with `CapEff` 0x20004,
  `NoNewPrivs`, seccomp; 26 values; limit reasons equal to root's reading 2310 of 2310 times (all
  0 - no load set a status bit); ring clock equal 180 of 180 under load; VIDs within the
  milliseconds' movement root's own two reads show (at most 11 mV outside root's two reads under
  load, root's two reads up to 31 mV apart); bus clock 100 MHz (2803.2 MHz / 28); `strace`: only
  read-only opens, only the client socket and the journal written to, one read per register and
  second; through the probe the 26 sensors with their values; 0.04 % of one processor; the NVIDIA
  card asleep throughout.

**Known gaps.**
- **"Equal to the registers read by root at the same time"** holds for the limit reasons and the
  ring clock under load, not for the VIDs, which change faster than two reads can be taken - by
  root or by the helper.
- No set limit-reason bit was seen on the machine; their decoding is covered by the tests.
- Secure Boot's lockdown (reads should pass, `msr_read` has no lockdown check) and processors
  outside the test laptop's Alder Lake-HX ran on no machine; Intel's server parts and AMD get no
  register values.

## 2026-12-17 - NVAPI and the telemetry helper joined

**Scope.** The two tracks of the Linux service plan's 5.2 - NVAPI beside NVML, and the telemetry
helper's stages 1 and 2 - were merged into `release/2.0.0` and run together for the first time.
Until then each had only run without the other.

**Joining.** Three files conflicted, as expected. Both tracks had added a parameter to the
telemetry source's internal constructor; it takes the NVAPI loader and the two helpers now, in
that order, and the tests that name their arguments needed no change. The plan's list of what is
not built and this log keep both tracks' texts. Nothing outside `CapFrameX.Service.Linux` and the
plans changed.

**Verification.**
- `CapFrameX.Service.Linux.sln`: 1511 passed (`CapFrameX.Service.Linux.Tests` 513: 384 before the
  tracks, 52 from the NVAPI track, 77 from the helper's). The Windows solution was not run; the
  shared projects it builds are unchanged.
- On the test laptop (`cfx-joined.sh`: the merged tree's native build - CTest 6 of 6 -, both helper
  units installed for the run, a self-contained publish of the service, every sensor selected
  for logging, the cube uncapped on the NVIDIA card, 12 s captured):

  | What | Seen |
  |---|---|
  | the catalogue | 127 sensors (92 before the tracks): the processor 76, the NVIDIA card 17, the Intel GPU 7; low level "available", the source line names NVML and the helper with registers; the card asleep and no helper process after listing |
  | the record | 127 of 127 sensors, 48 reads; the NVIDIA card first of the GPUs |
  | the processor, through the helper | CPU Package 22.9 W, CPU Cores 9.4 W, CPU Graphics 0.32 W, CPU Platform 73.7 W; CPU Core 0.846 V (0.709 to 1.054), Bus Speed 100 MHz, Uncore Ring Clock 800 to 3400 MHz, the eleven limit reasons 0 |
  | the NVIDIA card, NVML and NVAPI | core 53.8 C and hot spot 63.5 C, load 94.2 %, bus 41.7 %, 27.9 W, 1.081 V, voltage limit 1 |
  | the Intel GPU, through the helper | load 10.4 %, power 0.32 W |
  | helper processes | none before the capture, two during it, none from 15.5 s after the game's end |
  | the NVIDIA card's sleep | asleep 16.9 s after the game's end, with the service still running |
  | afterwards | the helper uninstalled, the service's settings restored |

**Known gaps.**
- **The Intel GPU's load reads differently with the helper than without**, as the helper's track
  found under vsync (9.7 against 5.0 %): here 10.4 % from the PMU's engine time where the DRM
  clients' run time had read 4.4 % for the same scene on 2026-12-17. One sensor, two quantities,
  depending on whether the helper is installed; which one matches the load the Windows source
  reports is open.
- The three acceptance points the helper's track did not meet stand as its entry says; two of
  them were set too tight in the plan (the helper's exit 15 s after a lease, the VIDs equal to a
  second read).
- Nothing was pushed. The tracks' worktrees and branches still exist.

## 2026-12-18 - CapFrameX.OSD: the Vulkan compositor runs on Linux; the repository split into Shared, Windows and Linux

**Scope.** How far the Vulkan path of `CapFrameX.OSD` can be reused on Linux, measured; then, on
the owner's word, the branch `release/2.0.0` of the OSD repository with its code divided into
`CapFrameX.OSD.Shared`, `CapFrameX.OSD.Windows` and `CapFrameX.OSD.Linux`. The plan
`CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md` was rewritten with both.

**Finding.** Three layers, three answers (plan, section 1). The compositor and the loader chaining
(`vk_compositor.cpp`, `layer.cpp`, the shaders, `cpu_chart_store`) are Vulkan only and run on Linux
as they are. The feed's logic is neutral, its transport (named mappings, QPC) is not. The scene
renderer draws through Direct2D, DirectWrite and WIC: a Linux rasteriser behind it is the work that
remains, with the fonts the designs name (Bahnschrift, Segoe) as a question of its own. The plan of
2026-09-20 had called the core portable through `Renderer`; since then it grew by 7,861 lines and
`Widget.cpp` calls the render target directly in 14 places.

**Measured on the test machine** (ThinkPad P16, Pop!_OS 24.04, UHD 770 with Mesa 26.1, RTX A2000
with NVIDIA 595), with a stand-in feed that delivers a test panel and a scrolling chart through
`osd_feed.h`:

| | Result |
|---|---|
| Build with GCC 13 | no error; exports the loader's entry point alone, needs libc and libm alone, 1.2 MB stripped |
| vkcube, 10 cases (both GPUs; Wayland and X11; graphics and compute route; soft hide; clean exit) | every present composited, none failed; the panel in the read-back frame exact to the value (position, opaque colours, 50 % white, 80 % background) |
| The Last Caretaker through Proton, 3840x2400, NVIDIA | 2,047 and 2,586 presents composited, none failed; panel in the read-back frame; clean release at the end |
| The capture layer in the same process | in every run; 194 of 194 and 190 of 190 frames reached the daemon. It sits nearer to the application than the overlay layer |
| Cost, vkcube unthrottled | NVIDIA 1,235 FPS without, 1,236 dormant, 1,186 to 1,201 compositing; Intel 6,106 / 6,082 / 3,482 to 3,493 |

A frame is read back through Mesa's screenshot layer, named after ours in `VK_INSTANCE_LAYERS`; it
works on NVIDIA and inside Proton's container. `cosmic-screenshot` fails from SSH.

**The split** (OSD repository, `release/2.0.0`, from `main` at `b3587b1`; the remote branch of that
name stood at `4e362b1` of 2026-09-20, an ancestor). 340 tracked files moved without a content
change:
- `CapFrameX.OSD.Shared/native`: the C ABI, eleven neutral core files, `cpu_chart_store`, the
  interfaces `present_stats.h` and `renderer_arbiter.h`, the layer's `layer.cpp`,
  `vk_compositor.cpp`, shaders and interface headers, three pure CPU tests, the template, nlohmann.
- `CapFrameX.OSD.Windows/native`: everything else of the former `CapFrameX.OSD` folder with its
  inner structure; `CapFrameX.OSD.Windows/src`: the three managed projects;
  `CapFrameX.OSD.Windows.sln`.
- `CapFrameX.OSD.Linux/native` (new): CMake project of `libcfx_osd_vklayer.so`, the Linux side of
  the layer's interfaces, the test pattern feed, an export check.

Changes to content, on top of the moves:
- The layer's shared files call the platform through `platform.h` (clock, thread id, debug
  switches, SDR white) and `layer_log.h` instead of eight Win32 calls; `platform_win32.cpp` holds
  the code that stood inline. `CompositeContext` and `SelectCompositeRoute` moved into the shared
  `vk_compatibility_policy.cpp`; the channel to CapFrameX stays in the Windows file.
- `CoreTypes.h` (Color, PointF, SizeF, RectF) and `OutputColorSpace.h` were taken out of
  `Common.h` and `ColorManagement.h`, which include them. `osd_c_api.h` has no import/export
  decoration outside Windows.
- The three CMake projects of Windows take the shared files by path; the shared tests are defined
  once (`CapFrameX.OSD.Shared/native/CMakeLists.txt`) and added by the Windows core project and by
  the Linux project.
- This repository: `source/Directory.Build.props` finds either layout of the checkout
  (`_CfxOsdManagedDir`, `_CfxOsdNativeTreeDir`, `_CfxOsdSharedNativeDir`); the four project files
  and `Directory.Build.targets` use them.

**Decision.** Capture and overlay stay two layers on Linux for now (requirement of 2026-12-16;
measured together above). The plan's former section 5, which moved the capture into the OSD layer
and retired the daemon, is replaced.

**Verification of the split.**

| | Result |
|---|---|
| Windows core (`CapFrameX.OSD.Windows/native`, x64) | builds without a warning; 18 of 19 suites pass under CTest, `design` exceeds its 30 s limit on the development laptop with 34.7 s (the build of `main` from 2026-12-11: 33.8 s) and ends by itself with 707 checks, no failure |
| Windows hook, x64 and x86 | build without a warning; 38 of 38 tests each |
| Windows layer, x64 and x86 | build without a warning; 12 of 12 tests each, `vulkan_frame_generation_telemetry` (the built layer in `cfx_vk_host`) among them |
| The rebuilt layer with its real core in `cfx_vk_host`, demo overlay, 3,000 frames | composited, clean exit, no validation error; the overlay in the read-back image |
| Managed projects (`CapFrameX.OSD.Windows.sln`, Release) | build; editor demo `--verify` 1,823 checks, `--verify-native` 1,244 checks for 68 templates |
| Linux (`CapFrameX.OSD.Linux/native`, GCC 13, SPIR-V headers of the Windows build) | builds; 6 of 6 tests; the ten vkcube cases again, every present composited, none failed |
| This repository against the split checkout | `CfxOsdFromSource` true; `CapFrameX.OSD.Integration` builds and stages the core, both hooks and both layers of the new build trees (compared byte for byte). Against a checkout in the old layout the old paths; without a checkout the prebuilt mode |

**Known gaps.**
- Nothing is committed in either repository. In the OSD repository the index holds the moves
  alone and the working tree the changes on top, so the two can be committed apart.
- No real game ran with the Windows binaries of the new folders (plan, X0's open point), and the
  WPF application as a whole was not built against them, only `CapFrameX.OSD.Integration`.
- The scripts of `CapFrameX.Test` (19 of its `tools\*.ps1`) name the paths before the split.
- While the OSD checkout is on `release/2.0.0`, a 1.9 working tree of this repository builds from
  the prebuilt binaries: its build files know the old layout only.
- Linux: no rasteriser, no feed from the service, no packaging; RADV, HDR, gamescope, Flatpak, a
  second overlay drawing at once and a 32-bit build are unchecked (the test machine has no
  `g++-multilib`, and `glslangValidator` is not installed there).
- On the test machine the probe of the first measurement is left in `~/cfx/osdprobe`, the build of
  the split repository and its run scripts in `~/cfx/osd`. Starting the Steam game let Steam
  install a pending update of it (886 MB).

## 2026-12-18 - 1.9.3 and 1.9.4 brought into the 2.0 branches: the merge, and the Windows service's hardware code

**Scope.** The owner asked for the overlay and hardware telemetry changes of 1.9.3 and 1.9.4 in the
2.0 branches, as far as they were still missing.

**What was missing.**
- OSD repository: nothing. Its `release/2.0.0` was cut from `main` at `b3587b1` on this day, the
  revision 1.9.3 and 1.9.4 ship as prebuilts.
- This repository, `source/` and the prebuilts: `release/2.0.0` had last taken the 1.9 line on
  2026-12-07 (`b8ad960c`); 41 commits of `release/1.9.3` and `release/1.9.4` were missing.
- This repository, the Windows service: `CapFrameX.Service.Windows.Telemetry` does not reference
  `source/LibreHardwareMonitorLib`, it carries a copy, and that copy was the library of
  `release/1.9.1` as of 2026-09-20. A merge of the 1.9 line never reaches it. Missing there: every
  hardware change of 1.9.2, 1.9.3 and 1.9.4, 20 commits over 42 files.
- The service has no overlay code of its own to bring anything into: `IOverlayBackend` has no
  implementation yet, and `CapFrameX.Service.Windows.Overlay` is a small helper program from
  2026-09 (a shared memory writer and a named pipe client), not a port of the application's
  overlay code.

**Done.**
- `release/1.9.4` (`94b7213b`) merged into `release/2.0.0` as a whole (`5e680cd4`): picking the 25
  overlay and telemetry commits out of 41 would have left `source/` in a state no release had.
  One conflict, in `CapFrameX.OSD.Integration.csproj`: 1.9.4's manifest names without `_v1`, with
  this branch's layout-aware paths. The version file reads 1.9.4.0.
- The service's hardware copy brought to the library of 1.9.4. The copy turned out to be purely
  mechanical: with the namespaces renamed, the library of 2026-09-20 reproduces it file for file,
  without a single local change. So the same renaming was applied to the library of 1.9.4 (40
  files written, `RAMSPDToolkitDriver.cs` removed), and the rules are kept as
  `CapFrameX.Service.Windows/tools/sync-hardware-copy.py` (`check`, `apply`), with the rule that
  hardware code is changed in the library only (`PORTING_STATUS.md` of the telemetry project).
- The service's project file follows the library's packages where the code needs it
  (`BlackSharp.Hardware.Memory` 1.0.4 for `RAMSPDToolkit-NDD`, CsWin32 0.3.367, HidSharp 2.6.4), and
  `CapFrameX.Service.Windows/Directory.Build.targets` keeps BlackSharp's 46 satellite assemblies
  out of the service's output.

**Verification.**

| | Result |
|---|---|
| The application from the merged tree, against the OSD checkout in the split layout | builds (MSBuild, Release x64), no error |
| `sync-hardware-copy.py check` after the sync | 0 files in which the copy is not the library |
| Windows service solution | builds; 1,244 tests passed, 6 skipped, as before the sync |
| The catalogue on the development laptop (Core Ultra X7 358H, Arc B390), not elevated, before and after | 82 sensors before, 85 after: `CPU P Max`, `CPU E Max`, `CPU LPE Max` new, none gone |

**Known gaps.**
- Nothing that needs PawnIO was read (the Intel limit reasons, the DIMM temperatures over
  BlackSharp), and no Radeon or GeForce card: the values against 1.9.4 on one machine stay W7.
- The new sensors have no well-known metric key and are not logged by default, as in 1.x.
- The Linux source has no per-core-type clocks (`CPU P Max`, `CPU E Max`) yet.
- The unit tests of the hardware classes live in `source/CapFrameX.Test` and run against the
  library; the copy is covered by its equality with the library, not by tests of its own.
- `CapFrameX.Test` was not run after the merge, only the application was built.

## 2026-12-18 - CapFrameX.OSD on Linux: the scene core draws through a canvas, the layer shows text and charts (X1)

**Scope.** Phase X1 of `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md`, carried on until the Linux layer
draws a real scene: the canvas seam in the Windows renderer, the scene core shared, a CPU canvas with
fonts for Linux, and the core behind the Linux layer's feed in place of the test pattern. OSD
repository, branch `claude/osd-canvas` from `release/2.0.0` (`08a0ff4`):

| Commit | What |
|---|---|
| `72d8d74` | the scene draws on a `Canvas`; Direct2D becomes its Windows backend |
| `da977a4` | the scene core moves into `CapFrameX.OSD.Shared` (moves alone) |
| `31988cd` | the core and the CPU frame producer build on Windows and Linux |
| `6db88e4` | `CpuCanvas` on FreeType, the embedded fonts, the comparison tool |
| `f52874e` | the Linux layer's feed drives the core |
| `3da8d04` | CLAUDE.md and the READMEs |

**Files.**
- `CapFrameX.OSD.Shared/native/core`: `Canvas.h`, `CorePlatform.h`, `OsdCore` (the feeds, the replay
  clock and the CPU frame producer, taken out of `OsdInstance`), `Widget`, `Scene`, `Config`,
  `ClassicRows`, `osd_c_api.cpp`. `ingame`: `frame_ring`, `numeric_frame_means.h`. `vk_layer`:
  `panel_frame_sink`, `demo_entries.h`. `tools`: `render_scene.cpp`, `compare-scenes.py`.
- `CapFrameX.OSD.Windows/native`: `Renderer` implements `Canvas`; `OsdInstance` derives from `OsdCore`
  and keeps the window and D3D11; `apps/frame_dump` (new) renders templates for a comparison.
- `CapFrameX.OSD.Linux/native`: `core/` (`cpu_canvas`, `cpu_fonts`, `image_decode.cpp`,
  `core_platform_linux.cpp`, `osd_instance_linux.cpp`), `vk_layer/osd_feed_linux.cpp`,
  `test_pattern.cpp` (the former stand-in feed, now `CFX_VK_DEMO=pattern`), `third_party/`.
- This repository: the plan and this entry.

**Decisions.**
- **FreeType is the rasteriser, not Blend2D.** Its light auto-hinter aligns text to the pixel rows
  alone, as DirectWrite's natural mode does. Blend2D documents no hinting, has no releases, and calls
  its build without a JIT compiler experimental; generated code inside a game is out of the question.
- **The Windows canvas is the reference.** What Direct2D and DirectWrite do was measured (line boxes,
  kerning, subpixel positions, edges, the gamma correction of text) and is held as values in the
  test `cpu_canvas`.
- **Fonts:** DINish for Bahnschrift, Selawik for Segoe UI, 13 icons of Fluent UI System Icons at their
  Segoe MDL2 Assets code points, each fitted per weight by a width factor and added strokes; CJK from
  the system's fonts.
- **Five downloads, approved by the owner on 2026-12-18** and vendored with version, commit, hash and
  licence (`CapFrameX.OSD.Linux/native/third_party/README.md`): FreeType 2.15.0 (FTL), stb_image 2.34
  (MIT), DINish 4.007 and Selawik 1.01 (OFL), Fluent UI System Icons (MIT).
- Text in the core stays `std::wstring`, UTF-16 on Windows and UTF-32 on Linux, against the plan's idea
  of UTF-8: the path to DirectWrite stays as it was.
- The image decoder sits in one file that a build option leaves out: before a release the service
  has to decode a design's images and hand the layer pixels (plan, "What X1 leaves to X4").

**Verification: Windows unchanged.** After every step, against the build of `08a0ff4`:

| | Result |
|---|---|
| 102 templates (34 shipped designs, 68 of the gallery) through the CPU producer and both previews, several zooms and font settings: 4,300 results, byte for byte | 0 differ |
| The D3D11 in-game paths of `cfx_osd_extern_test`: producer thread, present thread, a device without BGRA support | the final frames identical |
| Core | 22 of 22 under CTest; `design`, which exceeds CTest's 30 s on this laptop, by itself: 707 checks, 0 failures |
| Hook, x64 and x86 | 38 of 38 each |
| Layer, x64 and x86 | 12 of 12 each. Once, with other suites in parallel, `vulkan_frame_generation_telemetry` (x86) failed at 6 to 10 FPS; alone it passed three times, and in the next full run |
| Editor demo | `--verify` 1,823, `--verify-native` 1,244 checks |
| The layer in `cfx_vk_host` beside the one of `08a0ff4`: demo overlay, 20 resizes, design feed, hide | the same frames but for the live values; after the hide 0 pixels differ |

**Verification: Linux** (ThinkPad P16, i5-12600HX, Pop!_OS 24.04, UHD 770 with Mesa 26.1, RTX A2000 with
NVIDIA 595; GCC 13):

| | Result |
|---|---|
| Tests | 16 of 16. `cpu_canvas` (156 checks) and all 35 templates without a report under the address and undefined behaviour sanitizers, the feed's five cases also under the thread sanitizer |
| The library | exports the loader's entry point alone, needs libc and libm alone, 3.0 MB stripped (1.2 MB with the stand-in) |
| 35 templates against Direct2D, 1,663 texts | tiles in place (largest shift 0.29 px); text widths median 1.000, 5 to 95 % 0.965 to 1.072; one text 1.5 px wider than its tile; 0.23 % of the pixels outside texts differ by more than 8 of 255, inside texts 1 to 10 % by more than 64 |
| Raster, one thread, 200 % zoom | a panel 0.4 to 1.7 ms, its first frame 1.0 to 4.8 ms; a 3840x2160 frame full of panels 7.8 to 10.5 ms |
| vkcube, 10 cases: both GPUs, Wayland and X11, graphics and compute route, soft hide, clean exit | text and a live chart in the six read-back frames, the static texts pixel-identical in all; 264 to 955 presents composited per case, none failed, the first 4 or 5 waited for the first panel |
| The test pattern on both GPUs | 639 and 712 presents, none failed; colours exact to the value |
| The Last Caretaker through Proton, 3840x2400, NVIDIA | 2,503 presents composited, one waited, none failed; the overlay in the read-back frame; released at the game's end. The capture layer beside it: 188 of 188 frames in 5 s |
| Cost, vkcube unthrottled, two rounds | Intel 6,080 FPS without the layer, 6,090 to 6,109 dormant, 4,442 to 4,455 compositing (61 us per frame). NVIDIA 1,232 to 1,236, 1,237 to 1,239, 1,197 to 1,217 (13 to 29 us) |

**Known gaps.**
- The Linux layer draws the demo overlay only, from its own presents: no service data, no design, no
  hide or placement from CapFrameX (X2, X4).
- No shipped design was drawn inside a game, so its cost there is unknown. Nobody has judged the text
  by eye on the Linux display; the comparison is of pixels.
- The Windows binaries ran in no game, as after the split. The metrics feed of `cfx_vk_host` needs
  administrator rights and was not run; the demo and the design feed were.
- Not checked on Linux: RADV, HDR, gamescope, Flatpak, a second overlay, a 32-bit build, CJK labels
  inside Proton's container (the system's font is visible there below `/run/host`).
- CJK labels are drawn in one weight, thinner than on Windows. An icon outside the 13 is not drawn.
- `external/CapFrameX.OSD-prebuilt` is unchanged. Nothing was pushed.
- On the test machine `~/cfx/osd-canvas` holds the sources, builds, run scripts and read-back frames.
  The layer manifest of the Proton run is removed, the game's launch options are restored.

## 2026-12-18 - The overlay on Linux shows CapFrameX's designs with live values (X2, X4)

**Scope.** Phases X2 and X4 of `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md`: one feed for both Vulkan
layers, the transport from the service through the daemon into the overlay layer, the service's part
that drives it, and the measurements. A design from `overlay-templates` is applied over the API and
drawn in the game a capture would record.

**Modules.**
- `CapFrameX.OSD`, branch `claude/osd-canvas` on `d8904e4`:
  - `6842a6a` the feed in `CapFrameX.OSD.Shared` (`osd_feed_core`, `overlay_design_feed`) behind four
    readers; Windows implements them with its mappings.
  - `288df7e` the Linux layer's connection (`overlay_link`, `overlay_readers_linux`), pictures as pixels
    through the C ABI (`cfx_osd_submit_design`), no image decoder in the layer.
  - `6a11e4e` documents.
- This repository, branch `claude/osd-canvas-796c00` on `4611502e`:
  - `e124942a` the overlay protocol and its half of `capframex-daemon` (`native/protocol`,
    `native/daemon/overlay.c`, `native/tests/overlay_test.py`).
  - `bddf551e`, `b8b7c8bd` `IOverlayBackend` and `CapFrameX.Service.Linux.Overlay`,
    `CapFrameX.Service.Application/Overlay`, `OverlayController`, the registration in both hosts.
  - this entry, the plans and `CapFrameX.Service.Linux/native/README.md`.

**Decisions.**
- **The overlay layer has a connection of its own to the daemon**, on the sockets of the capture
  protocol and under a version of its own. The first message decides which protocol a connection
  speaks, so what is installed today keeps working with a new daemon, and a new layer or service
  recognises an old daemon by its closing the connection.
- **Shared memory with one slot per layer.** A process that is not the target does one comparison per
  present. The slot holds a futex on the daemon's robust list: the kernel marks it when the daemon
  dies.
- **The service decodes the pictures**, with a PNG decoder of our own in managed code (no package
  added), and the layer gets bounded pixels.
- **The port says what is wanted**, not what to do: the backend keeps the last of everything and tells
  it to every new connection.
- **The target is the capture target**, and only a shown overlay costs anything: process list, frames
  and exactly the sensors the design shows are leased. Hidden, nothing is read and the game is kept.
- **All readings of a design are of one GPU**, the one the game presents on. An earlier version took a
  missing reading from the other GPU, which put the NVIDIA card's temperature under "UHD 770".
- **1.9's semantic keys are read as they are** (and `sensor:` keys by their names). Whether 2.0's
  templates name `WellKnownMetrics` instead is the owner's to decide.
- **Windows behaves as before**, including a flaw of 1.9 that came to light: the layer's feed was
  written to release its renderer 5 s after CapFrameX fell silent and never did.

**Verification: Windows.**

| | Result |
|---|---|
| Core, hook (x64, x86), layer (x64, x86) | 22 of 22 (`design` by itself: 707 checks, 0 failures); 38 of 38 each; 12 of 12 each. Once, with other work in parallel, `vulkan_frame_generation_telemetry` (x64) failed; alone it passed three times on either architecture, and in the next full run |
| Editor demo; 4,300 rendered results against the build before | `--verify` 1,823, `--verify-native` 1,244 checks; 0 differ |
| `cfx_vk_host`, the new layer beside the old in seven cases (demo, 20 resizes, entry set, wrong target, change of target, design, hidden) | the same overlay but for live values; no pixel where nothing is shown |
| `CapFrameX.Service.Windows.sln` | 1,315 passed, 6 skipped |

**Verification: Linux.**

| | Result |
|---|---|
| Daemon | 8 of 8 tests, among them 17 cases of the overlay; the capture protocol's cases unchanged; both suites under the address and undefined behaviour sanitizers |
| Layer | 22 of 22 tests; the connection's 141 checks and the feed also under the thread sanitizer |
| `CapFrameX.Service.Linux.sln` | 1,639 passed (1,511 before) |
| The PNG decoder against Pillow, the 73 pictures of the shipped designs | every byte the same |
| vkcube with the published service: AQUALINE and Anime-Lunar, both GPUs, Wayland and X11 | 332 to 854 presents composited per run, 1 to 4 waited for the first panel, none failed; all eight read-back frames show the design with the right GPU's values |
| The Last Caretaker through Proton, 3840x2400, NVIDIA | 5,433 presents composited, one waited, none failed. Frame time over three rounds: AQUALINE 26.9 ms, hidden 26.9, Anime-Lunar 27.0, at rest 27.1 |
| At rest | no thread, no allocation, no system call more than without the layer; 0.55 ns per present for the check |
| Cost per frame, vkcube unthrottled | Intel 113 to 117 us (AQUALINE), 84 to 86 (Anime-Lunar), 5 to 6 hidden; NVIDIA 21 to 28 us, 7 to 10 hidden; at rest none on either |
| At 144 FPS on the Intel GPU | the frame rate stays; 10 % more GPU clocks than the cube alone |
| The service killed, the daemon killed and started again, a hide of 14 s, a capture with auto-hide | drawn again without touching the game; the renderer kept over the hide; hidden for the capture and back |
| The capture layer beside it | no frame lost in any run |

**Known gaps.**
- The active design is not stored, and there are no profiles and no preview (overlay plan 6.2, 6.3).
- No source yet for run history, stutter share, GPU busy deviation, upscaler, frame generation factor
  and driver version. A group of cores is not laid out again for the processor it finds.
- No classic rows, no pixel orbit, no display-time charts, no JPEG on the Linux path.
- The producer thread takes 224 ms of CPU per second for the Performance Strip (19 to 50 for three other
  designs). Shared code; not measured on Windows.
- The Windows service was built and tested, not started; the Windows binaries of the OSD ran in no game.
- Not checked on Linux: RADV, HDR, gamescope, Flatpak, a second overlay, a 32-bit game, and the text by
  anyone's eye on the display itself.
- Nothing installs the overlay layer, and the installed daemon of the test machine is the old one.
  `external/CapFrameX.OSD-prebuilt` is unchanged. Nothing was pushed.
- On the test machine `~/cfx/osd-canvas` holds sources, builds, the published service, run scripts and
  read-back frames. The layer manifest of the Proton run is removed, the game's launch options are
  restored, the installed layer and daemon were not touched.

## 2026-12-18 - The overlay on Linux through resizes, several windows, other overlays and every way to end (X5)

**Scope.** Phase X5 of `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md`: what the layer does when a game
replaces its swapchains, opens windows, presents from other queues, is hidden or ends, and beside the
capture layer, MangoHud and the Steam overlay. Nothing was installed or downloaded.

**Modules.**
- `CapFrameX.OSD`, branch `claude/osd-canvas`: `946ebac` the corrections in the shared compositor and
  feed, the test program `cfx_osd_wsi_cases` (`tests/wsi_cases_test.cpp`, `wsi_window.cpp`,
  `wsi_cases.sh`), 28 of its cases in CTest on the software driver; `e438d5a` and `d15ccf2` the matrix and the known
  incompatibilities.
- This repository, branch `claude/osd-canvas-796c00`: `DaemonOverlayBackend` (the state after a show),
  the plan, this entry.

**Found and corrected** (plan 5.1 has the table): sRGB swapchains washed out; the panel's text standing
still in every window but the last; a panel laid out anew for each window in turn; the device lost on
NVIDIA for swapchains with deferred memory allocation; a visible window waiting 6.4 s for a minimised
one; a descriptor and 3 MB left behind with every instance; the state "hidden" right after a show. The
first four are in code 1.9 shares; on Windows only the sRGB one was measured, the others were seen on Linux.

**Decisions.**
- **The corrections in shared code reach Windows**, since they are wrong pictures or a lost device
  there too. The one that changes how the driver is called - the present outside of the device's
  lock - is Linux' alone until somebody tries it in games on Windows
  (`platform::SerializeDriverPresents`).
- **sRGB in the fragment shader, not through the compute route**, which would be exact for translucent
  pixels too but costs nearly twice as much on an integrated GPU and is a new path for such games.
- **One manifest for both CapFrameX layers**, for the packaging phase: with two, their order is the
  directory's and so a matter of chance.
- **The semaphores of replaced swapchains stay** until the device goes, as in 1.9 (2 to 9 KB each).

**Verification.**

| | Result |
|---|---|
| 41 cases on Intel and NVIDIA, Wayland and X11 | 139 passed, 8 fail with and without the layer, 17 cannot run there; 12 of 12 with Mesa's queue override, and the transfer-only queue passed through |
| Their pictures | 78,482 presents over 4,577 swapchains, 66,045 pictures read back: none without the overlay once it was up, none with a wrong color |
| With a design of the service, and the service and the daemon killed while the program resizes | 500 swapchains each on Intel (X11) and NVIDIA (Wayland); drawn again every time |
| Layer orders: capture, MangoHud and Mesa's overlay before and behind | 24 runs: the overlay whole, no frame lost |
| The Last Caretaker through Proton | 23,513 presents composited over 22 swapchains, 3 waited, none failed, MangoHud beside it; killed with SIGKILL the daemon and the service let go of it |
| The Steam overlay in that game | opened 7 times in three further runs, 6 of them with MangoHud drawing too: all whole, ours there again afterwards |
| Cost after the changes | as with X4: at rest none, AQUALINE 113 us per frame on Intel (two rounds), 27 on NVIDIA (one round) |
| Linux: CTest | 50 of 50, ten times in a row |
| Windows: core, hook and layer, x64 and x86 | 23 of 23, 38 of 38 each, 13 of 13 each; `design` 707 checks, 0 failures |
| `cfx_vk_host`, the old and the new layer (demo, resizes, design, hidden, sRGB) | the same but for live values, and on sRGB the panel now as on the ordinary format |
| Service solutions | Linux 1,639 passed; Windows 1,315 passed, 6 skipped |

**Known gaps.**
- Not tested: RADV, HDR, gamescope, Flatpak, a 32-bit program, a native Vulkan
  game (plan 5.1 says what each needs).
- The corrected Windows layer ran in its test host, in no game.
- A present for several swapchains shows the overlay on the first one only; two suspicions from the code
  could not be produced here (shared presentable images, incremental present regions).
- At the end of the long run of the game, after the kills of the service and the daemon, Shift+Tab did not
  open the Steam overlay. It opened in every later attempt; the cause is not known.
- The feed test's thread count was wrong now and then under load; the test is corrected, not the layer.
- On the test machine the resize tests had changed the display settings The Last Caretaker saves
  (`GameUserSettings.ini`, 1600x900 in a window), and no copy of the file from before existed. They were set by
  hand to 3840x2400 and borderless fullscreen: the size the game had started with, and the mode the file
  names as the preferred one. Later runs kept a copy and put it back. The launch options are restored, the test
  layer's manifest is removed, the installed layer and daemon were not touched.

## 2026-12-18 - X5 again under Vulkan's validation layer

**Scope.** The cases of X5 with `VK_LAYER_KHRONOS_validation` (1.3.275, synchronization checks on) between our
layer and the driver. The package `vulkan-validationlayers` was installed on the Linux machine with the
owner's consent; it loads only where it is asked for.

**Modules.** `CapFrameX.OSD`, branch `claude/osd-canvas`, `b5bfd83`: the compute route's first barrier in
`vk_compositor.cpp`; `VALIDATE=1` in `wsi_cases.sh`; 32 CTests `validation_*` on both routes; a barrier
the test program itself lacked for its read-back buffer.

**Found and corrected.** On the compute route the submit waits for the game's semaphores at `TRANSFER`,
while the first barrier of the swapchain image started at the compute stage or the top of the pipe. Its
layout transition was outside of the wait and could run while the game's graphics queue still wrote the frame.
It concerns games that present from a compute-only queue, on Windows as well. No picture had shown it.

**Not ours.** With our layer only, because it asks for the surface's capabilities again and so tells the
validation layer the window's new size: a swapchain made in a size X11 had just changed (corrected after the review, see
below). Reported without our layer too: a present mode newer than the validation layer, presents from two queues in turn, programs that break the
rules on purpose, and the validation layer itself during an `exit` beside a presenting thread.

**A claim taken back.** The plan said the validation layer would have named the images without memory
(deferred allocation). With the layer from before X5 it did not: it lists what follows after the device is lost.

**Verification.**

| | Result |
|---|---|
| The layer from before, `queue-compute` and `queue-switch` | 20 messages each (the limit), `SYNC-HAZARD-WRITE-AFTER-WRITE` |
| The corrected layer, all 41 cases in real windows, both GPUs | Wayland and X11: 138 passed without a message of ours, 17 cannot run there, 9 fail, all of them programs that end or fork against the rules; each of those fails without our layer too |
| Compute-only families with Mesa's queue override | 12 of 12 on Wayland and X11, no message |
| The demo overlay with its charts, both routes, Intel and the software driver, 32 runs without a window | no message |
| Linux: CTest | 82 of 82 |
| Windows: layer suite, x64 and x86 | 13 of 13 each |
| Windows: `cfx_vk_host` with the SDK's validation layer (1.4.357, synchronization on): demo, sRGB, resizes, design, hidden | no error; the standard route only, the machine has no compute-only present queue |

**Known gaps.** The corrected compute route ran in no game. Its cost was not measured again. No Proton game ran
with the validation layer.

## 2026-12-18 - The overlay layer is installed with the capture layer

**Scope.** The first half of the packaging of the OSD plan: a build and a user installation with both
Vulkan layers. No distribution package, and nothing was installed for the owner's account on the test machine.

**Modules.**
- `CapFrameX.OSD`, branch `claude/osd-canvas`, `fe65443`: `build/layer` also gets `THIRD-PARTY-NOTICES.txt`,
  since FreeType, the fonts, the symbols and the JSON library inside the layer ask for their notices.
- `CapFrameX.Service.Linux/native`: `CFX_OVERLAY_LAYER_DIR`, `layer/compose-manifest.cmake` (one manifest
  with both layers), `packaging/install-user.sh` and `uninstall-user.sh`, the test `install`.

**Decisions.**
- **One manifest with both layers, not a meta-layer.** OSD plan 5.2 has the measurements. This takes back what
  the X5 entry says: one manifest does not fix the order inside Steam's container, which writes a file
  for every layer.
- **The overlay layer comes as a directory**, not as a subproject: its repository is private, and this
  build must do without it.

**Found and corrected in the installer.**
- It copied into the place of the installed files. A library cut off in the middle keeps Steam's
  container from starting, measured, and so every Proton game. Every file is replaced in one step now.
- An update did not restart a running daemon. An old one does not know the overlay. On the test machine the
  running daemon's file had been replaced under it since 2026-12-16, with the same content as it happens.
- With another `HOME` both scripts would have acted on the daemon of the user who ran them. They ask
  systemd now whether it reads the unit they wrote.

**Verification.** CTest of the native part on the Linux machine, with and without the overlay layer: 9 of 9
each. `install` has nine tests: both layers, the capture alone, the restart, another user's systemd,
the replacement of a file that is open and of one whose copy breaks off, an incomplete build, a second
installation, the removal, and the real loader's order and switches. `cmake --install` into a staging
directory, both variants. 11 installations, whole and broken, each on the host and in the container, 64 and 32 bit: a
Vulkan instance in all but the two whose library is no library, in the container.

The owner ran the installed pair end to end: a new home directory, the daemon from there, the published
service, a test program on X11. On the host it draws on both GPUs (829 and 847 presents composited, none failed,
no picture without the overlay after the first panel), and inside Steam's container too (729 and 732, the same).

**Known gaps.**
- No Proton game ran with exactly this installation; X5's game had a manifest for each layer.
- In the first of the two runs four services of one user started at once, and two of them died with an unhandled
  `IOException` on `$XDG_RUNTIME_DIR/capframex/service.token` (`SessionTokenStore.Publish`). The
  test's fault, which then gave each service a runtime directory of its own.
- It shows what the missing single instance costs (Linux service plan section 5, Windows service plan): a
  second service of the same user ends with a crash, or replaces the token and address files of the first and removes
  them when it ends. Read from the code; planned with `IPlatformLifecycle`, not built here.
- Neither 32 bit nor a package was built.

## 2026-12-18 - The overlay reads every key 1.9 writes

**Scope.** The owner decided that 2.0 is compatible with 1.9's overlay designs and does not take over its
profiles for now. So the names of the readings are 1.9's, and the service has to understand a design as 1.9's editor
saved it, not only as it was shipped.

**Modules.** `CapFrameX.Service.Application/Overlay`: `SavedOverlayKeys` (new), `OverlayBinding`. Both platforms.

**What was missing.** A shipped design says `fps`; saved in 1.9's editor it says `metric/OnlineAverage`. The service knew none of these
sources. Nor did it know a sensor of a PC that has it twice (`sensor:...:runtime:<id>`), one without names
(`sensor-id:`), the RAM total 1.9 derives, or five of the seven groups of CPU cores (effective clocks, temperatures,
distance to TjMax, power, VID).

**Decisions.**
- **Read, not rewrite.** A saved key is bound like the meaning it stands for and gets its value under its own
  name, so a design can go back to 1.9 unchanged.
- **The whole list**, all 50 sources with a meaning in 1.9's `OverlayTelemetryService`, compared with that file by a
  script. Some have no value in 2.0 yet; they are bound as soon as their meaning is.
- **Of two cards of one model** the one with the saved id, else the one the target presents on.

**Verification.** The 48 tile profiles of the development PC, read only, with every sensor they name present:
before, 0 of 19 `metric/` keys were bound and 35 profiles complete; with the saved keys 19 of 19 and 42. The six others ask for the GPU
driver, the stutter share, effective clocks and core temperatures; the latter two groups were added
after that run, with tests of their own. Linux 1,669 tests, Windows 1,345 (6 skipped).

**Known gaps.** No saved design was drawn in a game: the API showed shipped designs only (the next entry). The
overlay of 2.0 exists on Linux only. Designs with another PC's hardware and 1.9's classic rows are not covered.

## 2026-12-18 - The user's own overlay designs, and the overlay after a restart

**Scope.** Profiles of the overlay plan, 6.3: designs of the user's beside the shipped ones, through the API, and the active
one kept over a restart. No editor, no preview, no takeover of 1.9's profiles (the owner's decision).

**Modules.** `CapFrameX.Service.Application/Overlay`: `OverlayProfiles`, `OverlaySelection`, `OverlayRestore` (new),
`OverlayCoordinator`, `OverlayPresets`; `OverlayController`; the DTOs and the event `overlay.profilesChanged`. Both
platforms: a machine without an overlay keeps profiles as well.

**Decisions.**
- **A profile is a file with a whole design in 1.9's format and nothing else**, against the overlay plan, which wanted
  overrides against a preset. 1.9's importer refuses a file with a member of ours. Id, time and revision come from the
  file itself; the text of a design is kept as it came unless the name changes.
- **The folder is the truth.** It is looked at whenever somebody asks, so a file copied into it is a profile and one
  taken out is none. An id is looked up in that list and never becomes a path. `OverlayProfiles/` is not 1.9's
  `OverlayDesigns/`, which is neither read nor written.
- **The id stays when a profile is renamed**; it is the first name made fit for a file. Where a profile and a preset have the
  same id, which only a copied file can bring about, the profile wins.
- **PATCH, not PUT**, with `expectedRevision`, as the saved comparisons have it.
- **The selection is a file of its own**, not a setting: it changes with every show and hide, and settings are announced
  to every client.
- **A change of the active profile is shown at once**, and a hidden overlay stays hidden. Deleting it ends the overlay.

**Verification.**

| | Result |
|---|---|
| 1.9's own importer (`OsdDesignDocument.FromJson`) over files 2.0 saved and renamed: the 34 shipped designs and the 48 profiles of the development PC, in a temporary folder | 82 of 82 |
| Linux machine, private daemon, published service, vkcube on Intel and NVIDIA: a profile with 1.9's `metric/` keys created, shown, changed while shown, the service ended and started again, the profile deleted | drawn each time, two runs on each GPU, 2,376 to 2,466 presents composited, none failed; read back before and after the change and after the restart, with values |
| Service solutions | Linux 1,706 passed; Windows 1,382 passed, 6 skipped |

**Known gaps.** Not run in a game. A file changed by hand while its design is shown is taken over with the next command, not at
once. Nothing limits how many profiles there are.

## 2026-12-18 - What the review of X5 and of the profiles found in the overlay layer

**Scope.** Four points of the session that verifies this track, and one fault found while answering them.
`CapFrameX.OSD`, branch `claude/osd-canvas`, `a15ad60`, `85570b2`, `3d2cb1a`.

- **A statement was wrong.** The validation message 07781 comes with our layer only. The counter-check was there - a program
  that asks for the size twice gets it without us - and the documents drew the wrong conclusion from it. Corrected in the
  README, `wsi_cases.sh` and the plan; the message stays.
- **The Windows layer's link** named three libraries for delayed loading that the layer does not import any more
  (Direct3D 12, DXGI, WIC). Gone from both lists: an import that comes back is a link error now, not an eager load.
- **After the driver's present no lock is held on Linux.** What runs there belongs to the one swapchain or guards itself. Read,
  and checked with the thread sanitizer: two threads on two queues, three runs, no report of our layer, and a race built in on
  purpose was found. The first two runs had reported nothing because the sanitizer had not started; only the missing log
  gave that away.
- **The overlay "resumed" when the service ended while it was hidden**, and dropped its design. Not intended: nobody was there to
  resume for, and nothing was drawn because nothing was published. It stays suspended now until a publisher comes
  back or 5 s are over. Linux only; Windows keeps its way.
- **Found on the way: `exit()` beside a presenting thread.** The layer's maps of devices and instances were destroyed under
  that thread, and its presents were refused with `VK_ERROR_INITIALIZATION_FAILED`, in every one of three runs. X5 had seen
  the refused presents under the validation layer and put them down to it. All statics with a destructor are in
  `ProcessStatic` now, and the new case `exit-late` presents after they are gone: the layer from before fails it every time.

**Verification.** Linux: CTest 84 of 84; the ending and resizing cases in windows on Intel and NVIDIA, Wayland and X11: 35
of 36, the one that fails does so without our layer too. Windows: layer suite 13 of 13 on x64 and x86, no warning and
no LNK4199. The thread sanitizer: `exit-presenting` and `exit-late`, three runs each, no report.

**Known gaps.** The thread sanitizer is not part of CTest. Neither fault was provoked in a game.

## 2026-12-18 - A picture of an overlay design from the service

**Scope.** The preview of the OSD plan, section 6, and of the overlay plan, 6.2: what the editor of the overlay needs next. `CapFrameX.OSD`, branch
`claude/osd-canvas`, `17c71e9`, and this repository. No editor.

**Modules.** OSD: `PreviewCore` and `osd_preview_c_api.cpp` (shared), `preview_linux.cpp`, the target `cfx_osd_preview`,
the test `preview` on both platforms. Service: the project `CapFrameX.Service.Rendering`, the port
`IOverlayPreviewRenderer`, `OverlayPreviews`, `OverlaySampleData`, two routes of `OverlayController`, the capability `overlay.preview`.

**Decisions.**
- **The preview of 1.9's designer, not the frame producer**, as the plan had it: it already draws on one thread, on demand and into a buffer of the
  caller, and the service calls the same functions on both platforms. Moving it to the shared core changed none of 1.9's 4,300 comparison pictures.
- **What it shows has to be the overlay.** The comparison with the producer found two differences nobody would have
  named by looking: a panel centred on half a pixel draws every edge and glyph differently, and the charts had a scale of their
  own. 15 of 102 pictures were equal at first, 42 after the first correction, 102 after the second.
- **A port of its own.** `IOverlayBackend.RenderPreviewAsync` is gone: the Windows service has no overlay
  yet, and a machine without the layer can edit designs too.
- **The shared core calls a native library for the first time.** The rule was that platform modules do that. This library has the same functions on
  both systems, and the host says which file it is; the boundary test says so.
- **Sample readings, not this machine's**, as the overlay plan asks. Two pictures of one design can be compared, and no sensor is
  read for a page nobody looks at. The numbers about the frames are counted from the sample's own frames by
  `OverlayFrameMetrics`, so a chart and the frame rate beside it agree.
- **PNG without a package**: an encoder of 100 lines, read back by the decoder in its tests.

**Verification.**

| | Result |
|---|---|
| Transparent preview against the producer's panel, 34 designs, three zooms, bytes; the full-width design with `--target <its width + 48>` | 102 of 102 on Linux and on Windows |
| OSD suites | Linux 85 of 85; Windows core 25 of 25, hook 38 of 38 twice, layer 13 of 13 twice; design 707 checks |
| Service solutions, with the Windows library | Linux 1,728 passed; Windows 1,439 passed, 6 skipped |
| Published service on the Linux machine, own directories and port | routes, refusals and sizes; 12 to 15 % of a core for ten pictures a second, 30 to 50 % in the first seconds |

**The shipped Windows core.** It was too old for the preview, and the service said so. The owner had it updated the same day: the
core alone, from a clean clone of `17c71e9`. 4,300 pictures of the signed 1.9.3 core and of this one are equal in every byte. It
is not signed yet; the README of the folder has the details.

**Known gaps.** The Windows service was not started. The tests with the library need its path in `CFX_OSD_PREVIEW_LIBRARY` and are skipped without it; on Linux
the published service and a small program of the same classes ran, not those tests. Both hosts run with the server garbage collector, the default of the web SDK;
whether a service of this size wants it was not looked at.

## 2026-12-18 - The values the overlay showed as dashes

**Scope.** The owner's choice between this and present timing: what section 4.3 of the OSD plan listed as not bound. No change
in the OSD repository but a sentence in a README.

**Modules.** `CapFrameX.Service.Application/Overlay`: `OverlayRunHistory` (new), `OverlayFrameMetrics`, `OverlayCoordinator`,
`OverlayBinding`, `OverlaySampleData`; `CapFrameX.Service.Linux.Capture`: `VulkanDrivers` (new), on its way through
`LayerProcess`, `PresentingProcess` and `CaptureProcessDto`.

**What there is now.** The run history table and 1.9's four single values of it, the stutter share, the GPU busy
deviation, the GPU driver (Linux), the resolution, the state of the overlay, the battery's charge, the time of day, the
operating system. What is left, with the reason for each, is the table in the OSD plan, 4.3.

**Decisions.**
- **The driver comes from the capture layer**, which sends its number with every process; the service read it and used it for nothing. NVIDIA packs
  it differently from the others, and Mesa's drivers are told by the vendor or by their name in the device's: `595.104.02`, `Mesa 26.1.6`.
  It is the driver of the GPU the game runs on, so a second GPU cannot be shown by mistake.
- **The table's captions are English.** 1.9 translates them into the overlay's language, which 2.0 does not have yet.
- **The history is described once per change**, not once per refresh: it measures every frame of every run.
- **The sample readings of the preview go through the same code**, so the table and the stutter share of a preview are no
  second version.

**A fault of the first version.** PC latency, display time and animation error were means over 20 seconds. 1.9 takes one second
for the latency and shows none when fewer than two of five frames have one; its animation error is the largest of half a second,
with its sign, since the mean of it is near zero in any game. Both are 1.9's now; the display time is over the last second like the
frame time beside it. None of the three is delivered on Linux unless the present timing experiment is on, so no overlay is known to have shown the wrong ones; the preview's samples did.

**Verification.**

| | Result |
|---|---|
| 1.9's `OnlineMetricService` and `OverlayFrameMetrics` with the same made-up frames, 12 runs of 30 s, eight values at 259 moments | 2,072 compared, none differs by more than the rounding of 1.9, which rounds two means before it divides them: the GPU busy deviation is off by 1 % at times |
| 1.9's `RunHistoryTablePayload` and `OverlayRunHistory.Table`, 2,000 random sessions | the same text each time |
| vkcube on Intel and NVIDIA, published service, own daemon and directories, the installed capture layer: stopped for 80 ms about once a second, then three runs, the third one stuttering, then one in its place | pictures read back out of the program: stutter 10.0 % and 0.0 %, the table run by run, the outlier in red, the result after the fourth run; every number as the API has it. 4,929 to 5,455 presents composited, none failed |
| Driver versions against the system's own | `595.104.02` and `26.1.6` as in `/proc/driver/nvidia/version` and the installed package |
| Service solutions | Linux 1,774 passed; Windows 1,476 passed, 6 skipped |

**Known gaps.** Not run in a game. The deviation of the GPU busy time has no source on Linux, so it was only compared with 1.9's
code. The battery's charge was not looked at on a machine.

## 2026-12-19 - The overlay view, first slice

**Scope.** The rail item "Overlay" was a placeholder. It now has the designs, a live preview, what became of the overlay in the game and
the options every overlay has (overlay plan 6.1). It does not edit a design; how far it should go towards that is the owner's question.

**Modules.** `CapFrameX.UI`: `features/overlay`, `data-access/overlay-client.ts` and `overlay-contracts.ts`; the name dialog moved from the
comparison to `ui/dialog`, because features do not import each other; two event types in `bridge-events.ts`; the rail entry without a
capability. Service: the section `overlay` of the settings (`PersistedOverlaySettings`, `IOverlaySettings`), `OverlayCoordinator`,
`OverlayDesign`, the layout of a preview with `fullWidth` and `edge`.

**Decisions.**
- **Size and place became settings first**, since the view depends on it: the service took corner and margins from the design and
  had no way to set the size. 1.9 keeps them in its settings, and its import refuses a design with another corner than its editor writes. A
  copy made in 2.0 therefore stays a design 1.9 takes.
- **Choosing a design is not showing it.** The list is for looking; the game changes with "Show in game" alone.
- **The rail entry no longer waits for the capability `overlay`.** The Windows service has no overlay yet, but it has the
  designs and their previews. The view says why there is none.
- **The small screen places the design with the renderer's own rules** (`overlay-geometry.ts`: the resolution's scale in whole percent, its
  limits, a full-width design between the margins at its own edge). A full-width design is stretched there as a picture, since
  a preview is drawn at the design's own width.
- **The preview asks for the next picture once the last one is shown**, at most ten a second, and not while the window is hidden. A slow
  service gets fewer questions and no queue. It does not start by itself where the system asks for less motion.
- **A design file goes to the service as the text it is.** Read and written again by the page, a number could lose digits.
- `color-scheme` follows the chosen theme (`tokens.css`): the scroll bars and other parts the browser draws followed the system before,
  also with the other theme chosen in the application.

**Verification.**

| | Result |
|---|---|
| Service solutions | Linux 1,782 passed; Windows 1,484 passed, 6 skipped |
| Unit tests of the frontend, linter | 324 passed, clean |
| Browser tests of the view against answers of their own, in Edge | 26 passed: the designs, the preview, the overlay in the game, size and position, three looks at 1280 x 800 and 1024 x 640, the compact window, axe |
| Five faults put in on purpose | each found by the test about it |
| The other browser tests that answer the API themselves, four at a time | 247 of 248; "metrics are taken out and added" of the comparison failed once and passed six times out of six alone |
| The view with the published Linux service, through a tunnel, and vkcube on Intel | show, copy, show the copy, hide, delete: state, program, path and picture size as the service has them |
| The overlay's place in vkcube against the view's geometry, seven cases | within one pixel in six; the seventh is the Performance Strip, whose outlines begin 3 pixels inside its tiles |
| 34 shipped designs copied, exported through the view, read by 1.9's `OsdDesignDocument.FromJson` | all accepted, each equal to the original |
| The service ended and started again with the view open | the view says so and goes on by itself; the options are kept |
| What the moving preview costs the service (i5-12600HX, Capture Session, 1600 x 1000) | 16 % of a core at 8.7 pictures a second, 78 KB each; nothing with the view closed |

**Known gaps.** The Windows service was not started, so the view ran on Windows against the Linux service only. Nothing of this ran in a
game. The frontend does not listen for `capture.historyChanged`, which the capture store expects: a run that is added does not appear in the
open capture view by itself, going by the code. Found in passing, not tried and not changed.

## 2026-12-19 - Overlay designs of 2.0's own

**Scope.** 2.0 shipped the 34 designs of 1.9. It now ships 41: 28 of those revised, six unchanged, four new ones and three for Linux
(overlay plan 4.2). The owner asked for brighter, more colourful designs that hold up in gameplay videos, and for a style of their own
for Linux.

**Modules.** `scripts/OverlayDesigns` (builds the designs), `CapFrameX.Service.Shared/overlay-designs`,
`CapFrameX.Service.Linux/overlay-designs`, the `Content` items of both services, `OverlaySession` and `OverlayCoordinator`,
`OverlayPreviews`. In `CapFrameX.OSD`: Fira Mono and FreeType's `psnames`.

**Decisions.**
- **1.9's files are not touched.** 1.9 replaces unmodified copies in its users' libraries when its catalog changes, and its look is its own.
- **A revised design keeps its id and its name**: what was active stays active.
- **The designs are written by 1.9's own classes**, so 1.9 can import every one of them. 2.0 has no editor model of its own yet.
- **No plates behind the values of the Performance Strip, an outline instead** (the owner). The renderer has none, so the design draws
  each value twelve times dark and once in its colour.
- **1.x's row list is no longer shipped with the services.** Nothing read it.

**Found on the way and fixed.**
- **Another design began a new count of the frames.** For a second its frame rates were dashes, and the averages started over. The
  frames now go from one design to the next.
- **A reading the PC does not have was a white dash**, invisible on the light plates. The renderer draws it in the design's text
  colour, which now differs enough from every plate on which a reading is commonly missing.
- **Noto Sans CJK could not be opened on Linux**: FreeType lacked its module for such fonts. It came to light with Fira Mono.
- The sample PC of a preview ran "Windows 11" on Linux too. It now runs the system the service runs on.

**Verification.**

| | Result |
|---|---|
| Service solutions | Linux 1,786 passed; Windows 1,488 passed, 6 skipped |
| No text is cut off: the 35 designs with sample values at 100 %, with long names and four-digit frame rates at 110 and 150 %, against the same without clipping | equal to the pixel; a frame made too low on purpose is found |
| The 35 files read by 1.9's `OsdDesignDocument.FromJson` | all |
| All 41 designs one after the other in a running vkcube, on the Intel and on the NVIDIA GPU | 82 of 82 drawn, none refused |
| A window 1900 pixels wide | the strip's outline keeps its width |
| Dashes against their plates, measured in all 35 designs without any reading | 2.1 : 1 or more, but for the frame time on the dark plates of SPECTRUM and Capture Session, which is missing only until the first frames, and the clock of TILING, which is always there |
| The overlay view with the published Linux service | 41 designs with pictures, in both themes |

**Known gaps.** Not seen in a game, and not in a recorded video: the check for videos was a still picture behind the designs, encoded
at 360p and 0.5 Mbit/s. Windows drew the designs as previews only; its service was not started. The readings of the development
PC lack the core types, the GPU's memory modules and the CPU's power, so those tiles were seen with sample values alone.

## 2026-12-19 - The tile editor, slice E1: arranging

**Scope.** The owner decided that the overlay view becomes a full tile editor like 1.9's. Section 6.4 of the overlay plan has the
architecture, six slices and the list of 1.9's functions; this is the first slice. A design of the user's can be opened, its tiles
moved, resized, ordered, copied, removed, locked and labelled, with the grid, the magnet and the guides of 1.9, undo, and saving.

**Modules.** OSD repository: `CapFrameX.OSD.Design` (1.9's editing model for `net11.0`) and `DesignParity`. Here: `CapFrameX.Service.OverlayEditor`,
the port `IOverlayEditor`, `OverlayEditorController`, the capability `overlay.editor`, previews of an editing session; in the frontend
`features/overlay/editor` and `data-access/overlay-editor-client.ts`.

**Decisions.**
- **One model for both programs.** 1.9's files are compiled a second time, without WPF, instead of being written again. They
  took a handful of value types and no change to a rule. One file was divided: what `OsdLocalization.cs` had for XAML is now in
  `OsdLocalizationMarkup.cs`, in the same assembly.
- **The service edits, the browser points.** The browser asks where a tile in the hand lands and draws the answer. One request at a time,
  the newest position next.
- **Sessions in the service** with a revision per change. They survive a reload and a look at another view, and two windows share one.
- **Entering a container moved from E4 to E1**: 16 of the 41 shipped designs are one container, and 22 more are one with a picture or two.
  Such a design opens inside it.
- **A build without the OSD sources takes the built library** from `external/CapFrameX.OSD-prebuilt`, which the owner let in on the same day.
  Without either it has no editor and says so; the tests of the editor are skipped there.

**Fixed in passing**, found by the session that checks this work: "Hide in game" is also offered while another design is looked at; the notice
that the service does not answer goes away when it answers again; ADWAITA keeps a gap between "Average" and four digits; the frontend
hears `capture.historyChanged`.

**Verification.**

| | Result |
|---|---|
| Service solutions | Linux 1,808 passed; Windows 1,510 passed, 6 skipped |
| Unit tests of the frontend, linter | 340 passed, clean |
| Browser tests of the editor against a service of their own, in Edge | 17, three times side by side: passed |
| The other browser tests that answer the API themselves | 274 passed |
| The model against 1.9's assembly (`DesignParity`): 69 design files, 2,760 made-up edits of 22 sorts | no difference in a byte; 515 edits refused by both in the same words |
| The gestures against 1.9's window: 2,010 moves, copies, resizes, nudges, duplicates and removals in all 69 files | the same landing places, guides and files; a minimum width wrong by one unit on purpose is found |
| All 41 shipped designs copied, edited eight times each, saved by the Linux service, read by 1.9's model | all read, and written again the same |
| What an edit costs on the Linux PC (i5-12600HX) | 23 ms in the middle, 49 ms for 95 of 100; the answer while dragging 7.5 ms through a tunnel |
| vkcube with the overlay while its design is edited | nothing changes before saving; the saved design is there at the next look, two seconds later; saving took 46 ms |
| A build without the OSD sources, with the library | all tests as above, none of the editor's skipped; the library against the signed Controls of 1.9.3: the same 2,760 edits, no difference |
| A build with neither | builds; 17 tests skipped, the API says why there is no editor |

A race the browser tests found: Escape pressed while a dropped tile was on its way to the service was swallowed. It now leaves the container.

**Known gaps.** The Windows service was not started, so the editor ran in a browser on Windows against the Linux service only, and not in
the desktop host. No game. Flow designs, which none of the shipped ones is, were only edited in tests. An unsaved session ends with the service (E6). The
comparison with 1.9's window was a program for this one check and is not in the repositories.

## 2026-12-19 - The tile editor, slice E2: content and look

**Scope.** The second slice of section 6.4 of the overlay plan: the inspector of a single tile. Its kind, its reading, texts, unit, decimals and
range, number format and second reading, sizes and alignment, spacing, the shape of bars and gauges, icons, the fit of a picture, its
colours; font and tile opacity of the design.

**Modules.** `OverlaySources` (`Service.Application`) with `GET /api/overlay/sources`; `EditingSession.Content.cs`; in the tile's data `editable`,
`reading`, `secondReading` and `colors`, in the document's `fontFamily`, `tileOpacity` and `palette`; the operations `resetColors` and
`copyStyle`. In the frontend `color-field`, `reading-picker` and `tile-fields` under `features/overlay/editor`, and a new `tile-inspector`. The OSD
repository did not change, so the built library is still the one of the first slice.

**Decisions.**
- **The service says which fields a tile has.** The page knows what they are called and which control they get.
- **A reading is bound by its meaning where it has one**, so a design made here fits another PC. Sensors are offered with a search or on
  demand: the Linux PC has 96 of them, and 58 readings by meaning, 12 of which nothing there delivers.
- **The sensors are only asked for when an edit changes a reading or a kind.** Everything else works while the service still looks for the hardware.
- **A label nobody wrote.** A design holds the key of the reading there ("gpuLoad") as long as the label is not drawn. The page shows the name of the
  reading instead, and writes it when the label begins to be drawn. 1.9 shows the key.
- **A gauge in a tile too small for it** is refused with the size it needs. The renderer draws none below 16 pixels and only says that it does
  not accept the design; 1.9 does not take such a step either.
- **Deleting a profile ends its editing session.** The next profile of the same name got the same ID, and with it the old session.

**Verification.**

| | Result |
|---|---|
| Every test project of both service solutions | 2,071 passed, 6 skipped (the capture tests that need a real PresentMon) |
| The overlay tests with the built library instead of the OSD sources | 221 passed, none skipped |
| Unit tests of the frontend, linter | 348 passed, clean |
| Browser tests that answer the API themselves, in Edge | 27 of the editor (10 of them new), 26 of the overlay view, 248 others: passed |
| The inspector against 1.9's window: 2,040 changes of fields in 34 designs | the same files. In 280 of them with a gauge the renderer was asked too: it refuses exactly the 10 the service refuses |
| The gestures of the first slice again | 272, no difference |
| All 41 shipped designs: 697 edits of content through the Linux service, saved, read by 1.9's model and by the signed Controls of 1.9.3 | all read and written again the same; 46 edits refused, with a reason: 41 named a reading that does not exist, 2 a field the tile does not have, 3 the small gauge |
| What such an edit costs on the Linux PC (i5-12600HX), through a tunnel | 36 ms in the middle, 63 ms for 95 of 100 |
| vkcube with the overlay while its design is edited: another reading, a text, a gauge, a second reading, colours, the font | nothing changes before saving; the saved design is there at the next look, two seconds later, and gone again after undo and save; saving took 182 ms |

**Known gaps.** As for the first slice: the Windows service and the desktop host were not run, and no game. The font is typed or taken from four
names; a list of the installed ones is in slice E5. The series of a chart, its lines and the fields of a run history come with E5, pictures, new
tiles and the palette with E3, group tiles and several selected tiles with E4. The comparison with 1.9's window was again a program for
this one check.

## 2026-12-19 - The tile editor, slice E3: adding

**Scope.** The third slice of section 6.4 of the overlay plan: the palette with tiles, ready-made ones, readings, sensors and groups of cores, by a
click or dragged into the picture; a reading dropped on a tile; pictures from files; a new design, empty or from a template.

**Modules.** `EditingSession.Adding.cs` and `DesignTemplates.cs` in `Service.OverlayEditor`; the groups of `OverlaySources`; the operations `addTile` and
`bindTile`, the gesture `add`, the field `dataUri`; `GET /api/overlay/editor/templates`, `template` for a new profile and `templateId` for a
preview. In the frontend `tile-sidebar`, `tile-palette` and `picture` under `features/overlay/editor`, and `new-overlay-dialog`. The OSD repository
did not change.

**Decisions.**
- **The left side shows the tiles there are, or those that can be added.** One click adds at the first free place of the level being edited, which
  also serves the keyboard; 1.9 wants a double click.
- **A group of cores is written by its role**, so a design made here fits another processor.
- **A reading dropped on a picture or a text becomes a tile of its own.** 1.9 does nothing then, and in most of 2.0's designs a picture lies
  behind everything.
- **Dropped into a container, a new tile is caught by the tiles in it.** 1.9 only rounds to the grid there.
- **An empty container can be entered.**
- **What does not fit says so**: a container that is too small, with its size, and a design that would exceed 1 MB, with the reason.

**Fixed in passing.**
- **E-cores were missing in the groups of a processor with threads on its P-cores only.** A P-core is named with its thread and an E-core
  without, and a processor with any named thread lost all the others. The E-core tiles of shipped designs stayed empty on such a PC, the
  Linux PC here among them.

**Found in 1.9, not changed:** a group of bars (the loads of the cores) that is dragged from its palette into the preview is always refused
with "Every canvas tile needs a position and size."; adding it with a double click works. 2.0 takes both.

**Verification.**

| | Result |
|---|---|
| Every test project of both service solutions | 2,080 passed, 6 skipped (the capture tests that need a real PresentMon) |
| The overlay tests with the built library instead of the OSD sources | 230 passed, none skipped |
| Unit tests of the frontend, linter | 353 passed, clean |
| Browser tests that answer the API themselves, in Edge | 40 of the editor (13 of them new), 26 of the overlay view, 248 others: passed |
| Adding against 1.9's window: 408 tiles of 16 kinds at every level of 34 designs, half of them dropped | the same landing places, guides and files; 70 refused by both; 11 groups of bars that only 2.0 takes |
| The gestures and the inspector again | 272 and 850, no difference |
| Every template and 11 shipped designs, filled with 503 new tiles through the Linux service, saved, read by 1.9's model and by the signed Controls of 1.9.3 | all 77 read and written again the same; two badges refused for the 1 MB |
| What adding a tile costs on the Linux PC (i5-12600HX), through a tunnel | 21 ms in the middle, 70 ms for 95 of 100; the answer while dragging 6 ms |
| vkcube with the overlay while a design is built from nothing: banner, gauges, charts, both sorts of cores, a container | nothing changes before saving; the saved design is there at the next look, the E-cores with values |

The browser tests found that a quick pointer left an item of the palette before the drag began, and nothing happened.

**Known gaps.** As before: the Windows service and the desktop host were not run, and no game. Dropping a file was tested with events the browser
made itself, not with a file manager. Existing tiles cannot be dragged into a container or out of one, and group tiles have no fields of their own
yet: both are slice E4. The comparison with 1.9's window was again a program for this one check.

## 2026-12-19 - The comparison with 1.9's designer is a program of its own

**Scope.** The slices E1 to E3 of the tile editor were compared with 1.9's window by programs that lay in no repository. The session that checks
this work could not repeat that. And the bug found in 1.9 with slice E3 is fixed.

**Modules.** `CapFrameX.EditorParity` in `CapFrameX.Service.Windows/tools`, with a README. It sees the internals of `Service.OverlayEditor`. In
the OSD repository `PlaceCanvasItem` of `OsdEditorControl.Canvas.cs`: `5d80907` on `claude/osd-bar-group-drop`, cut from `main` for 1.9, and the
same as `260d9a8` on `claude/osd-canvas` for 2.0.

**Decisions.**
- **The program lives here and not beside `DesignParity`**, because it needs the service, which the OSD repository does not know. It is in no
  solution: it needs WPF and the private sources.
- **It works at every level of a design.** The gestures of the first slice were compared at the outer level only.
- **Small gauges are the one exception it makes**, and it asks the renderer about each.

**The bug in 1.9.** A group of bars dragged from the palette into the preview was refused, because its bars were laid out before the tile had a
place. A new one gets its place and its natural size first now. All other tiles are placed as before. A build of 1.9 gets the fix with a new
`CapFrameX.OSD.Controls.dll`; the one in `external/CapFrameX.OSD-prebuilt` is still that of 1.9.3.

**Verification.**

| | Result |
|---|---|
| `EditorParity` over the 34 designs of 1.9 | 261 gestures, 636 changes of fields, 408 additions: no difference. Groups of bars are taken by both |
| Three faults put into the service (a minimum width, a label, the range of gigabytes) | all found, the third one after the program had learned to add a gauge with a chosen reading |
| The editor demo's `--verify`, on the 1.9 line and on the 2.0 line | passed, 1,835 checks on the 1.9 line; the new one fails without the fix |
| The 1.9 suite with Controls built from the fix, without the `Integration` category | 4,128 of 4,128 passed |

**Known gaps.** The mouse itself was not used in 1.9's window: the checks call what its drop handler calls. 1.9 was not started.

## 2026-12-19 - The tile editor: designs saved on Linux, and a list that stayed open

**Scope.** Two findings of the session that checks this work, from its check of slice E3.

**Modules.** `EditingSession`, `OverlayEditorSessions` (Service.OverlayEditor), `OverlayProfiles` (Service.Application), `reading-picker.ts` and
`color-field.ts` (CapFrameX.UI).

**The limit of 1 MB.** The model counts the line ends of the platform it runs on. On Linux a design was a byte per line smaller, so the service
there saved designs just below the limit that 1.9 and a service on Windows refuse to open.

- **The service writes the line ends of Windows on every platform**, as 1.9 does, and counts them. It does so in one place, through which every
  design goes that a session keeps, compares, saves or hands on. A design saved on Linux before opens as it did, counts as unchanged, and gets the
  new line ends with the next save; one that is larger than 1 MB with them cannot be edited on Linux any more either. The model itself stays as it
  is, so the built library needs no update.
- **A profile that is only renamed is written as 1.9 writes it**: the same line ends, and the same form for letters like ü, which was another
  one before.
- **The size is asked again for the text that is written.** It was asked for the text that came. A design in one line fitted, was written with line
  breaks under its new name, was then larger than 1 MB, and was gone from the list.
- **A name that makes the design too large is said** when the editor saves or takes a step back, and is no error of the service any more.

**The list of readings** stayed open when a click outside came before the page had drawn it: Angular puts it on the page with the next refresh, and
only then something listens for such a click. It took a busy page, so one browser test failed now and then. The list and the window of the
colours, which had the same gap, are now on the page before the click that opens them has ended.

**Verification.**

| | Result |
|---|---|
| Every test project of both service solutions, on Windows | 2,083 passed, 6 skipped (the capture tests that need a real PresentMon) |
| The overlay tests with the built library instead of the OSD sources | 233 passed, none skipped |
| The shared tests on the Linux PC itself | 577: 570 passed, 6 skipped, 1 failed, which reads `overlay-templates` from a checkout that is not there |
| The two new tests of the line ends on Linux, without the fix | both fail |
| 9 designs filled with pictures of random bytes up to the last one that fits, by the Linux service | saved 0 to 5 bytes below the limit; all opened by the signed Controls of 1.9.3 and written again the same byte for byte. The file of the finding is refused by it |
| `EditorParity` | 261 gestures, 636 changes of fields, 408 additions: no difference |
| Unit tests of the frontend, linter | 353 passed, clean |
| Browser tests that answer the API themselves, in Edge | 41 of the editor, 26 of the overlay view, 248 others: passed |
| The unstable test, the new one and the one of the colours, 12 times each | 36 passed. The new one fails without the fix |

**Known gaps.** The service tests run on Linux only when somebody copies them there. As before: the Windows service and the desktop host were not
run, and no game.

## 2026-12-19 - The tile editor, slice E4: containers, groups, several tiles

**Scope.** The fourth slice of section 6.4 of the overlay plan: several selected tiles, making, trimming and filling containers, the inspector of a
group of readings with its members, and tiles taken out of another overlay.

**Modules.** `Service.OverlayEditor`: `EditingSession.Containers.cs` and `.Groups.cs` (new), `.Gestures.cs`, `.Operations.cs`, `.Content.cs`,
`OverlayEditorSessions`; `Service.Application`: `OverlaySources.GroupNameOf`; `Service.Api`: `GET /api/overlay/editor/contents/{overlayId}`.
CapFrameX.UI: `group-members.ts`, `other-overlay-dialog.ts` (new), `editor-store.ts`, `tile-layer.ts`, `tile-list.ts`, `tile-inspector.ts`,
`tile-fields.ts`. `CapFrameX.EditorParity`: the parts `containers` and `groups`. The editing model itself did not change, so the built library in
`external/CapFrameX.OSD-prebuilt` stays.

**Decisions.**
- **The pointer moves all that is selected.** 1.9 moves the tile under it and leaves the others; the arrow keys move all in both. Whether a press
  becomes a drag shows only when the pointer moves, so a click with Ctrl, or on one of several, counts when the button is let go.
- **Into a container by dragging a tile over it, out of it over the way back above the list**, as in 1.9. What is dragged lands where its outline is
  in there too. The same without a pointer: "Lies in" in the inspector, and two buttons below the list.
- **A tile that goes into a container loses the design's background and spacing** unless somebody chose them, as in 1.9; one that comes out of a
  container in another container keeps what it has.
- **A choice of the editor goes with the edit.** Whether a container scales what it holds is in no design and in no session.
- **How the bars of a group lie is said by the service**, with the numbers of rows that fit. The page has no arithmetic of its own for it.
- **"Add missing ones" instead of 1.9's "Refresh"**: a shipped design has as many cores as the processor it was drawn for. A group 1.9 saved names
  the sensors of one PC; it says so and can be given the readings every PC has.
- **The tiles of another overlay are those saved there last**, also where it is being edited.

**Found on the way.** A refused edit left another of the selected tiles as the one whose fields are shown. A colour that was typed quickly after
another one could be sent twice.

**Verification.**

| | Result |
|---|---|
| Every test project of both service solutions, on Windows | 2,091 passed, 6 skipped (the capture tests that need a real PresentMon) |
| The overlay tests with the built library instead of the OSD sources | 241 passed, none skipped |
| The shared tests on the Linux PC itself | 585: 578 passed, 6 skipped, 1 failed, which reads `overlay-templates` from a checkout that is not there |
| `EditorParity`: several tiles, containers and other designs | 312 steps, no difference |
| `EditorParity`: groups | 721 steps, no difference |
| `EditorParity`: gestures, fields, adding | 261, 636 and 408 steps, no difference |
| Three faults put into the service (the background inside a container, the thread of a core, the height after a refresh) | all found |
| 58 designs (every shipped one, 17 templates) changed with 867 edits of this slice through the Linux service | all saved; opened by the signed Controls of 1.9.3 and written again the same byte for byte |
| What an edit costs there, through a tunnel, with designs of up to 64 tiles | 20 to 50 ms in the middle, up to 110 ms for 95 of 100 |
| vkcube with the overlay while a design is edited | nothing changes before saving; then the cores of this PC, a heatmap and clocks in a container and the tiles of another overlay are there |
| Unit tests of the frontend, linter | 358 passed, clean |
| Browser tests that answer the API themselves, in Edge | 51 of the editor (10 of them new) and 26 of the overlay view passed; of 248 others 247, and one that is unstable, see below |

**Known gaps.** As before: the Windows service and the desktop host were not run, and no game. The order of drawing and "Duplicate" take one tile,
as in 1.9. `comparison.spec.ts` "metrics are taken out and added" fails about once in twelve runs, also alone: it looks at the last request of any
kind where it means the last analysis. It belongs to the comparison view and was left as it is.

## 2026-12-19 - A dialog has the focus at once

**Scope.** A browser test of the overlay view that failed six times out of twelve, found by the session that checks this work.

**Modules.** `ui/dialog/dialog.ts` (`openDialog`, new) and everything that opens a dialog: `name-dialog.ts`, `new-overlay-dialog.ts`,
`other-overlay-dialog.ts`, `record-editor.ts`.

**The fault.** The CDK moves the focus into a dialog when the page is drawn the next time. A key that came before went to the button that had opened
the dialog: Enter pressed twice opened two prompts, one over the other, and the answer to the upper one left the lower one standing. `openDialog`
has the page drawn right behind the handler that opens the dialog, before any further event. Not within it: a menu gives the focus back to its
button in there, and took it out of the dialog again in a first attempt. It takes the place of `dialog.open` with `DIALOG_OPTIONS`, so no dialog is
opened without it. The same cause as the lists of the tile editor that stayed open.

**Verification.** The test passed 15 of 15; it now also checks that the prompt has the focus
right behind the click, and another one that a dialog opened from a menu has it. 358 unit tests, linter
clean. Browser tests that answer the API themselves, in Edge: 325, all passed (51 of the
tile editor, 26 of the overlay view, 248 others).

**Known gaps.** None known.

## 2026-12-19 - The fields of the overlay editor keep what is typed

**Scope.** Findings of the session that checks this work, from its check of slice E4: a browser test that failed about every third time, and two
things to look at.

**Modules.** CapFrameX.UI: `typed-value.ts` (new) and the fields of `tile-inspector.ts`, `color-field.ts`, `group-members.ts` and
`overlay-placement.ts`. `Service.OverlayEditor`: `EditingSession.Readable`.

**The faults.**
- **What somebody typed was written over.** The answer to the last edit of a field put the value of the design into it, also while the next one was
  being typed. The field then held nothing new and sent nothing. `cxTypedValue` binds a field to a value and leaves it alone from the first key until it
  is sent or left.
- **A refused value made way for an old one.** The page put back what it had known when the field was left. Where the answer to the edit before it
  came later, the field showed the value before that, and the design had another one. It shows now what the design has by then.

The margins of the overlay's place had both as well.

**And two texts.** A refusal names the limit without the tolerance of the check, and says in words where nothing is between
the limits (section 6.4 of the plan). A long caption of a colour, such as
"Legend and core types" of a heatmap, goes into a second line.

**Verification.**

| | Result |
|---|---|
| The test that failed, and a new one that holds the answer back while a number, a label and a colour are typed, 15 times each | 30 passed. The new one fails without the change |
| Every test project of both service solutions, on Windows | 2,092 passed, 6 skipped; the 242 of the overlay once more after the last wording |
| `EditorParity`, all five parts | 261, 636, 408, 312 and 721 steps, no difference |
| Unit tests of the frontend, linter | 362 passed, clean |
| Browser tests that answer the API themselves, in Edge | 326: 52 of the tile editor, 26 of the overlay view, 248 others, all passed |

**Known gaps.** The fields of other views were not changed.

## 2026-12-19 - The fifth slice of the tile editor: charts, run histories, the design itself

**Scope.** Slice E5 of the overlay plan (section 6.4), on the owner's word: charts with their lines and thresholds, run histories, and what belongs to
a design as a whole - size, scale, spacings, full width and edge, fitting it to its tiles, designs that arrange their tiles themselves, the wish for a
pixel orbit, and the fonts of this PC as a list.

**Modules.**
- `Service.OverlayEditor`: `EditingSession.Charts.cs` and `.Design.cs` (new), `.Content.cs`. Operations `addChartLine`, `updateChartLine`,
  `removeChartLine`, `fitCanvas`; further fields of `setDocument` and `updateTile`.
- `Service.Core`: the port `IOverlayFonts`. `Service.Windows.Platform`: `DirectWriteFonts`. `Service.Linux.Overlay`: `EmbeddedOverlayFonts`.
  `Service.Application`: `OverlayFonts`, behind `GET /api/overlay/fonts`.
- CapFrameX.UI: the inspector has two sides, "Tile" and "Design" (`editor-inspector.ts`, `design-inspector.ts`); `chart-lines.ts`, `font-picker.ts`,
  `slider-field.ts`. The list of the reading picker is a part of its own (`list-picker.ts`), which the fonts use too.
- `EditorParity`: the parts `charts` and `design`, and the gallery's designs, which arrange their tiles themselves.

**Decisions.**
- **The list of fonts is the renderer's, not the system's.** On Linux the overlay draws five fonts it brings along and its stand-in for Segoe UI for every
  other name, so a list of what is installed there would promise what nobody sees. On Windows it is DirectWrite's, whose families differ from those of
  GDI and the registry ("Segoe UI Semibold" is none).
- **What is refused is not offered.** The service says what a line of a chart can be beside the others, and the page shows only that.
- **A design smaller than its tiles** is refused with how far they reach. 1.9 names the limits of a tile nobody touched.
- **The name of a line** can be written, for which 1.9's window has no field. One nobody wrote follows its line, also where a counted frame rate
  becomes another series: 1.9 (`OsdChartLine.IsDefaultLabel`) takes "FPS (counted)" for a name somebody wrote and leaves it. Its code was not changed.

**Verification.**

| | Result |
|---|---|
| `EditorParity`, all seven parts; `fields`, `charts` and `design` also with 59 designs of the gallery | 261, 1,929, 408, 312, 721, 4,305 and 1,412 steps, no difference. Two deliberate faults were found |
| Every test project of both service solutions, on Windows | 2,100 passed, 6 skipped. The 249 of the overlay pass with the built library as well, in a copy without the private sources |
| 63 designs (41 shipped, 22 templates) on the Linux PC, 1,439 edits | all saved; the signed library of 1.9.3 opens all 63 and writes each the same byte for byte. An edit takes 24 to 37 ms (middle), 63 ms (95 %) |
| The shared tests of the service on the Linux PC | 593, of which one needs the repository and fails there, 6 skipped |
| By hand in Edge against the Linux service: a new chart with a threshold and another line, a design of a given size, scale, font and edge, one in columns | taken, saved, and what is refused goes back with the reason |
| The fonts of the list on Linux | five different pictures; "Ubuntu" and "DejaVu Sans" look like Segoe UI |
| `vkcube` on Linux: a strip at the bottom edge gets a threshold, grid lines, a run history, another font and the top edge, then its own width | the game shows each after saving, and nothing before |
| Unit tests of the frontend, linter | 370 passed, clean |
| Browser tests that answer the API themselves, in Edge | 333: 59 of the tile editor, 26 of the overlay view, 248 others, all passed |

**Known gaps.**
- 2.0 does not move the overlay by the pixel orbit. The page says so.
- A run history that gets more rows moves the tiles below it, as in 1.9. A picture that lies behind it, as in the new "Capture Session", keeps its height.
- Not run: the Windows service, the desktop host, a real game. The list of fonts on Windows was only asked by a test.

## 2026-12-20 - The sixth slice of the tile editor: designs of other PCs, live readings, unsaved edits

**Scope.** Slice E6 of the overlay plan (section 6.4), on the owner's word, and with it the last one: an import that fits a design to this PC, the preview
with what this PC reads, and unsaved edits that outlive the service. The editor's languages were in this slice too and are moved to milestone M5, where the
interface gets its own: it has none so far.

**Modules.**
- `Service.Application`: `OverlayTransfer.cs` (what here stands for the readings of another PC), `DesignHardware.cs` (what a design says about that PC),
  `OverlayLiveReadings.cs`; `OverlayReadings` hands what it knows on when the keys change; `OverlayBinding` and `OverlaySources` say more about a sensor's name.
- `Service.OverlayEditor`: `EditingSession.Transfer.cs` (what that does to the tiles), `DraftStore.cs`, `OverlayEditorSessions`.
- `Service.Api`: `POST /api/overlay/import`, `fit` of a new profile, `live` of a preview with the header `CapFrameX-Preview-Game`.
- CapFrameX.UI: `import-dialog.ts`, `preview-readings.ts`, `overlay-stage.ts` (Sample, Stress, This PC in place of the switch "Stress values").
- `EditorParity`: the part `import` (`Imports.cs`, `Machines.cs`), with 1.9's import linked from `source`.

**Decisions.**
- **1.9's rules say which sensor stands for which; how it is written is 2.0's way**: by its meaning where it has one. So a design fits the next PC too, and a
  reading with a meaning is found on a card of another maker, where 1.9 leaves it empty. The plan names what else follows.
- **The page asks before it imports only where there is something to say**, and offers the file as it is beside the fitted one.
- **An edit is written to the disk at once**, not after a pause: a service that crashes asks nobody. It takes no time worth measuring.
- **Nothing is made up in the live preview.** Without a game the charts are empty. Sample frames beside real temperatures would look like a measurement.

**Two faults found on the way.** The name of a sensor with a slash in it was cut ("Tdie)" for "CPU Package (Tctl/Tdie)"), and a group that 1.9 wrote was called
"Readings": 1.9 writes the device twice into its key. And one only the real service showed: a browser hides a header of its own making from a page of another
origin unless the service names it, so the page never heard of the game. The stubbed tests could not see that; a test of the endpoint does now.

**Verification.**

| | Result |
|---|---|
| `EditorParity`, part `import`: 2,730 designs between 13 made-up PCs - every sensor and every group of cores of each, and the shipped designs bound to each | every reading is the sensor 1.9 chooses, or one of the four cases the plan and the README name. Two deliberate faults were found |
| `EditorParity`, the other seven parts | 261, 1,929, 408, 312, 721, 4,305 and 1,412 steps, no difference |
| Every test project of both service solutions, on Windows | 2,135 passed, 6 skipped. The 282 of the overlay pass with the built library as well, in a copy without the private sources |
| The shared tests of the service on the Linux PC | 626, of which one needs the repository and fails there, 6 skipped |
| By hand in Edge against the Linux service: "Panther Lake - Arc Aurora", which names the sensors of a Core Ultra X7 with Arc graphics, on a Core i5-12600HX with an RTX A2000 | imported for this PC: the processor, the memory and the card of the game are read, the P-cores are 8 in place of 4, and what stays empty is named |
| The preview with the readings of that PC, without a game, with `vkcube`, and after it | its temperatures, loads and clocks; its frame rate and frame times with the game; empty and said so without. 28 pictures in 3 s, 25 ms each (middle), as with sample readings |
| The service killed (`kill -9`) while the editor was open, and started again | the page goes on with the edit that was not saved, takes the next one and saves it |
| An edit with the file it writes, on the Linux PC | 33 ms (middle) for the largest shipped design (780 KB), 8 ms for the smallest |
| Unit tests of the frontend, linter | 372 passed, clean |
| Browser tests that answer the API themselves, in Edge | 337: 59 of the tile editor, 30 of the overlay view, 248 others, all passed; one of the others, the accessibility of the light Windows look, only when it was repeated |

**Known gaps.**
- A shipped design that is shown, or copied, keeps its number of cores: "FUSION" shows the first cores of a larger processor. 1.9 lays such a group out again whenever it
  shows one. The import does it now, showing and copying do not (OSD plan 4.3). Closed the same day, by the next entry.
- The steps back are gone after a restart of the service.
- A reading that no meaning stands for stays empty on a card of another maker, as in 1.9.
- Not run: the Windows service, the desktop host, a real game.

## 2026-12-20 - Groups of CPU cores are laid out where a design is shown

**Scope.** The owner's decision on slice E6: "Es muss generisch bleiben, wenn das Profile allgemein funktioniert oder zumindest Gruppen abbildet." A design says
"the E-cores", and how many this processor has is settled when it is shown, no longer written into the file by the import. It closes the gap the slice had named:
a shipped design showed the number of cores its file holds.

**Modules.**
- `Service.Application`: `OverlayShownDesigns.cs` (a design as this PC shows it, and the port `IOverlayCoreLayout`); `OverlayCoordinator` and `OverlaySession` (the
  game), `OverlayPreviews`; `OverlayDesign` keeps its file where it has such groups; `OverlayTransfer` makes a group of another PC its role and nothing more.
- `Service.OverlayEditor`: `EditingSession.Cores.cs` (the layout, with the model of 1.9's designer); a session tells the design as its profile has it from what
  it looks like here.
- `OverlayImportDto` has no `groups` any more, and the page's dialog no section for them.
- `EditorParity`: the part `cores` (`Cores.cs`), with 1.9's `OverlayRuntimeSourceBinder` linked from `source`.
- `overlay-designs/RTX-50-Core-FUSION-RPL.json`.

**Decisions.**
- **One layout for the game, the preview and the editor**, by 1.9's model and not by a third copy of its rules.
- **Opening a design writes nothing.** A session is unsaved only once something was edited, and saving one without an edit keeps the profile's text. After an edit
  the file has the cores of this PC in its groups, as a start; the next PC lays them out again.
- **In the game nobody waits.** A design is shown as it was saved until the sensors are known, then once more. A preview and the editor wait, and only for a design with
  such groups; that is the first question for the hardware, which may take seconds.
- **A group on a card stays in its frame**, which 1.9 does not have. With 1.9's rule the comparison of the numbers was clean and the pictures were not: on a
  Core i9-14900K the second row of bars hung below the card, and the tiles below left theirs. 2.0's designs draw a card as a picture, and no picture grows. The bars
  now share the width and the height they had, down to 3 units wide. 1.9's own designs have no tile behind a group, so nothing changes for them.
- **The import takes a group whose cores this processor has not**, too. It is written by its role and said to be empty here; on the next PC it may not be.

**Unsaved edits, two faults of the slice before.** A profile that became a file the editor does not open, while the service was away, kept its edits from coming back; they do
now, and saving asks before it writes over that file. A file among the unsaved edits that holds none was warned about with every start; it is put aside as `.damaged` and said once.

**Two faults found on the way.** "FUSION RPL" had room for 14 of its 16 P-threads in a row and cut off the other two, on every PC; its bars are 7 wide now and stand in
one. And the device of a group was said to be missing on a PC with a processor of another maker, though its cores are shown.

**Verification.**

| | Result |
|---|---|
| `EditorParity`, new part `cores`: 1.9's `OverlayRuntimeSourceBinder` beside the new layout, on 13 made-up PCs | the designs of 1.9 and its gallery: 468 pictures, the same to a millionth of a unit. 2.0's own designs: 481 pictures, of which 143 have groups on cards; there every tile keeps its frame, the bars fit and the cores are 1.9's |
| The same, part `import` | 2,730 designs, no difference but for the cases the README names; the file keeps the cores, names and places of a group. In 1,899 every group has the cores it has in 1.9, and there the picture is the same to the last digit: every frame, every bar |
| `EditorParity`, the other seven parts | 261, 1,929, 408, 312, 721, 4,305 and 1,412 steps, no difference |
| Four deliberate faults | cores of a wrong type and groups that outgrow their card were found by `cores`, room made for hidden cores by `import`, bars in more rows than needed by a test of the service |
| The 41 shipped designs through the import, on three processors | the same text each time |
| Pictures of the six kinds of shipped designs with cores for a Core i5-12600HX, a Core i9-14900K, 52 cores, 32 and 128 threads | looked at; every card whole |
| Every test project of both service solutions, on Windows | 2,148 passed, 6 skipped. The 294 of the overlay pass with the built library as well, in a copy without the private sources |
| The shared tests of the service on the Linux PC, with its renderer | 636 of 638; the other two need the repository |
| The published service there (Core i5-12600HX: 8 P-threads, 8 E-cores) | all 41 designs through the import unchanged; "FUSION ARL" with 8 and 8 bars in the preview, in the editor and, with live values, in `vkcube`; the profile's file as before. The first preview that asks for the hardware takes 0.4 s, the next ones 60 to 80 ms, and the sleeping RTX A2000 stays asleep |
| "FUSION ARL", "Panther Lake", "FUSION Ryzen" in `vkcube`, one after the other, read back from its frames | 8 + 8, 8 + 8 and four empty LP-E-cores, 16; every card whole. After `kill -9` of the service the new one had the same picture 3 s after the old one went, drawn once: the sensors are known before it finds the program |
| In Edge against that service: 1.9's "Panther Lake", which names its PC's sensors | imported without changing the number of cores; shown and edited with 8 P-threads in two rows as after 1.9's import, the outline of the selection on the picture; nothing unsaved before the first edit |
| Unit tests of the frontend, linter | 372 passed, clean |
| Browser tests that answer the API themselves, in Edge | 336 of 337 passed: 59 of the tile editor, 30 of the overlay view, 247 others. The frame rate of the record list is 55 where 58 is asked for (`library.spec.ts:19`), and so it is with the commit before this one, three times each |

**Known gaps.**
- A group of numbers or a heatmap on a card still grows out of it on a larger processor. No shipped design has one.
- The reading list of the editor offers the sensor of this PC also where a meaning exists, and writes it. Decided and closed the same day, by the last entry of it.
- Not run: the Windows service, the desktop host, a real game. That the overlay is drawn once more when the sensors are found was only seen in tests, on an
  overlay that records what it is told: on the Linux PC they are found first.

## 2026-12-20 - What marks a tile in the editor lies around it

**Scope.** In the check of slice E5 the last column of a run history looked cut off at the edge of its tile, seen with Fira Mono in "Capture Session".

**Cause.** Nothing is cut by the renderer. The table ends at the edge of its tile, and the glyphs of every font that comes with it end before their advance does. The same design with and
without the clip of its tile, in four fonts and 13 zoom levels, differs in no pixel of the text. But the editor drew the outline of the selected tile 2 px inside it, and the handle for its
width reached 6 px in. 2.0's own designs give their tiles no padding, so the first and the last letters lay under that, in any font; the wide letters of Fira Mono showed it most.

**Change.** `tile-layer.ts`: the outlines of the selected and of the pointed-at tile lie around it, and the two handles reach in by 1 px. The renderer and its libraries are as before.

**Verification.** By hand in Edge against the Linux service, before and after: the whole table can be read while it is selected. A browser test holds the outline outside. Browser tests
in Edge: 60 of the tile editor, 30 of the overlay view, 80 of the pages that name the overlay. All passed; 372 unit tests, linter clean. The frame rate of the
comparison chart (`comparison-gate.spec.ts`) could not be judged: the browser of the development PC drew 30 frames per second on an empty page then. It had passed an hour before, without this change.

## 2026-12-20 - The tile editor loses no click and no key on a busy PC

**Scope.** Two browser tests of the editor failed while the PC was busy. Both had found the page losing something, and a user with a slow service would lose it too.

**Causes and changes.**
- **A click while a moved tile is being saved did nothing.** The layer keeps the tile in its hand until the service has answered, and turned down whatever was pressed
  meanwhile; the arrow keys, Delete and a double click as well. `tile-layer.ts` now keeps all of it, in its order, and does it once the answer is there: the answer brings the new
  places and says what is selected, so doing it earlier would be undone by it.
- **The first key after a list was opened went to the button.** The lists of readings and fonts moved the focus into their search a moment later (`setTimeout`), as the dialogs had done
  until 2026-12-19. `list-picker.ts` moves it with the click.
- A third test failed the same way and was wrong itself: it filled in "Width of ..." of whatever tile was shown, and met the field of the tile before. It names its tile now.

**Verification.** The two tests twelve times each on six workers: 6 of 24 failed before and none of 24 after, nor any of twelve of a new one that holds an answer back and clicks, drags and
presses a key meanwhile. The 61 tests of the editor three times on six workers: 183 passed. 30 of the overlay view, 372 unit tests and the linter passed. Of the 247
other browser tests, the gate of the comparison chart left out, 244 passed. Two that failed measure the frame rate, and the browser of the development PC drew 30 frames per second on an
empty page at that time. The third, `report.spec.ts:150`, reads the table right behind a click, before the page is drawn again: at 30 frames per second it fails each time, and waiting for the
order makes it pass. It is left as it is here and reported to the track of the report.

## 2026-12-20 - A chosen sensor is written by its meaning

**Scope.** The owner's decision on the reading list ("Ja, schließen"): a sensor of this PC that a reading by its meaning stands for is written as that reading when somebody chooses
it, as the import does. Before, "CPU Total" - the name 1.9 taught everybody - put `sensor:12th Gen Intel Core i5-12600HX/load/CPU Total` into the file, and the design was one for that PC.

**Modules.** `OverlaySources` says for each sensor which meaning reads it here (`OverlaySourceDto.Meaning`); `EditingSession.SourceOf`, the one place every choice goes through, writes
that. `reading-picker.ts` and `tile-palette.ts` say it beside the sensor: "CPU Total - as CPU load, %".

**Decisions.**
- **In the service and not in the page**, so it holds for a tile, its second reading, the palette, a reading dropped on a tile and whoever uses the API.
- **The sensor stays in the list.** Whoever looks for it finds it under its device, reads what the design gets, and sees that name in the tile afterwards.
- **A meaning is of the card the game runs on.** With two graphics cards in the PC a sensor of one is therefore something else and stays what it is. The import asks whether the *design* reads two
  cards; here it is the PC, since somebody picks one card out of those it has.
- **Only in the same unit**, so that no tile shows megabytes as gigabytes.
- `EditorParity` names it as the fifth thing the service does differently on purpose.

**Verification.**

| | Result |
|---|---|
| Every sensor of a made-up PC, chosen there and read by a design of another PC that is imported there | the same key both times, 11 sensors |
| Every test project of both service solutions, on Windows | 2,152 passed, 6 skipped. The 298 of the overlay pass with the built library as well |
| `EditorParity`, all parts but `import` | no difference |
| In Edge against the Linux service (Core i5-12600HX, UHD 770 and RTX A2000) | 7 of 96 sensors have a meaning, none of them of the two cards. "CPU Total" from the list and from the palette is `cpuLoad`, and the tile says "CPU load"; "GPU Core" of the RTX A2000 stays its sensor |
| Unit tests, linter; browser tests of the editor and the overlay view | 374 passed, clean; 91 passed |

## 2026-12-20 - Hotkeys on Linux, read inside the game

**Scope.** Step 1 of section 6 of the Linux plan (phase L4): the service's hotkeys work on Linux while the game has the focus, in X11 windows - Proton games among them - and in Wayland
windows, with nothing from the compositor. Before, the Linux service had no hotkey at all.

**Modules.** Native: `capframex_protocol.h` (hotkeys, presses, state, the features in the welcome), `daemon/server.c`, and in the capture layer `keys.c`, `keys_x11.c`,
`keys_wayland.c`, `hotkeys.c`, with the surfaces of the program in `layer.c`; `tools/cfx-hotkeys.py` shows it without the service. Service: `Hotkeys/LayerHotkeyBackend.cs`,
`LinuxKeys.cs` and `ILayerHotkeys.cs`, `DaemonLayerLink`, `Program.cs`. Shared: `IHotkeyBackend` got `AcceptsRegistrations` and `Name`, which `CaptureHotkeys` and
`CaptureCapabilities` use; nothing changes for Windows. CapFrameX.OSD has the new copy of the header.

**Decisions** (reasons in the plan, 6.1).
- The capture layer reads the keys, not the overlay's.
- Protocol version 2 stays. The additions are announced, so every older part beside a newer one still captures, and the service says which of them is too old for hotkeys.
- Only processes a client subscribed to are told hotkeys; the others do nothing for them.
- On X11 the layer asks the server for keys only while its program has the focus. The plan had said that under XWayland keys only arrive then; they arrive while any X11 window has it.
- Events and not a polled key state, so that no press is lost between two frames.
- Nothing is grabbed. The game gets the key too, unlike with `RegisterHotKey` on Windows.

**Verification.**

| | Result |
|---|---|
| Native tests on the Linux PC (13), the same with sanitizers (12), as a 32-bit build (8) | passed |
| Changing one rule at a time: 47 in the layer and the daemon, 10 on the service's side | a test failed each time; one change was missed at first and has its check now |
| Every test project of both service solutions on Windows | 2,211 passed, 6 skipped |
| Live on the Linux PC: both GPUs, X11 and Wayland, The Last Caretaker through Proton, the focus cases, a German layout, old parts beside new ones, the cost | the table in 6.1 of the plan. The game ran before the last change, which reports a window of an unknown kind; the cubes and the focus cases were run again after it |

A test that looked like a fault was none: after a restart of the daemon F11 did nothing, because the private service still had Ctrl+F9 from the run before.

**Known gaps.** Not checked: gamescope, a real X11 desktop session, AMD - the Linux PC has none of them - and games with anti-cheat. With two games running the press does not choose its
game (the target rules do, as on Windows). The settings page does not show the capability's reason. The daemon and the layer installed on the Linux PC are from before this; hotkeys work
there once both are installed again.

## 2026-12-20 - Four findings of the second Linux PC

**Scope.** A third session ran the Linux parts unchanged on `linuxpc-2` (CachyOS, KDE Plasma 6.8 on Wayland, RX 9070 XT with RADV, gamescope 3.17). Its four findings,
on the owner's word, here; details in 6.2 of the Linux plan and 5.1 of the OSD plan.

**Changes.**
- **Overlay, format 58** (`A2R10G10B10`) on the compute route: CapFrameX.OSD `vk_compositor.cpp`, `composite_rgb10a2.comp`. The route knew the packed 10-bit format with red
  first only. Windows compiles the same code; the 1.9 line has it too, and nothing was ported.
- **gamescope:** below gamescope's layer the capture layer looks for the X11 window of its process (X-Resource, else `_NET_WM_PID`) and reads the keys there
  (`keys.c`, `keys_x11.c`, `keys_wayland.c`); a Wayland program in gamescope keeps the Wayland way. The plan
  puts a package's manifests in `/etc/vulkan/implicit_layer.d`, before gamescope's.
- **Present mode per present** (vkd3d-proton): `layer.c` reads `VkSwapchainPresentModeInfoKHR` and tells the daemon of a change at most four times a second.
- **F11 in the game:** the owner chose another default on Linux and a note. In the game F11 with any modifier switched it to a window, F10, Scroll Lock and
  Pause did nothing; F10 is the Linux default (`IHotkeyBackend.DefaultCaptureGesture`, taken by `SettingsStore`), and the capability `hotkeys.reachTheGame` gives
  the settings page and the capture view their note. Windows stays as it was.
- Smaller: a gcc 16 warning of the daemon, a cast in `vk_compositor.cpp`, the overlay's link test in 32 bit.

**Verification.**

| | Result |
|---|---|
| Native tests of the capture tree, on both PCs | 14 passed on each (13 before, and `layer_present_mode`, which drives the built layer as the Vulkan loader does) |
| `layer_present_mode` against the layer of the last commit | fails twice: the mode stayed FIFO |
| Overlay on RADV and on the first PC | see the OSD plan, 5.1 |
| gamescope on the RX 9070 XT, five orders and kinds of program | F11 twice, two presses and a capture each; below gamescope's layer none before |
| `modes-live` with the capture layer | the daemon announced FIFO throughout before, every change after |
| First PC: hotkeys with X11 and Wayland windows on both GPUs, OSD tests (85), window cases | 4 of 4 presses; passed; see the OSD plan |
| CapFrameX.OSD's Windows layer | compiles, not run |
| Every test project of both service solutions on Windows; the UI's unit tests, linter and the browser tests of the settings and the capture view | 2,216 passed, 6 skipped; 374 passed, clean; 70 passed |
| The service on the RX 9070 XT, fresh settings | capture hotkey F10, `hotkeys.reachTheGame` listed; F10 starts a capture in an X11 and a Wayland window, F11 does nothing |
| The game on the RX 9070 XT (the owner's yes) | the process list reads IMMEDIATE at 484 FPS; the candidates for the default as in 6.2; settings, launch options and save games as before |

**Known gaps.** Which other games use F10. HDR10 in format 58, a Windows game with format 58
from a compute-only queue, and an X11 program in gamescope without X-Resource and without `_NET_WM_PID` were not run; such a program would get no keys while the capability says available.

## 2026-12-20 - The package power of a Ryzen on Linux

**Scope.** The first AMD processor under the Linux telemetry: a Ryzen 7 9800X3D on the second test
PC (`linuxpc-2`, CachyOS, kernel 7.3.9). Without the telemetry helper REDLINE's Ryzen tile showed a
dash for the power, which is what the source does when it may not read the RAPL counters. The
question was whether the helper's way works on AMD and gives the kernel's number, and what else of
the RAPL code is wrong on AMD.

**Found on the machine.** The powercap zones `package-0` and `core`, both `0400 root`; perf's
`power` PMU with `energy-pkg` alone; beside it `power_core` with `energy-core` per core (kernel
6.14); no processor power in hwmon. The helper of `release/2.0.0`, run as its units run it (transient
`systemd-run` units with the lines of the packaging's `.in` files, nothing installed), listed the
package and nothing else, as a dynamic user with `CAP_PERFMON` alone, and the service then lists
"CPU Package" (`/amdcpu/0/power/0`, logged by default) with no change to the code.

**What was wrong.** The `core` zone is not the cores' power on AMD: the kernel's RAPL driver reads
AMD's per-core energy register (0xC001029A) on the package's first CPU, so the zone counts that core
alone. It equalled perf's `power_core` counter of core 1 to the milliwatt in every run, 0.08 W while
core 3 drew 6.4 W. Where the service may read powercap (as root, or with a relaxed permission) it
offered that as "CPU Cores".

**Modules.** `RaplReader` leaves an AMD (or Hygon) processor's core zone out and says why in its
remarks. Tests: the AMD desktop of `Machines` has the 9800X3D's processor and power counters now
(the zones, `power` with `energy-pkg` alone, `power_core`; graphics, drives and board stay made up);
`AmdDesktopTests` pin the package as the one power with readable counters, with the helper and
without it, and the files the low-level probe reads; the NVIDIA desktop (a Ryzen 9 5900X) lists no
"CPU Cores" any more, and its test that a domain is measured from its first read moved to the Intel
laptop; `helper_test.py` has the Ryzen's PMUs: a catalogue of the package alone, nothing of
`power_core` opened.

**Verification.**

| | Result |
|---|---|
| Before the fix | three tests failed: the AMD catalogue with readable counters, the new core-zone test, the NVIDIA desktop's catalogue (each listed "CPU Cores"); the helper and reason tests passed as they were |
| Both service solutions on Windows | Linux: 1,901 passed, 6 skipped (546 of them the Linux tests); Windows: 1,602 passed, 12 skipped |
| The helper's tests on `linuxpc-2` | `helper_test.py` all passed; with an `energy-cores` event added to the Ryzen machine the new test failed |
| Without the helper | no CPU power, the reason "CPU package power needs the telemetry helper (capframex-telemetry-helper), which is not installed: the kernel lets only root read the RAPL energy counters ...", the tile a dash, `cpuPower` unbound, no CPU power in a record |
| The helper against the kernel | root's powercap read at the helper's grid points, 1 s: idle 20.01 W, 16 threads 99.34 W, one thread 39.42 and 29.75 W, both threads of one core 31.98 W, the helper +0.001 to +0.005 % in every case |
| The service against the kernel | API history +0.06 % (134 reads, the first 2 empty); a 12 s capture +0.05 % (48 of 48 reads); REDLINE's tile 35 W idle and 111 W under load against 33.4 and 111.0 W |
| The probe as root | before the fix "CPU Package" and "CPU Cores", after "CPU Package" alone |
| The machine afterwards | units, socket and the `/run` copy removed; no module loaded, no permission or sysctl changed |

**Known gaps.** The cores' own powers (Windows' "Core #1 (SMU)" and on) through `power_core`, which
needs nothing but `CAP_PERFMON`, are not built. No reference beside the RAPL register was at hand.
The register's wrap at 65.5 kJ was not seen in a run. A change of the read spacing loses one
interval of the helper (its grid starts over); the sensor hub keeps its spacing. The helper is not
installed on that PC for good, by the owner's decision of the same day ("Nein, nur Test"); how a
package installs it is open. Details: Linux
service plan 5.1 ("Stage 1 on the first AMD machine") and validation plan 6b.

## 2026-12-22 - An edit changes a capture file's field and nothing else

**Scope.** `RecordFileWriter`, `RecordStore` and their tests.

**Problem.** An edit (comment, game name, hardware) read the capture into the session model and wrote
the model back. The model reads only what it knows, so every field a later CapFrameX had added was
deleted: a new comment on a capture of 1.9.4 cost it `FrameWarpDetected` and `FrameWarpStatus`.

**Decision.** `RecordFileWriter.EditAsync` sets the edited fields in the file's JSON; `Apply` on the
model is gone. Writing a new capture (`SaveAsync`) is unchanged.

**Verification.**

| | Result |
|---|---|
| A file with unknown fields, `"NaN"`, a date and numbers at full precision | the text differs in the comment alone (new test) |
| Copies of 12 real captures, 1.7.7 to 1.9.0 | 12 of 12 with the same values everywhere but the comment; the former way changed 10 of them (it added empty fields, such as `DeviceName` and `LayerIndex`) |
| Tests of the four projects that use it | 72, 151, 236 and 645 passed |

**Known gaps.** Captures written by the .NET Framework builds (up to 1.8.x) spell some numbers with
more digits than needed (`0.051348600000000008`); an edit writes the shorter spelling of the same value.

## 2026-12-22 - release/1.9.4 up to 4eb591c9 in the 2.0 line, PresentMon 2.6.1 and Reflex Frame Warp in the service

**Scope.** The merge of `release/1.9.4` (68 commits since `94b7213b`), the Windows service's hardware
copy, and what of 1.9.4 a merge does not bring to the services.

**What the services needed.**
- Hardware copy: `MemoryGroup.cs` and `PawnIoMemorySMBusTransport.cs` (page 0 of the DDR4 SPD), through
  `sync-hardware-copy.py apply`.
- PresentMon: the service ran upstream 2.5.1. It now ships 1.9.4's `CX-PresentMon-2.6.1-x64.exe`, linked
  from `source/CapFrameX.PresentMonInterface`, so there is one copy to update and sign; the service's own
  folder is gone. The command line gained `--write_frame_warp`.
- Frame Warp: `PCLFrameWarpDetected` becomes `FrameSample.FrameWarpDetected` and the source flag
  `FrameMetrics.FrameWarp`. A record carries `FrameWarpDetected` and `FrameWarpStatus` as 1.9.4 writes
  them, an aggregate too. Designs read it as `frameWarp` ("Reflex Frame Warp"), also under 1.9.4's name
  `metric/OnlineFrameWarp`, with 1.9.4's rule: one warped frame decides the last second. The Linux layer
  has no such markers, so the reading is not available there.

**What they did not need.** The web server's access rules, MCP, the login, BENCHLAB, the links and the time
server: the service has its own guard (loopback, host, origin and token on every request) or no such part.
The hook changes wait in `source/` for the Windows overlay (W9).

**Prebuilt OSD.** All DLLs are builds of OSD `86f092c` (`claude/osd-canvas`), which merges OSD `main`
(`46405cf`) into its 2.0 line. Before, the core of 1.9.4 lacked the functions of the 2.0 previews and the core
of 2.0 those of the classic rows; this one has both.

**Verification.**

| | Result |
|---|---|
| Both service solutions | build; 2,226 tests passed, 6 skipped, every test project once |
| `sync-hardware-copy.py check` | 0 files in which the copy is not the library |
| The desktop application from the merged tree with the new prebuilt OSD | builds; `CapFrameX.Test` without `Integration`: 4,273 of 4,276 passed |
| The three that failed, all in `PackageSignatureTest` | they take the bundled PresentMon as a signed sample, and 1.9.4's build is unsigned |
| OSD `86f092c` from a clean copy, repeated here | core, hook and layer build for x64 and x86; 129 of 129 native tests passed |

**Known gaps.**
- PresentMon 2.6.1 ran in the service later that day (the entry on Intel and Radeon cards below), with vkcube
  only: no capture was made and no game with Frame Warp was at hand.
- The executable is 1.9.4's unsigned local build, and the OSD DLLs are unsigned; a release has to sign them.
- The merged OSD was not built or run on Linux yet: no Linux PC was in reach.
- The record's Frame Warp status is not shown in the user interface yet.

## 2026-12-22 - W9.1 and W9.2: the Windows service reaches the game through the Vulkan layer

**Scope.** `CapFrameX.Service.Windows.Overlay` (new), its tests, `Test-OverlayInVkcube.ps1`, the composition root of the Windows
service, `OverlayCoordinator.RestoreAsync` and `OverlayRestore`. Plan: Windows service plan 5.1.

**Modules.**
- The RTSS helper that had the name moved to `CapFrameX.Service.Windows.RtssDataProvider`, unchanged. The service's installer names paths from before
  the move of the services (`..\CapFrameX.Service.Overlay`) and did not build before this either; W2 rewrites it.
- `WindowsOverlayBackend` publishes design, values, place and options through 1.9's channels; `IInGameRenderer` is who draws, here
  `VulkanLayerRenderer`. 20 files of 1.9 are linked from `source/`; none was changed.
- Layer and manifest of both bitnesses lie in `vulkan` beside the service. `LayerRegistration` reads the registry and says what is wrong; it
  registers nothing.
- The log lines of 1.9's files reach the service's log (`HostLogSink`), those of the hardware library with them, which went nowhere before.
- A remembered design that cannot be shown when the service starts is tried again every 5 s, on Linux too.

**Decisions.** The order of show and hide, the design that waits for its values, no heartbeat of the backend's own, the owner of the `Global\` names and
the way to give them to a 1.9 that starts: plan 5.1, "Rules the code of W9.1 follows". Different from the plan of the same day: each slice links the
files it uses instead of all 42 at once, and `HookOverlayManager` waits for W9.3, because its constructor arms the early injection of
the profile catalog.

**Verification.**

| | Result |
|---|---|
| `CapFrameX.Service.Windows.Overlay.Tests` | 46 passed, 2 only on request; mappings and events have names of the tests' own, read back by the layouts of the native readers |
| Do they notice | withdrawing before the hide, showing before the publication and hiding for 1.9 each fail the tests meant for them |
| vkcube (x64) through the backend, without administrator rights | AQUALINE at the top right, hidden, shown again, the Performance Strip across the width at the bottom, the end; seen on pictures of the frames below our layer. The staged layer loads before the registered one of an installed 1.9 |
| The 32-bit layer in a 32-bit host | the same steps passed |
| A program without the layer | told apart after 3 s |
| Both service solutions | build; every test project once: 2,271 passed, 14 skipped |
| The desktop application | builds |
| `Test-OverlayInVkcube.ps1 -CheckOnly` | the service builds into its own folder and vkcube loads the staged layer from there |

**The run through the elevated service** (`Test-OverlayInVkcube.ps1`, the same day, Intel Arc B390): every step passed. The `Global\` names were
created, PresentMon's process list named vkcube as the target, AQUALINE was drawn by the layer in the unelevated vkcube, hidden, shown again and
ended, and the service stopped when asked. Frame rates and the CPU's load, temperature and power were live. Its pictures showed two things:

- *The GPU's load, temperature, clock and memory were empty and its power read 0 W.* `CapFrameX.IGCL.dll` was not staged with the service; settled in the next entry.
- *After the overlay was shown again, the frame rates were missing for at least two seconds.* Showing it began a new count of the frames, on Linux as well;
  1.x goes on counting while its overlay is hidden. The layer is not the cause: in vkcube it drew every new value within about ten frames. Why it took longer
  than the one second to the next refresh was not found out; that PresentMon hands its rows over in waves is a guess. What changed:
  the count begins with the frames the capture keeps for its archive (up to 500), where the frames of the target went on arriving, as they do while a
  capture hotkey is registered (`CaptureOrchestrator.AddFrameListener`, `recentOf`). Otherwise it begins anew as before. Unit-tested; the script now
  measures the time to the first frame rate, and that run is still to be made.

**Known gaps.** 1.9 beside the running service is unverified, and no game was used. A design the layer refuses is not reported on Windows.

## 2026-12-22 - The Windows service reads Intel and Radeon cards

**Scope.** `CapFrameX.Service.Windows.Telemetry.csproj`.

**Problem.** The first run of the elevated service with an overlay (`Test-OverlayInVkcube.ps1`, W9.2) showed
dashes for the graphics card of the development laptop (Arc B390). `CapFrameX.IGCL.dll`, `CapFrameX.ADLX.dll` and
`CapFrameX.Hwinfo.dll` were not beside the service: the copies of these projects under `CapFrameX.Service.Windows/native`
are copied into a folder of the former project layout, and nothing said that they were missing.

**Decision.** The service takes the DLLs of `source/CapFrameX.IGCL`, `.ADLX` and `.Hwinfo`, whose managed side it has
since 2026-12-18. The copies under `native/` are behind them (IGCL by about 1,400 changed lines) and are used by nobody but the
old installer draft. A build without the DLLs names them in a message.

**Verification.** On the laptop without administrator rights: 85 sensors and 1 of the graphics card before, 90 and 6 after, clock and
load with values. The Windows service's tests passed (252 and 6 skipped). The elevated run also was the first of PresentMon 2.6.1 in
the service: it found vkcube, and its frame rate was in the overlay.

**Known gaps.** "GPU Power" read 0 W on that laptop, also with administrator rights, but then without these DLLs;
not compared with 1.9. No Radeon was at hand. `native/` and the installer's references to it go with W2.

## 2026-12-22 - W9.3: the Windows service reaches games with Direct3D 11 and 12 through the hook

**Scope.** `CapFrameX.Service.Windows.Overlay` (`InGameRenderer` and its parts), its tests, `Test-OverlayInVkcube.ps1`, the delivery path `hook` in the
contract and the overlay view; OSD `50633ce`. Plan: Windows service plan 5.1.

**Modules.**
- `InGameRenderer` puts 1.9's `HookOverlayManager` behind the backend; 33 more files are linked from `source/`, none was changed. It replaces
  `VulkanLayerRenderer`: the manager judges Vulkan games, too.
- `FrameRowFeed` turns the frames of the target into the manager's rows, one per runtime. `LateEntry` keeps the hook out of a running game with another
  overlay in it. `HookStatusWords` and `VulkanLayerWords` say what became of the overlay.
- Hook DLLs of both bitnesses lie in `hook` beside the service. What the hook learns lies in `OverlayHook` below the folder for settings, not in 1.9's file.
- OSD: the hook follows the life of `CapFrameX.Service.Windows.exe` as well. `cfx_present_host` is a Direct3D 11 or 12 program without anything of CapFrameX.

**Decisions.** One judge per game, the manager's life, the hook while the overlay is switched off, games that run already, 1.9 before and after the
service, and the learned profiles: plan 5.1, "One judge per game" and "The hook and its CapFrameX".

**Found on the way.**
- The hook would have slept in every game of the service, since it looked for a program named `CapFrameX.exe`. No test with the native test names can show
  that: there a process is its own host.
- `Test-OverlayInVkcube.ps1` activated the design before it pinned the target. With the hook, the service could have injected it into whatever program was the
  target until then. It pins first now.

**Verification.** Without administrator rights, on the laptop (Intel Arc B390):

| | Result |
|---|---|
| The hook in `cfx_present_host`, Direct3D 11 and 12, 64 and 32 bit (`HookHostTests`) | 7 passed: AQUALINE drawn, hidden, the Performance Strip, ended, a second design beside the resident hook, left to a second manager in the place of 1.x, taken back; the program ends by itself with exit code 0. 25 pictures of its windows, looked at |
| Another build's hook in the game | the second one stays out of the way, the first draws for both |
| A second start | begins with the learned way, which the first verified; the hook had come in while the overlay was switched off |
| A hook that finds no program it knows | is named after 8 s |
| The host's name, with the real check instead of the test names | asleep without the service's name, awake with it, in all four combinations |
| Unit tests of the overlay project | 64 passed, those that open programs only on request; five planted faults (the end hides, frames read while switched off, a row per frame, a resident hook overlooked, 1.9's folder) each failed a test |
| vkcube through the new renderer (`VkcubeTests`) | 2 passed |
| Native tests of the hook | 39 of 39 per bitness |
| Both service solutions | build; every test project once: 2,289 passed, 18 skipped |
| The desktop application, with the native sensor DLLs | builds |
| The folder of injected copies | 1.9's copies were put back; same content |

**The run through the elevated service** (`Test-OverlayInVkcube.ps1 -Direct3D d3d12`, the same evening at `1f6ad6ab` with the hooks of `50633ce`): 12 of 12 steps
passed. With the `Global\` names, PresentMon 2.6.1 and the hook's real check of its program: found and pinned, injected into this one process, the way "vendor-aware"
verified and learned, drawn, hidden, shown again with 60 FPS 218 ms after the answer (the frame rates that were missing for two seconds in the run of W9.2), ended, the
service stopped. The first design took 1.8 s to be accepted, every later call 6 to 18 ms. The readings of the graphics card were missing because the native
sensor DLLs were not built in that copy.

**Known gaps.** No game was used. Not run elevated: Direct3D 11, the 32-bit hook and the watch for starting games (WMI) with the early
injection it is for. The prebuilt hooks were replaced by builds of `50633ce` after this, with the owner's consent; `HookHostTests` passed
with them as they are shipped. They are unsigned. Early injection, a changed stage and the texts for frame generation were not reached by a run, only by unit tests of 1.9 and of the texts.

## 2026-12-22 - W9.4: charts of display times in the game, and the frames read once

**Scope.** `CapFrameX.Service.Windows.Overlay` (`FrameRing`, `FrameRowFeed`), `IOverlayBackend.OnFrame` and `OverlayCoordinator` (shared), their tests,
`Test-OverlayInVkcube.ps1`; OSD `43e20bb`. Plan: Windows service plan 5.1, "The frames come once" and "Charts of display times".

**Modules.**
- `FrameRing` writes PresentMon's frames of the target into 1.9's ring for a design that draws display times, and the metrics header tells the hook and the layer to
  draw from it, with 1.9's delay.
- The backend hears of the frames through `IOverlayBackend.OnFrame`, which the coordinator ties to the capture's one subscription. The renderer's own
  subscription of W9.3, with its limit of 30 s and the look at a hidden target, is gone.
- OSD: the ring has a test name (`Local\CfxOsdFrametimesV1_Test`), as the other channels have. Until then a test host read the ring of a running
  CapFrameX, and no test without administrator rights could write it.

**A gap of W9.3 closed.** Nothing noticed when the manager got a game that `LateEntry` keeps the hook out of; only the words for it were checked.
`InGameRendererTests` looks at the manager's own target now: barred, let in once something of CapFrameX is inside, and across changes of the target.

**Verification.** Without administrator rights, on the laptop (Intel Arc B390); the frames are made up as PresentMon delivers them, every eighth late on the
display and the next one early, which no renderer can see by itself:

| | Result |
|---|---|
| A line of display times in `cfx_present_host`, Direct3D 11 and 12, 64 and 32 bit | drawn with that pattern, gone while hidden, over the whole chart right after it was shown again; 12 pictures |
| The same in vkcube, by the layer | the same |
| The same with hooks from before `43e20bb`, which do not know the test name | no line, so the test sees the ring and nothing else |
| Unit tests of the overlay project | 74 passed, those that open programs only on request; four planted faults (the ring ends with a hide, goes on in the next game, no delay, lines of a chart overlooked) and the one of W9.3 each failed a test |
| One subscription | a shared test: every frame once, across a change of design and a hide, none without a design; a second listener planted failed it |
| Native tests at `43e20bb` | hook 39 of 39 and layer 13 of 13 per bitness |
| Both service solutions | build; every test project once: 2,300 passed, 20 skipped. An editor test (`Edits_come_back_when_the_design_became_one_the_editor_does_not_open`) failed once in a run of everything and passed in 60 more; why is not known |
| The desktop application | builds |

**Known gaps.** Display times of the real PresentMon were not in the ring yet: that takes administrator rights (`Test-OverlayInVkcube.ps1 -DisplayTimes`, also with
`-Direct3D`). No shipped design draws display times. The tests of the ring need hooks and layers of `43e20bb`; the prebuilt ones are older, and
work the same outside of tests.

## 2026-12-22 - W9.5: the overlay in a window above the game

**Scope.** `CapFrameX.Service.Windows.Overlay` (`HookFreeRenderer` and its parts, the choice of the way in `WindowsOverlayBackend`), the service's manifest,
`Warning` in the state of the overlay (shared, view), tests, `Test-OverlayInVkcube.ps1 -Direct3D d3d9`; OSD `ad513d1`. Plan: Windows service plan 5.1, "The window above
the game".

**Modules.**
- `HookFreeRenderer` drives `OsdHost` as 1.9's `OsdOverlayBridge` does, for one target and a scene. `OsdWindow` is the thin layer over `OsdHost`, so that a test can
  take its place. `GameDisplay` finds the display a game is on, `DominantPresentMode` how it gets there, `SceneSeries` what the charts of a scene draw (for the
  ring of W9.4 as well).
- The backend chooses between the game and the window, and changes while a game runs.
- `OverlayDeliveryPaths.HookFree`, `OverlayBackendState.Warning` and `OverlayStateDto.Warning` are new; the overlay view names the way and shows the warning.
- OSD: `cfx_present_host` shows Direct3D 9, too. No DLL changed.

**Found on the way.**
- The service did not say that it knows scaled displays. Without that, Windows makes a window of 380 pixels 475 wide on this laptop (125 %), measured.
- A scene sets the place of the window back to the design's. A noted window did not show that, the real one did: it stood at 40, 40 instead of where it was wanted.
- The service runs with the server garbage collector, 1.9 with the workstation one. That was suspected to disturb the drawing thread, and does not.

**Verification.** Without administrator rights, on the laptop (Intel Arc B390, 125 %); PresentMon's frames are made up:

| | Result |
|---|---|
| The window above `cfx_present_host` as the screen shows both: Direct3D 9 in 64 and 32 bit by itself, Direct3D 11 where it was chosen | 3 passed, 12 pictures: 900 pixels of the design are 900 on the screen, gone while hidden, the chart full 0.7 s after it was shown again, gone with the design |
| Above vkcube with the layer loaded | on the screen, and not in the game's own picture |
| Hook tests after the change (`HookHostTests`) | 11 passed |
| Unit tests of the overlay project | 88 passed, those that open programs only on request; six planted faults (a window for a reason that may pass, values every time, always cloaked, the design's place kept, gone with a hide, drawn in the game as well) each failed a test |
| The drawing thread, 23 s each, twice per mode | workstation: longest gap 101 and 106 ms, pauses 61 and 65 ms, 98 MB private; server: 101 to 110 ms, 37 and 39 ms, 133 and 138 MB |
| Both service solutions | build; every test project once: 2,315 passed, 22 skipped |
| The desktop application | builds; the view's two files pass the linter and the template compiler |

**Known gaps.** No game was used. That a game keeps its plane below the window, and hides without lost pictures by the empty frame, was measured for 1.9 and not
here: the test programs run in a window, which Windows composes anyway. A Direct3D 9 game in exclusive fullscreen was not tried; Windows usually shows no other window above one. One display
only was at hand. Nobody can choose the window yet (W9.6). 1.9's own summaries of the drawing thread were in no log on this PC; its mode was measured with the
service's code instead.

## 2026-12-22 - W9.6: where the overlay is drawn as a setting, what the game upscales with, and the walk for OLED screens

**Scope.** The overlay's port, settings and coordinator (shared), `WindowsOverlayBackend`, `GET /api/overlay/ways`, the overlay view, tests, and
`Test-OverlayInVkcube.ps1`, which changes the way while the program runs. The window tests of W9.5 were repaired. Plan: Windows service plan 5.1, the three parts marked W9.6.

**Modules.**
- `OverlayOptions` carries the way and the display beside size and place; `IOverlayBackend` says which ways, displays and readings of the game it has. The members have
  answers of their own, so the Linux backend did not change.
- `PersistedOverlaySettings` has `delivery` and `display`. `OverlayCoordinator` knows "off", places the overlay (`PlaceAsync`) and asks the backend for what only the
  game can tell.
- `GameTechnology`, `PcDisplays` (Windows); `cx-overlay-way` (the card "Where it is drawn").

**Decisions.**
- The window goes to another display as it is. In W9.5 another display was another window, which comes and goes for nothing.
- With the window chosen the game is not examined for an anti-cheat, since nothing of CapFrameX goes into it.
- Off does not end the design. "Switch off" in the view does, as before.

**Found on the way.**
- A picture of the screen shows whatever lies there. A test of W9.5 photographed a browser above the test program. It now looks at who owns the screen in a grid of 20 pixels
  before and after the picture, and fails without taking one.
- In a run of all window tests in one process the pictures of the hook tests came out at 80 % on the display at 125 %: one of the tests made the whole
  process aware of scaled displays, which the programs are not. It is aware from its start now, as the service is, and each picture says for its moment how it
  counts. Without that the program fills 0.80 of its picture, with it 1.00, measured.
- The editor said that this version only keeps the wish for the OLED walk. It says what it does now.
- The walk was a place early or late where a step fell on a full millisecond: the PC's clock has more digits than a `double`. It is counted in whole numbers.

**Verification.** First without a window, since the PC was in use, then the tests that open some:

| | Result |
|---|---|
| Both service solutions, the parity tool of the editor | build |
| Every test project once | 2,330 passed, 23 skipped (11 of them open programs) |
| Eight planted faults (no walk, off keeps the scene, the game's keys always bound, a missing way accepted, a display that is gone, the hook beside the window, frame generation always on, the way not taken over) | each failed a test |
| View | 375 unit tests, linter, build; browser tests without a window: 37 of the overlay view, 62 of the editor |
| `HookHostTests`, `VkcubeTests` and `HookFreeWindowTests` in one process, without administrator rights | 20 of 20 passed. In the pictures a change of the way takes the overlay out of the program into the window and back, with the one hook that stayed in it |

**With administrator rights** (`Test-OverlayInVkcube.ps1`, the shipped DLLs, the real PresentMon), later on the same day:

| | Result |
|---|---|
| vkcube through the layer | every step: drawn, hidden, shown with a frame rate 34 ms after the answer, into the window, off, back in the game |
| Our program with Direct3D 9 | every step. PresentMon calls it `D3D9`, and the window stands in by itself. In three spans of 10 s no stall, no slow tick, the longest gap 101 ms at a period of 100 ms |
| Our program with Direct3D 12, a chart of display times | every step, in the third run: the hook draws, 100 of the last 100 frames in the ring have a display time, the ring goes on while hidden, the way changes, names and sensors are in the first values after a show |

- The program with Direct3D 9 ended while Windows asked for the confirmation, which takes its device away. The script starts the Direct3D programs after that now.
- In the first two runs with Direct3D 12 only 4, then 1 of the last 100 frames had a display time. In the second nothing of the program's window could be seen, though the script had
  put it in front of all others: Windows shows no picture of such a window. What was in the way is not known; a minimized window it was not. The program starts after the
  confirmation now, the script says what lies over its window, and in the third run all of it was seen.
- A run that stopped half-way ended with success as its exit code. It does not any more.
- The service replaced the copy of the hook that CapFrameX 1.9 had in the user's folder (`%LOCALAPPDATA%\CapFrameX\hook`), as 1.9 does with an older one. It was put back
  byte for byte by hand; the script does that by itself now, as the hook tests did before.
- An overlay that was shown again had dashes for names and sensors until the first read of the sensors was done (a picture of vkcube shows it): with "Show in game", another design,
  or after "off", not after a capture, which only hides it. Its session ended with the hide, and the next one began with nothing. Now the sensors are read once before the design goes
  out (`OverlayHeadStart`), where they are known already, for at most half a second. It holds for Linux as well. Values of the time before the hide are not shown. The price is
  the time of that read: 239 ms for one sensor of the processor here. Four faults planted there (nothing taken over, no names, the GPU forgotten, no bound) each failed a test.

**Known gaps.** After a change of the way a chart begins anew in the window. Back in the game it still has its old
frames and draws a straight line over the time between until that has scrolled out: the ring of PresentMon's frames is closed meanwhile. No game ran, so no reading of an upscaler or a
frame generation was seen from one here; the tests write the memory of the layer themselves, and 1.9's measurements stand for the rest. The displays are read when
the view opens, so one that is plugged in later is offered the next time. The walk on Linux uses the message of a changed setting and was not watched there.

## 2026-12-22 - The Performance Strip: units, one line for its values, and room below them

**Scope.** `strip()` in `scripts/OverlayDesigns/revisions.py`, the file it builds
(`CapFrameX.Service.Shared/overlay-designs/Performance-Strip.json`), `OverlayPresetsTests` and `OverlayPreviewRendererTests`.
1.9's strip (`overlay-templates`) is unchanged.

**Problem.** The owner saw the strip in a test program: the values on the right stood too close to the line of the wide chart
below them, and had no unit. Their frames even reached into that chart. Two flaws of the same kind: the large value stood
8 pixels higher than the small ones, and its name 3 pixels higher than theirs.

**Decisions.**
- **The names are tiles of their own.** The renderer puts a name as far below its value as the value is large, so values of two sizes
  and their names never share their lines. Apart from them, the names stand close under the values, and most of the new room
  comes from there. As text tiles they are semibold, where the name of a metric is regular.
- **The strip is 6 pixels higher**, 336 instead of 330, for the rest of the room. The small chart grows with the row.
- **"FPS" is the unit of the metric**, not a text beside it. 1.9's designer and its overlay replace an empty unit and leave this one, so it
  is never there twice. The renderer centres a unit beside its value, here as in every other design.
- **The outline has eight copies instead of twelve.** Seen at six times its size it is as smooth, and the strip has 56 tiles of the 64 1.9 takes.
- **The frames hold `8888.8 FPS`.** The renderer shrinks a wider value, and the copies of an outline have different paddings, so each would shrink
  by another share. At first the frames held `2348.6` only; the new test found it.

**Measured** at the design's own size, 1920 pixels wide, on pictures of the preview renderer:

| | Before | After |
|---|---|---|
| Letters of the names to the line of the chart | 7 px, 10 px under the large value | 29 px |
| Outline to that line | 4 px | 27 px |
| Lower edge of the values | 93, 93, 85 | 84, 84, 85 (one line; the round figures reach a pixel below it) |
| Lower edge of the names | 130, 130, 127 | 114, 114, 114 |
| Value to its name | 22 px, 27 px | 15 px |
| Right edge of values, names and the numbers at the chart | within 4 px | within 2 px |

**Verification.**

| | Result |
|---|---|
| Pictures 1280, 1920, 2560 and 3840 px wide, with two, three and four digits before the point | the same room and lines in each (20 px from the letters to the line at 1280, where the whole strip is smaller), nothing cut off, three and four digits equally high |
| 1.9's import | the file comes back byte for byte, 56 tiles, 83 KB. Its designer and its overlay bind the three values and show "FPS" once |
| Two new tests: units, no frame in a chart, room below; and on pictures at four sizes one line for values and names, nothing shrunk | fail with the former file, pass with the new one |
| Five planted faults (a unit missing, the values lower, a frame in the chart, a value off the line, narrow frames) | each failed a test |
| Every test project once, with the renderer's library; both service solutions | 2,344 passed, 17 skipped (11 open programs, 6 need administrator rights); both build |

**Known gaps.** The strip was not drawn in a program or a game, only by the preview renderer. For Linux the widths were computed with the font it
draws Bahnschrift with (`8888.8 FPS` fits with 4 % to spare); it was not drawn there. A reading that is missing for a moment is still
a white dash without its outline, since the renderer gives a dash the design's text colour whatever the tile says.

## 2026-12-22 - Grid lines that were missing with Direct3D 12

**Scope.** In `CapFrameX.OSD` (`claude/osd-canvas`, `b28b50f`): `cpu_chart_store` with its test, the Direct3D 12 host of the hook, the compositor and
the feeds of both Vulkan layers. Here: the two hooks and the two layers in `external/CapFrameX.OSD-prebuilt`, `HookHostTests`, `WindowPicture`.

**Problem.** In 3 of 8 pictures of the Performance Strip in our program with Direct3D 12 the wide chart had the numbers of its grid but not the lines. The
renderer's thread hands over a new panel first and the chart's copies over it about 3 ms later. A picture of the game in between uploaded the
new panel and laid the copies over the old one across it, background and all. The next copies rewrite only the rows of their curve, because everything
else equals the panel; it did not, and the old background stayed until a text changed. The saving of rows is from 2026-11-14, so 1.9 has the same fault.

**Decisions.**
- **After a new panel only the rows of the curve are written.** The texture is the panel then, so there is nothing else to write. That mends the fault where both
  Direct3D 12 and Vulkan have it, and is less work than before.
- **A curve that no copy reaches any more is covered by the panel.** Where a chart moved, shrank or went, its old curve would have stayed. The store says
  so, and the host uploads the panel once more for the same picture.
- **A picture that falls between the two still shows the old curve**, in its own rows and with their background, for that one picture. To avoid that too, a new
  panel would have to wait for its copies, in three hosts and with a way out for copies that never come. For one picture of a few milliseconds that is not worth it.
- **The tests in a window look at the grid now.** They counted drawn pixels only. The lines that run through the picture from side to side are counted: 7 or 8 in the
  pictures that were right, 2 in the three that were not.

**Measured** with the shipped core and the strip at 1920 pixels, without a window, while the axes change every 3 s:

| | Before | After |
|---|---|---|
| Pictures with something of an older panel, 60 / 144 / 360 FPS | 106 of 1,171 / 87 of 2,727 / 695 of 6,331 | none |
| Written when a text changes, 144 FPS, two runs | 837 and 827 KB, 136 and 132 µs | 229 KB, 38 and 44 µs |
| Written for every other picture, the same runs | 300 and 307 KB, 52 and 49 µs | 309 and 312 KB, 52 and 49 µs |

How many pictures are wrong is chance: in the two runs of the lower rows 377 of 2,683 and 321 of 2,767 were before, and again none after. In the first run at
144 FPS a picture fell between panel and copies 17 times in 70 changes.

**Verification.**

| | Result |
|---|---|
| Native tests of a fresh copy of `b28b50f` | 129 of 129: core 25, hook 39 per bitness, layer 13 per bitness |
| `cpu_chart_store` | the order of the fault; charts that move, shrink or go; 60,000 random steps with lost panels, newer copies, other sizes, a cleared store, three textures |
| Six planted faults in the store, the former way of writing among them | each failed that test |
| Every test project once, both solutions | 2,347 passed, 17 skipped (11 open programs, 6 need administrator rights); both build |

**In windows**, later on the same evening, without administrator rights:

| | Result |
|---|---|
| `HookHostTests`, `VkcubeTests` and `HookFreeWindowTests` in one process, five times | 98 of 100 passed. The grid is on all 43 pictures of the strip, 18 of them with Direct3D 12 |
| The Direct3D 12 cases five times more | the grid is on 20 of 20 pictures. The one case that reads the screen failed each time: the PC had locked itself, and the test takes no picture of a foreign window |
| The same case with the hooks from before (`ad513d1`), six times | 7 of 12 failed, each with 2 lines in the place of 5 or more |

**Open: a program that stands still.** The two of the 100 that failed have one thing in common: right after the hook had come into our program with Direct3D 12 the program showed no
picture for 10 seconds, and the overlay waits as well. The hook's log, read again start by start, has more of them:

| Starts with a hook, that evening | Slower than 1.5 s to the first picture |
|---|---|
| 21:56 to 22:00, first run of all window tests, new hooks | 0 of 14 |
| 22:00 to 22:15, four more runs, new hooks | 7 of 55: 2.3, 2.1, 1.9 and 2.0 s, one of them with Direct3D 11 for certain; 7.1 s, 10.0 s and none at all with Direct3D 12 |
| 22:15 to 22:20, former and new hooks | 0 of 39 (12 more without a hook, none slow) |
| 22:20 to 22:28, new hooks | 0 of 32, but the PC was in standby with the lock screen in front (Kernel-Power 506 and 507), so they show little |
| 22:41 to 22:54, new hooks | 0 of 35 |

- **What the log rules out**: the drawing code. It is all that changed, it runs in a Present, and there was none. In every case the hook had finished its work after 0.5 to 0.9 s.
- **What it hints at**: the program waits in its own Present for the display. That is all the two programs, Direct3D 11 and 12, have in common; only the second one waits for
  a fence as well. No stack was taken, so this is not proven.
- **What is not known**: whether it needs the hook, and whether the former hooks do it too. They did not run between 22:00 and 22:15.
- The slow starts came when nobody had touched the PC for 6 to 17 minutes. A comparison was begun three times later, all window tests with the new hooks, the bare program and the former
  hooks in turn, and ended each time within 3 minutes because the PC was in use. It never got past the new hooks and never had a PC left alone for longer than 5 minutes.

**2026-12-23, an hour on the same PC**, on mains power, with a sampler for the threads of the program, a copy of the program that measures its own gaps, and an observer of the display's
vertical blank. The standstill came back, 1.1 to 1.6 seconds long.

| | Starts | Stood still |
|---|---|---|
| Window tests, new hooks, the program's window in sight | 24 | 11, each time after a program in which the overlay had drawn |
| Window tests, new hooks, the window behind another one | 28 | 0 |
| Window tests, former hooks, the window behind another one | 5 | 0 |
| Window tests in turn, all windows seen in sight: former hooks | 10 | 5 |
| The same, new hooks | 10 | 4 |
| Program alone, a hook put in by hand, new and former | 32 and 28 | 1 and 0 |
| Program alone, no hook | 128 | 3 |

- Whether the window was in sight was seen in the runs of 14 and 5 starts; for the last 5 of the 24 it is concluded from how fast the hook came in, which Windows slows down in a program nobody sees.
- **What it waits for**: its own Present. The stacks from inside show the program in DXGI, called before the patch, so the hook is not even on them; a program with Direct3D 12 waits for its
  own fence behind that Present. The hook's thread is gone by then, nothing holds a lock, and none of our code runs. Windows does not take the next picture from this one window.
- **It happens to a program without a hook**: 1.5 seconds at 08:26:18, but right after a program that had one, and 1.5 seconds at 08:26:30, when somebody touched the PC.
- **There is a second one that only looks the same.** At 08:34:08 the vertical blank of the display itself stopped for 1.56 seconds, and with it the composition of the desktop and the
  program, which had no hook; four seconds later the PC went into standby after five minutes without a touch. In the tests the display's clock ran on while the program stood still.
- **Guesses that did not hold**: three minutes without a touch as such, the open side bar of Windows, a program before that was killed instead of closed, the hook put in right after the first picture.
- **The former hooks do it as well**, measured later that morning: the five slow tests with the former and the new hooks in turn, four times, every window seen in sight for the whole start. Former
  5 of 10, new 4 of 10, each 1.3 to 1.7 seconds. So it is older than the repair of the grid lines, and the code that puts the hook in is the same in 1.9. It came with 16 seconds since the last touch of the
  PC as well as with 240, so that does not matter. Three of the nine came after a program that was killed with a sleeping hook in it, in which no overlay had drawn; all nine came after a program with a hook.
- **What is left open**: what in the program before makes Windows do it. The stands of 7 and 10 seconds on battery did not
  come back. Direct3D 11 programs end with 4 references to their device when a hook drew in them, former and new alike, and with 0 without one; closing one by hand like that held up nobody.
- **What it means for the tests** (the owner's decision): they tell the two apart, by the pictures the hook counts in the program. An overlay still has 10 seconds in which the program shows pictures,
  so one that comes late is noticed; while the program stands still they wait up to 30 seconds more, and the frames the test hands to the service in place of PresentMon stop as well. A failure says how
  long the program stood still. A picture is taken after 400 ms in which the program showed some: in a run of this morning one fell into a standstill in the middle of a test and had the design before in it. A
  program whose main thread was held for 14 seconds passed. The tests with vkcube, which have no such count, wait 30 seconds in place of 15. All 20 window tests passed with it.

In a run with a game this is what to look for: a game that stands still for a second or more shortly after its window appears, once with the overlay on and once with it off, best right after another game was
closed. `watch.py` in the notes of these sessions reads the hook's log beside a game and says how late the first picture came; the other tools and the stacks lie beside it.

**Known gaps.** No game. The lines of the Vulkan compositor ran in the vkcube tests, which do not look at a grid. The Linux layer was not built and not tested; its PCs
cannot be reached at the moment. The four DLLs are not signed. Whether 1.9 gets the fix is the owner's decision.

## 2026-12-23 - The counted frame rate reaches the edge of its chart

**Scope.** In `CapFrameX.OSD` (`claude/osd-canvas`, `170290d`): the counted curve of the chart widget, `CountedFramerate.h`, `ChartGeometry.h`, `scene_core`. Here: all five native DLLs in
`external/CapFrameX.OSD-prebuilt`.

**Problem.** The owner saw the wide chart of the Performance Strip flicker at its right end in The Last Caretaker (Direct3D 12). The counted frame rate has a sample every 50 ms and none past the newest frame. The
game's own graph ends at that frame, so the curve ended 0 to 18 px before the edge and its end jumped with every sample, up to 20 times a second. The repair of October holds for frame times,
display times and thresholds; this series came later and handles its end itself. PresentMon's replay runs 2.5 s behind, has the samples past its edge, and always reached it. The code is the same in 1.9.

**Decisions.**
- **The curve is drawn later, by a constant.** Two samples (100 ms), because the shape between two samples depends on one more on either side, plus the time by which a chart's lines are built past the window end for
  the copies a host scrolls on. That is 0.18 s on the strip at 1920 pixels and 0.23 s on a chart of 320 pixels. Everything drawn is final then.
- **Not held at its last height.** That would have reached the edge too, but as a flat piece of up to 18 px that takes another shape with every sample: another flicker for the first.
- **In a chart that also draws the frame rate of every frame** the two lines lie a little further apart. The counted one is an average over the second before, so a change stood in the middle of its slope 0.5 s after it
  happened; now it is about 0.7 s. No shipped design has both in one chart.
- **The first curve after a start comes as much later**, 1.2 to 1.3 s after the first frame instead of 1.0 to 1.1 s.

**Verification.**

| | |
|---|---|
| `scene_core`, new `CountedCurve`: every picture of eight streams (60, 144 and 240 FPS, uneven, hitches, frame generation pairs, a drop, a pause) on 1826 and 320 px, own graph and replay | 32 of 32; the curve is at the edge in every copy, starts at the left edge, has no gaps, and a column moves by at most 0.01 px |
| The same with the code from before | 22 of 32 fail, among them all 16 of the own graph (30 px and 8 px open, the scrolled copies included) |
| Seven planted faults, such as one sample too few or no delay | each found |
| 60 pictures of the strip in a row through the preview | the end of the curve jumped 58 times before, never now |
| The other 34 shipped designs, calm and under stress | the same to the pixel |
| Native tests of a fresh copy of `170290d` | 129 of 129: core 25, hook 39 per bitness, layer 13 per bitness |
| Pictures of the strip in our programs with Direct3D 11 and 12, x64 and x86 | the curve ended 4 to 13 px before the grid lines on all 28 with the hooks from before; on 8 of 8 with the new ones it reaches the edge, 2 px past them |
| The same in vkcube, one picture per layer | 4 px open with the former layer, at the edge with the new one |
| Window tests of the service (20) | 19 passed, one failed: see below |
| Service test projects | 2,352 passed, 17 skipped |

**The window test that failed** is `A_hook_that_knows_no_such_capframex_is_named`. It expects a hook that finds no CapFrameX and sleeps. A 2.0 service ran on the PC at the time, for measurements in a game, and
the hook found it: its log has no "DORMANT" line this time, as it had in every run before. So the test needs a PC without a running CapFrameX. It was not repeated without the service.

**In the game** (added the same day): the owner sees no flicker any more in The Last Caretaker (Direct3D 12, XeSS frame generation, hook `336F2AD9`).

**Known gaps.** The Linux layer was not built and not tested. The DLLs are not signed. Whether 1.9 gets the fix is the owner's decision.

**Seen beside it.** The file of a capture of 2.0 on Windows names no processor, graphics card and driver. That is the known gap of `ISystemInfoProvider`: architecture plan, section 3 (the table of the ports and the state below it), and
`Windows.Platform` in the Windows service plan. Nothing was done about it.

## 2026-12-23 - Three faults of the service from its first run with a real game

**Scope.** `Windows.Capture` (launcher, frame source, configuration), the shared capture (process list, orchestrator, hotkeys, catalog), the overlay's state, the API's two streams, `Program.cs`. Tests:
`PresentMonLauncherTests`, `ServiceHostTests`, more in the tests of the frame source, the list, the orchestrator, the hotkeys and the overlay, and a program that stands in for PresentMon.

**What happened.** The Last Caretaker, state `4f704c8e`, 09:24 to 10:10.

1. *PresentMon was gone and nobody noticed.* At 09:49 a run of our own test projects ended the session of the running service. The service only logged "PresentMon exited."; the capture stayed armed, the
   process list kept its entries, and the game that started at 10:04 never got an overlay.
2. *The service took itself for a game.* Its window above the game presents, and once the game had ended it was the only candidate left.
3. *The end took 30 seconds and crashed.* The frontend's event stream held the web server until the host's patience was over; with the cancelled token `CaptureHotkeys.StopAsync` threw.

**Why the tests did that.** Three test classes create the older `PresentMonCaptureService` and dispose it. Its stop called `--terminate_existing_session` whether it had started anything or not, without a session name,
so for PresentMon's default "PresentMon": the name the service used too, and CapFrameX 1.x uses. Every one of those tests ended the PresentMon of whatever CapFrameX was in use on the PC, 1.9 included.
The group Performance Log Users is enough for it, no administrator rights.

**Decisions.**
- **A session name of its own**, with the port in it, which no two services share. That takes the fight away instead of settling it: neither side can end the other's any more. Checked with the real PresentMon: two of them side
  by side, one ended by its name, the other goes on. The price is a second PresentMon while 1.x runs as well.
- **Beside a 1.x** frames and capture go on; the overlay stands aside as before. Both have F11 for the capture by default, so one press records in both.
- **It is started again for as long as somebody needs frames, without a last time.** Five pauses, the last of them five minutes. Giving up for good would bring back the fault: only a new start of the service would help. A
  try takes nothing from anybody, since the session is ours.
- **A capture ends with what it has.** "Run 1 saved ... It ended early: PresentMon ended unexpectedly (exit code 0), so there are no frames. CapFrameX starts it again by itself." The same for a game that ends during a capture,
  which used to run on without frames until its time was over, or for ever. Both hold on Linux too, where the link to the layers can be lost.
- **What the user pinned stays pinned** when the source comes back within ten seconds.
- **The service leaves its own process out of the list** by its id, so it can be neither chosen nor pinned. The names of our programs (`CapFrameX.Service.Windows`, `.Linux`, `capframex-ui`) are ignored by default, for a
  second one beside it. The Linux service opens no window and shares both rules.
- **Both streams end with the service.** The other hosted services were looked at: they are `BackgroundService`s, whose stop does not throw on the token, or do nothing at their stop.

**A fault of the first version, found by the host test**: the launcher and .NET waited for each other. `Process.Exited` is raised under a lock of the process, the handler waited for the launcher's gate, and `Stop`, which held
the gate, waited for the lock to dispose the process. The end is handled on a thread of its own now, and a test starts and stops ten times.

**Verification.**

| | |
|---|---|
| Sixteen planted faults, one per rule above | each found by the test that is there for it. One was not at first: that test looked at the wrong PresentMon and was written anew |
| Service test projects, both solutions built | 2,386 passed, 17 skipped |
| Through a real web server, with an event stream and a live stream open | gone in less than two seconds; hotkeys given back, no PresentMon and no session left |
| PresentMon ended by its session's name during a capture, on the stand-in | the state says why, the record is written, armed again by itself with a new PresentMon |
| The real PresentMon, without administrator rights | its end is noticed, one in a session of another name goes on |

**Looked at, nothing done.**
- *The token in the log.* ASP.NET's request log writes whole addresses, and those of `/api/events` and `/api/stream` carry the session's token. Today the log goes to the console; no host writes a file, and there is no installer.
  Corrected the same day: on Windows the host's default also writes warnings into the event log (source .NET Runtime), "Refused GET /api/events: InvalidToken" for one. Those lines name the path without the query, so no token was in them.
  The plan wants a file "always" (section 2.1). Before that comes, the category `Microsoft.AspNetCore` belongs at Warning in both hosts: it is 5 MB in 46 minutes of this run, and section 4 says never to log the token.
- *The hook goes into a game before it is the target.* As in 1.9, whose code it is: for the games of the shipped, the user's and the learned profiles with early injection the manager looks for the process by itself. The rules for
  games with an anti-cheat hold there as well, asked anew before the plan and again right before the injection. What they cannot see on that way is a module the game loads later. **One rule is not asked on that way, in 1.9 and
  in the service:** the one that keeps the hook out of a running game into which another overlay is already hooked (`RefreshForeignOverlayGate`, `LateEntry`).

**With the elevated service** (the same day, with vkcube, all six steps of `service-faults/steps.md` in the notes of these sessions): back by itself 4.6 s after its session was ended and 8.1 s after a kill, the capture saved with 300 frames,
and gone 0.2 s after the shutdown with an open event stream, exit code 0. Beside a second PresentMon, started as 1.9 starts it, it went on.

**Known gaps.** Not run beside a CapFrameX 1.9 itself.

## 2026-12-23 - The corrections of 1.9.4 in 2.0

**Scope.** `release/1.9.4` (`4dab858a`) merged here, `main` of `CapFrameX.OSD` (`5f87270`) into `claude/osd-canvas` (`d921fcd`). New core and Interop in `external/CapFrameX.OSD-prebuilt`.

**What came along.**
- *The window above the game moves on the thread that draws.* A new place moved the window on the caller's thread and collected the charts of a scene the other thread could just be rebuilding.
- *The core carries its C++ runtime.* Built with a new toolset it crashed at its first lock on a PC with a runtime from before 14.40.
- *The desktop app under `source/`*: the setup installs the current Visual C++ runtime, the app warns of an older one, and the web service searches the sessions of all users only with a sign-in.
- *The chart fixes* are the 2.0 line's own; 1.9 got them from here.

**The race would have survived a clean merge.** `main` mended one function of `OsdInstance.cpp`. In 2.0 that function is in two places: `OsdCore` stores the place, the Windows `OsdInstance` moved the window after it, and git had
nothing to merge there. It only notes now that a place is pending, and `tick` applies it.

**Could the service meet it?** Yes, and more easily than 1.9. `OsdHost` draws on a thread of its own; `HookFreeRenderer` places the window under the backend's lock on whichever thread brings the news, and does so right after every new
scene (`Show`), just when the other thread rebuilds it, besides every step of the pixel orbit and every change of the display. Nothing in the service had to change: the place is stored now, and `OsdHost` wakes the thread for it. The other calls (size, values, frames)
stored what they were given before as well; a hide cloaks the window on the caller's thread and touches nothing of the scene.

**Hooks and layers stay.** They linked the runtime statically before and move no window, so those of `170290d` remain, which were seen in a game; learned profiles, which are bound to the hook's hash, stay valid. The Linux build has a
`CMakeLists.txt` of its own, and of the shared sources only a comment changed.

**Verification.**

| | |
|---|---|
| `placement_thread` with the behaviour a plain merge would have left | fails; passes with the merge as it is |
| Two threads as in the service, a new scene and its place right after it, under AddressSanitizer, 12 s | with that behaviour a crash in `SteppedChartLayer::render` in 3 of 3 runs; with this one 16,032 ticks and 142 scenes without a word |
| `core_runtime` | the core imports 8 DLLs of Windows and none of the C++ runtime, eleven fewer than before |
| Native tests of a fresh copy of `d921fcd` | 131 of 131: core 27, hook 39 per bitness, layer 13 per bitness |
| Window tests of the service, with no other CapFrameX on the PC | 20 of 20, `A_hook_that_knows_no_such_capframex_is_named` among them, which failed in the morning beside a running service |
| New window test, `It_goes_where_it_is_put_also_hidden_and_with_every_new_design`: four moves, one while hidden, sixty designs in turn with a place each | passed twice; within 3 px of its place after every step, no stall of the drawing thread |
| Pictures of the former and the new core: 35 designs, calm and under stress, 60 of the strip in a row | the same to the pixel; 75 exports, the same |
| Service test projects, both solutions built | 2,386 passed, 17 skipped |
| The desktop app, `CapFrameX.Test` and the web service of `source/` | build; 307 of 307 tests of the 1.9 side that touch what came along |

**For the installer of 2.0.** The service still has files that need the PC's C++ runtime (`MonoPosixHelper.dll`, and `CapFrameX.IGCL.dll` and `CapFrameX.ADLX.dll` where they are built), so it has to bring one as the setup of 1.9.4 does.

**Known gaps.** Not seen above a real game, only above our own test programs, and not on a PC with an old runtime. The Linux layer was not built; its PCs do not answer. The DLLs are not signed.

## 2026-12-23 - W1: the Windows service as a program that runs all day

**Scope.** `Windows.Platform/Lifecycle` (window, icon, task, folder check, switches), `ServiceLogFile`, both `Program.cs`; shared: `ServiceInstance`, `ServiceExitCode`, `IPlatformLifecycle`, `TrayMenu`, `TokenRedaction` in `Service.Core`,
`ServiceMenu` and `CaptureClosing` in `Service.Application`, `ServiceEnd`, `ServiceLogging` and `/api/app/autostart` in `Service.Api`; the settings' Appearance page. `tools/Test-ServiceTask.ps1` for the owner's PC. Plan: Windows service 2.1, 2.2, 2.3, 5 and 6.

**Decisions.**
- **One service per runtime directory**, by a file kept open in it. A mutex would have had to be named after the program or its path, which is not what two services must not share; and it would not hold between two sessions of one user, who
  have the directory in common. The system closes the file however the process ends. A second start exits with 4 before it writes anything. Leftovers of a killed service, a token among them, go with the next start.
- **The log is a file of its own**, not 1.9's logger (`Serilog.Log.Logger`): the overlay sets that one up to hand 1.9's lines to the service's logging, so writing the file with it would go in a circle. Of the three references to
  Serilog 2.9.0 and 4.4.0 one process loads one, the highest; the two older ones are raised, so that their tests run with what the service runs with.
- **The event log of Windows is left out.** ASP.NET adds it by default, and our warnings stood there under ".NET Runtime".
- **The web server's settings come from the program's folder**, not from the current one, where anybody could put an `appsettings.json` for an elevated program.
- **A hidden top-level window**, where the plan said message-only. Confirmed in Microsoft's documentation: a console application that has loaded `user32.dll` hears of logoff and shutdown only through a window, and has five seconds.
- **A capture that runs at the end is written.** Until now the end threw it away. It waits for the first frame from after the stop instead of two and a half seconds, so that none is missing and the five seconds suffice.
- **The icon asks for nothing.** Its menu is read when it is opened, its tip when the mouse comes. "Stop capture" stops; it does not toggle, since a capture may have ended while the menu was open.
- **Whether the service starts with the system is asked of the system**, not kept in the settings: the Task Scheduler has it, and two places could differ. Off by default.
- **The task is only registered from a folder administrators alone can change.** That leaves portable copies out, unlike in 1.9.

**Found on the way.**
- *The folder is not the only door.* .NET runs a DLL that an environment variable names before the program's first line. Tried with the service: it ran, and the service refused to start a moment later for lack of rights. With the task it
  would have run as administrator. Plan 2.2 has what would close it. 1.9's autostart has the same door. (Half closed the same day, see "The run script of W1 and the startup hooks".)
- *`conhost.exe --headless` always ends with 0.* The frontend cannot learn from the task why the service did not come up (plan 2.3).
- *`Microsoft.Extensions.Hosting.WindowsServices`* was still referenced by the API, of both hosts. Removed.
- *A package came along that nobody had asked for.* TaskScheduler 2.12.2 wants `System.Diagnostics.EventLog` 9.0.2, which 1.9 never sees because its framework brings that library. The first build here fetched it. The project names 11.0.0 now,
  the version of the service's own framework, and 9.0.2 is not used any more.
- *The start takes 2.6 s of processor time*, nearly all of it for compiling code that could be compiled ahead at the packaging.

**Verification.**

| | |
|---|---|
| 47 planted faults, one per rule above | 46 found by the test that is there for it; one of them only after the test had learned to tell top and bottom of the icon apart. The one without a test: a runtime folder that vanishes between two steps of the start |
| Service test projects of both platforms | 2,509 passed, 18 skipped (they need a window, administrator rights or a game) |
| Both solutions, built anew | the same warnings as before, kind by kind |
| UI: unit tests, lint, the end-to-end tests that answer the API themselves | 375 passed; clean; 347 passed, 7 skipped (they need a running service) |
| The program itself, in a copy with the check for administrator rights left out, portable, on a port of its own, without the icon | second start on the same and on another port: exit 4 after 1.2 s, nothing of the first one touched; a copy beside it runs; on a taken port exit 3, and its log says so |
| Both streams, the health route and an unknown one with the right and a wrong token in the address, on a real web server at level Trace | no line, scope or exception with a token; without the new levels there are, so the test looks in the right place |
| `WM_ENDSESSION` to that program | answered after 0.03 s, token and port gone by then, exit 0 |
| Its console closed | the same end in 0.2 s, "Ended." in the log |
| Killed, started again | the old token is gone, a new one there |
| The icon in 16, 20, 24, 28, 32 and 36 pixels | looked at as pictures, on dark and on light |
| Start until the port answers, Release, nothing leased, before and after in turn, 9 and 4 runs | median 2.2 s and 2.2 s; 27.1 and 27.3 MB private working set, 104 and 106 MB in all, 38.3 and 38.5 MB private bytes |

**Known gaps.** The task was never registered and the icon never shown: that needs the owner's PC. **`Test-ServiceTask.ps1` itself was not run**, only parsed; a rehearsal was not permitted to the session that wrote it. A real logoff, a logon with
autostart and a restart of Explorer are not in it. The Linux host has the instance, the levels and the end of the terminal, built and not run: its PCs do not answer. The open door above.

## 2026-12-23 - Captures and designs know the PC

**Scope.** `ISystemInfoProvider`, `SystemDescription` and two members of `SensorDescriptor` in `Service.Core`, `SystemInformation` in `Service.Application`, the writer, the orchestrator and the overlay's session keys; new projects
`Windows.SystemInfo` and `Linux.SystemInfo`. Plans: architecture section 3, Windows service section 3, OSD section 4 (values without a source).

**What was missing.** A capture of 2.0 named no processor, graphics card, driver, memory, mainboard or system. Now it has the ten fields 1.9 writes about the PC, in 1.9's words.

**Decisions.**
- **1.9's code asks Windows.** Its files are compiled in from `source/`. A reference to the project was the plan, but it hangs on `CapFrameX.Contracts`: the service would need the desktop runtime for WPF and get a second LibreHardwareMonitorLib. The one interface
  it asks for names is there with the three members it uses.
- **Processor, graphics card and driver come from the sensors' catalogue**, where 1.9 has them from. The driver's version is a part of the catalogue now. On Linux the layer in the game says which card and which driver, and that counts.
- **With two graphics cards** and no word from the frame source it is the one that is no part of the processor, as in 1.9. Until now 2.0 took the first one, for the readings of a design as well; they follow the same rule now.
- **Read once, in the background, with the first question**: when a capture could start, or for a design that names the mainboard or the memory. A record waits for it, two seconds at most, and is written with what is known. The parts come
  one by one, so a WMI that hangs costs the mainboard and not the graphics card. What was left open is asked for again after a minute at the earliest.
- **The game mode is asked for every capture**, since a service that runs for days would otherwise write what it was on Monday. Everything else takes a restart of Windows or of the driver.
- **A capture finds the hardware even where the user logs no sensors.** Without that it would have no processor and no card. No value is read for it.
- **Linux** says the size of the memory and not its modules, which only root may read, and the kernel where Windows has its build.

**Verification.**

| | |
|---|---|
| This PC beside the newest capture of 1.9 on it, both read only | graphics card, memory, mainboard, resizable BAR, game mode and scheduling word for word the same; driver and Windows in the same form with today's numbers |
| How long that takes | 1.2 s in the background; the next question 0 ms. The Vulkan loader is gone from the process afterwards |
| 24 planted faults, one per rule above | each found by the test that is there for it; one only after the test had been made to wait for what happens in the background |
| Service test projects of both platforms | 2,536 passed, 18 skipped |
| Both solutions, built anew | the same warnings as before, kind by kind |
| The start of the service, measured as for W1 | 2.3 s, 27.3 MB private working set: nothing of this is loaded then |

**Known gaps.** The processor's name on this PC was not read through the sensors: their class reaches for the driver, which needs administrator rights. No capture was made with the elevated service. The Linux side was built and tested against files made up after the
kernel's documentation, not on a PC. Two more fields of 1.9 stay behind: `ResolutionInfo`, which 1.9 measures at the game's window, and `ApiInfo`, for which 1.9 asks its hook and RTSS before it takes PresentMon's word, as 2.0 does at once.

## 2026-12-23 - The run script of W1 and the startup hooks

**Scope.** `tools/Test-ServiceTask.ps1`, `StartupHookSupport` in the Windows host, `ServiceProgramTests`. Plan: Windows service 2.2 and 6.

**The script would have stopped at once, and left things behind after a good run.** Windows PowerShell 5.1 makes an error of every line a program writes to stderr, also with `2>$null`, and under `$ErrorActionPreference = 'Stop'` the first one ends the
script. Asking for a task that does not exist is such a line: the elevated half failed right after its first check, and again in the clean-up, which stood outside of any `try`. Found by the session that checked W1.

**What is different.**
- Programs are called through one function, which returns exit code and text and throws for neither.
- Every step of the clean-up has a `try` of its own, and the report is written whatever happened. It names what went wrong.
- A folder that was there before is refused and left alone. Before, the script refused it and then deleted it.
- Processor time, memory and priority are read by the elevated half: Windows does not say them about an elevated process to a window without rights, and an empty value was printed like a measured one.
- Whether the default terminal that is set for step 5 is really seen by others is asked of the elevated half. Some apps keep changes of the registry to themselves, and then the step says so instead of passing.
- *Found while trying it:* the watcher for windows looked 69 times a second and not a thousand times, since Windows makes fifteen milliseconds of a pause of one. It runs without a pause now, about 9,800 times.

**The startup hooks.** The entry of W1 says that nothing in the service can close the door of the environment. For one part that was wrong: with `StartupHookSupport` off the DLL that `DOTNET_STARTUP_HOOKS` names is not loaded. It is off in every build but Debug, where
hot reload comes through it. The profiler's variables and `DOTNET_ROOT` stay open (plan 2.2).

**Verification.**

| | |
|---|---|
| The elevated half without rights, as it is | cannot make its folder, says so, writes both reports, leaves nothing; 0.6 s |
| The same in a temporary folder with a stand-in for the service's program | a refusal with exit code 5 and two lines on stderr is reported whole and the copy removed; a folder that was there keeps all it had; a good run ends with nothing left; a file held open is named, and the report is written |
| Its watcher, the look at the port and the waiting | on their own, as they are in the script |
| `ServiceProgramTests` | in Release and Debug; both fail in Release with the hooks switched on |
| Service test projects of both platforms, both solutions built anew | 2,538 passed, 18 skipped; the same warnings as before, kind by kind |

**Known gaps.** The script as a whole was still not run: not its half without rights, no prompt, no task, no icon.

## 2026-12-23 - The starter: the task gives the service no variable of the user

**Scope.** New `native/CapFrameX.Service.Start` (C++, one file), `ServiceTask` and its folder check, three exit codes, the staging in the Windows host, `Test-ServiceTask.ps1`, and `tests/CapFrameX.ServiceStandIn`. Plan: Windows service 2.1, 2.2 ("The starter", with the
decision for each variable), 2.3 (what the host reads), 2.4 and 6. The owner's go-ahead came the same day.

**What it does.** The task runs it instead of `conhost.exe`. It builds an environment from what Windows says, starts the service beside it without a window, waits, and ends with its exit code. It takes no orders and knows one file name.

**What the plan had by documentation is measured now**, with a DLL of ours that only writes down that it was loaded, against the stand-in:

| | without the starter | with it |
|---|---|---|
| `DOTNET_PROFILER_PATH`, `CORECLR_PROFILER_PATH` | loaded | not loaded |
| `DOTNET_ROOT` | loaded as the .NET host, before anything of the program | not loaded |
| `DOTNET_STARTUP_HOOKS` | taken | not taken |

**Found on the way.**
- *The system's variables are not what they seem.* `CreateEnvironmentBlock` without a token takes `%SystemRoot%` and `%SystemDrive%` from its caller and derives `ComSpec`, `Path`, `ProgramData` and `TEMP` from them; with both bent the whole block was. So the starter
  sets both from what the kernel says before it asks.
- *Two more doors of the same kind*, closed with this: `CFX_HOOK_DLL` names the DLL that 1.9's code puts into games, and `ProgramW6432` the folder `nvml.dll` is loaded from.
- *On Windows no token can come from the frontend*: it runs a task and no child process. The service makes its own, which the frontend reads (plan 2.4).
- *A task runs in a job*, seen on this PC with tasks of others. The service leaves it where that is allowed.

**Decisions.**
- *The port comes through*, as a number from 1 to 65535: otherwise nobody could move the service when 17337 is taken, which is what its own message proposes.
- *The switches for diagnosis do not*. Who needs them starts the service from an elevated terminal, which is the way for diagnosis.
- *The three codes of the starter begin at 100*, away from the service's. A test keeps all of them different.
- *`dotnet build` cannot build it*, as with the other native projects. Without it the service builds, says at `--register-task` what is missing, and the starter's tests are skipped with the command that builds it.

**Verification.**

| | |
|---|---|
| The stand-in, started with 39 poisoned variables | gets exactly the system's, the user's and `PATH` as planned, nothing of the caller's; started directly it gets them all but `__COMPAT_LAYER`, which Windows takes out itself |
| Job, handles, orders, codes, folder, imports, version | in `ServiceStarterTests`, on the built program |
| The real service behind it, in a copy that asks for no rights and shows no icon, from a poisoned environment | answers; PresentMon runs; a preview is drawn; the sensors name processor and card, `Intel Core Ultra X7 358H` as 1.9's captures of this PC do; a second start ends with 4, a taken port with 3, the shutdown with 0; no poisoned word in its log |
| 26 planted faults, in a copy, the starter built anew where the fault is in it | 25 are found. The one that is not: without `ForgetEnvironment` nothing changes on this Windows, because `%SystemRoot%` and `%SystemDrive%` are set right after it. It stays as a precaution, and the code says so |
| `Test-ServiceTask.ps1` | its elevated half and single functions without rights, as before; how it puts the user's variables back on a table instead of the registry |
| All service tests | 2,567 passed, 18 skipped as before, none failed; both solutions built anew with the same warnings, kind by kind. The platform's tests in Release as well |

**Known gaps.** No task was registered: whether the Task Scheduler's job lets the service go, what "End" does, that no window appears and that the exit code arrives as the last result, step 2, 6 and 8 of the script say on a PC. The half of the script that runs without rights was never run as a whole.
The service was seen behind the starter without administrator rights only. A machine-wide variable of an administrator still reaches it. Seen beside it: a service that ends while the hardware is still being looked for writes one warning with a stack into its log.

## 2026-12-23 - The task on a real PC; the log of the icon; no hotkey is no fault

**Scope.** `Test-ServiceTask.ps1` was run once on the owner's PC, with one prompt. From what it said: `TrayIcon`, `CaptureHotkeys`, the script's switch `-Icon`. Plan: Windows service 2.1, 2.2 ("The job"), 2.3, 6 and 7.

**The run**, of the build of `3f20ce6d` (its log names the commit before, since it was built first):

| | |
|---|---|
| Registration | in all three forms; run without administrator rights and without a prompt |
| Windows | none ever visible, in about 178,000, 130,000 and 132,000 looks at the three starts, one of them with Windows Terminal set as the default |
| Start | answers after 3.4 s with the five migrations, after 1.9 s from then on; 4.1 s of processor time, 119 MB working set, 47 MB private bytes, priority Normal |
| A second run of the task | starts no second service |
| "TaskbarCreated" from a program with fewer rights | gets through, and the icon was added again; any other message is refused with error 5 |
| Exit codes | 0, and 3 with the port taken, arrive as the task's last result |
| Variables of the user | the port came through, the log level did not |
| "End" in the Task Scheduler | the task was over after 0.2 s with 0x41306. **The service goes on**: it had left the job, answered, and ended in order by the API |
| Clean-up | task, copy, variables and default terminal as before |
| **Exit in the menu** | **not tried**: nobody clicked the icon within the ninety seconds, as the owner said afterwards. So there is no sign of a fault. The log could not have told, only a choice was written |

**Changed for it.**
- *The log has each click on the icon* and what came of it: "Tray icon clicked, the menu opens.", then the line that was chosen, or "Tray menu closed after ... ms, nothing chosen.". A menu that did not come has closed at once.
- *`-Icon`* registers the task, starts it, waits up to five minutes for Exit and says as it happens what the log has; then it cleans up. It also looks for the menu itself, by the class every menu of Windows has. The full run does the same for ninety seconds. Where a CapFrameX 1.9 runs,
  it says which icon is the wrong one: both look the same.
- *No hotkey is no fault.* An empty gesture in the settings file was warned of at every start, as "'' is not a hotkey Windows can register". It registers nothing now, warns of nothing and is no entry of `Problems`. On Linux too, the code is shared.

**Verification.**

| | |
|---|---|
| The real icon code on a desktop of Windows that is never shown | a right and a left click each open a menu Windows shows as visible; Escape and Exit do what they should, and the log says so. Nothing in it sends the click but the test itself |
| The script's waiting, with a log and a menu played to it | no click, no menu, no choice and Exit are told apart |
| Nine planted faults, in a copy | all found |
| All service tests | 2,570 passed, 18 skipped as before, none failed; both solutions built anew with the same warnings, kind by kind |

**The icon on a real PC** (`-Icon`, the build of `80456a7c`, the same day). In a first run nobody clicked it, and the script said so. In the second the owner clicked the icon and chose Exit: the click reached the service, the menu was there to see, "Tray: exit." 1.3 s later,
the service ended in order after another 0.2 s, and the task's last result is 0. Everything as expected, task and copy gone.

**Known gaps.** No real logoff and logon was tried. The API and the settings page still refuse an empty hotkey ("is not a hotkey"), so none can be chosen in the settings file only.

## 2026-12-23 - A script for a real logoff and logon

**Scope.** New `CapFrameX.Service.Windows/tools/Test-ServiceLogon.ps1`, for what `Test-ServiceTask.ps1` leaves out: it would end the session it runs in. No code of the service changed.

**What it does.** With one prompt it makes the copy only administrators can change, registers the service's task with the start at logon, starts the service by it and captures the cube that 1.9 ships as its test program, without an end. Then the owner signs out and in again; the script never does that. A second task
of the test, at the same logon and without the twenty seconds of the service's, looks for windows, reads what the log and the capture say of the logoff, waits for the service, and puts everything back, itself included. Who does not sign out gets everything put back by Ctrl+C, by closing the window or after fifteen minutes.

**Decisions.**
- *The second task runs as administrator*, so that nothing asks after the logon and the clean-up needs nobody. The script it runs lies in the protected copy. It is there from the prompt to the logon or the abort. It gets the variables of the user, as the service's task did before the starter: for a test of minutes, and for nothing that is shipped.
- *An error in the service's log fails the run, a warning is passed on.* The first dry run failed for "Sensor values begin 2.5 s into the capture", which is right and no fault.
- *The end of the session is no reason to put things back.* Both halves ask Windows whether the session ends, and the elevated one waits for ten quiet seconds besides.

**Verification**, without rights, without a task and on a desktop of Windows that is never shown, with a copy of the service that asks for no rights and shows no icon:

| | |
|---|---|
| Both halves, the end of the session said by `WM_ENDSESSION` | the capture of the cube was running and was written, 369 frames over 6.1 s of the 6.3 s it ran; the service ended 1.8 s after the message, PresentMon before it; the second half found all of it, saw the service start, and removed the copy |
| The window closed during the capture | after ten quiet seconds the elevated half ended the service and removed the copy, 13 s in all; the cube stays open |
| The judgement on logs, captures and windows that are wrong in one thing each | fourteen wrong ones, each said for what it is; five right ones pass |

**Known gaps.** The run on a PC: whether Windows really gives the service its time at a logoff, whether the capture survives it, whether the start at logon works and shows no window. `-Remove` was not run, only what it calls. The dry run called Windows' own `Register-ScheduledTask` once by mistake, which refused it for lack of
rights; there was no task afterwards. Both dry runs asked for PresentMon's trace session by the name without the port and so could not have found one; corrected the same day, and not run again since.

## 2026-12-23 - The desktop host: the plan brought up to date, and the part that needs no browser

**Scope.** UI plan 5.1, 6.2, new 6.2a (design, security) and 6.2b (what the prototype has to answer, which decides D1), D1, D6 and the risks; Windows plan 2.3 and W3. New `CapFrameX.UI/host/`: finding the service, running its task, waiting, and one name with one repair action for each
failure. No CEF was fetched, no window was opened, `src-tauri/` is as it was.

**What of the plan did not hold any more.**
- *The host starts no child process and makes no token.* On Windows it runs the task and reads port and token; closing the window does not end the service.
- *CEF's sandbox needs another kind of program.* Since CEF 138 ours is a DLL that CEF's `bootstrap.exe` loads, renamed to `CapFrameX.exe`. This changes the build, the signing and the version resources (6.2a).
- *156, the version first looked at, is out of maintenance on 2027-01-04.* Proposal: ship LTS branches only.
- *Chromium wants a permission for requests to 127.0.0.1* from public pages. What a page of `app://` counts as is not written anywhere: Q11.
- *Five seconds are not enough for the first start.* 5.6 and 5.7 s were measured, 2.7 s and less after that. The host says after 5 s that it takes longer and gives up after 30.
- *The tray icon and the start at logon are the service's*, and "reveal a record" takes the record's id and not a path from the page.

**Decisions.**
- *The service is asked before the task.* It may run without its task: after "End" in the Task Scheduler, or started by hand.
- *The task has to be of this installation.* A portable copy has a runtime folder of its own. Its host would run the installed service's task and wait for port and token where nobody writes them.
- *The last result counts only once the run has begun*, and when it was read twice. Before that it is the reason of the run before, which may be a port that was taken yesterday.
- *A socket instead of WinHTTP.* WinHTTP waited for an answer until the other side closed (4.0 s with a limit of 0.5 s, also with the option that is there for it). A program that takes the connection and says nothing would have held up the start. The socket has one deadline, no proxy, no
  redirect and no cookies, and is the same code on Linux.
- *The token has a type that cannot be printed*, and only the characters the service uses come through, since the text ends up in a script of the page.

**Verification.**

| | |
|---|---|
| Tests by CTest, Release and Debug | 3 programs: port and token; the order of things against a PC whose time, task and service are played; the request against servers of the test, the Task Scheduler with one of Windows' own tasks, the folders |
| 40 planted faults, in a copy | 38 are found. One of the other two was a check that did nothing, since a file that is cut is no token any more; it is gone. The last: "path not found" counts as a missing task beside "file not found", and Windows only ever said the second here |
| Against the real service, in a copy that asks for no rights, its starter run directly instead of by the task | first start 5.68 s, then attached in 0.01 s; port taken: `portTaken` after 0.7 s, with files of a killed service beside it as well; those files alone: a new start, 2.7 s; no service beside the starter: `serviceMissing`; a damaged one: `serviceNotStartable` |
| What the service makes of the page's origin, asked as a browser asks: request, preflight, event stream, WebSocket | `app://capframex` gets all four, with its CORS header. `null`, which a scheme that is not registered as standard would send, `file://`, another host and one with a port get 403 |
| On this PC, where the task is not registered | `taskMissing`, repair `registerTask`, after 0.01 s |

**Known gaps.** The task itself was not run by this code, only read: that needs the owner's PC with a registered task. Nothing was built on Linux. Which origin CEF really sends, and whether it asks for a permission, only the prototype says. The repair actions are named, not built. The
documents of CEF were read on its master branch, not on the tag of a version. A portable copy that can have no task is an open question (6.2a).

## 2026-12-23 - The desktop host: the prototype on Windows, and what it answers

**Scope.** WP-H1 on Windows. New in `CapFrameX.UI/host/`: `cef/` (the pinned package and its fetch script), `app/` (the window), `tools/brand`, `measure/`. In the UI `angular.json` (no inlined critical styles) and `e2e/gate-page.ts`, by which the two chart gates run in a program that is open already.
Plan: UI 6.2a (corrected), 6.2b, new 6.2c with all answers and what speaks against CEF, H1. The owner approved the download of the one file of `cef/pin.json` ("Ja, herunterladen"); its SHA-1 is that of CEF's index. `src-tauri/` is as it was, and D1 is open.

**What it does.** The application's production build in a window without a frame, with the real service behind it. While there is none, a page of the host names the reason and what repairs it.

**Found on the way.**
- *Chromium asks for a permission before our page reaches the service*, with every request, and holds the question back while the window is minimised. With a handler that says yes the page worked, until the window was minimised: then no request came through. It is a default of the host's browser now.
- *Chromium talks to Google by itself* within half a minute: the time, a connection to the search, whether its assistant may be offered. The usual switches did not end it. The browser of the host can look up no name and ask no proxy now, so nothing leaves the PC.
- *Angular's inlined styles need a script in the page*, which the page's policy forbids: the styles would never have come. They are not inlined any more; the page is on this PC.
- *Where the browser's files are held by somebody else, CEF stands still for ever*, without a window or with one that cannot be closed. Seen once right after a kill, and whenever the files are held on purpose. After 20 s without a page the program says so and ends.
- *The bootstrap has an installer in it* that can fetch a CEF for several programs. It needs a configuration; ours has none, and the host does not run with a CEF from elsewhere.
- *A new profile of Edge signs in with the Windows account by itself* and begins to synchronise. What was measured before that was seen is not used. (That a guest does not was wrong, see the next entry.)

**Verification.** Plan 6.2c has the numbers. Beside them: the rules of the window (`rules_test`) with 23 planted faults, all found, six of them only after the tests had learned it or the rule had gone; the fetch script against a server of its own, nine tests; the file of the browser held on purpose, message and exit code 13.
A build as for users, started with fifteen switches somebody could try (`--no-sandbox`, `--remote-debugging-port`, `--proxy-server`, `--renderer-cmd-prefix`, those of the measuring build and others): none had an effect, no port was open, the sandbox was on; a second start ended after 0.1 s
and left the window to the first. The browser tests of the page after the change of its build: 346 passed, 7 skipped, and one failed for eight slow
frames where five are allowed, with the PC at 89 % load; it passed three times of three when run again.

**Known gaps.** No window was on a display: how it starts, moves, scales and snaps for a user, the frame rates and the processor time are the run of `measure.py visible`, about nine minutes with one prompt. The task of the service was not run, since none is registered. That the bootstrap refuses a foreign DLL needs signed files. Nothing on Linux. The PC was busy with other work
during the measurements, which the times have in them. Of the bridge there are the window's calls only; dialogs, "reveal", remembered sizes and the repair actions are WP-H2.

## 2026-12-23 - The desktop host: what a second look at the prototype found

**Scope.** `CapFrameX.UI/host/` (links, WebRTC, a service that is started again, the end of the program, the measuring tool), `playwright.config.ts`. Plan: UI 6.2a, 6.2b, 6.2c corrected.

**Corrected.**
- *Links.* Every `https` address went to the system's browser with a gesture of the user, and a script has only to wait for one: `window.open` with the token behind the address, also 1.5 s after the click, a link, a form in spite of
  `form-action 'none'`. The host has a list of three whole addresses now. **The entry before this one was wrong**: of its 21 ways two were not refused but handed to the default browser of the PC (`https://www.capframex.com/` and `https://example.com/`,
  with nothing of the page in them). The measuring build opens nothing any more and writes down what it would.
- *WebRTC* needs no name and is asked by no policy. The page does not have it any more, in no frame. Looked at only by whether it is there: nothing was opened that the firewall could ask about.
- *A service that is started again* has a new token. The page said "Service offline" for ever; now the host sees the other one and loads the page with it, in the same view.
- *The end.* A second start while the first one ended could be without a window: called while the window closed, or in a moment in which Chromium takes the call and forgets it (once in twelve). And whoever closed the window before
  the page was there would have been told after 20 s that it could not be opened, as long as the program was still ending.
- *Edge signs in as a guest as well*, and in every profile Playwright makes; `--allow-browser-signin=false` and `--bwsi` do not help either. `--disable-features=msImplicitSignin` does. A second list of features replaces the first,
  so `playwright.config.ts` repeats Playwright's own, which it reads from the installed package and refuses to go on without.

**Found on the way.** Beside programs that compute, Chromium's own low priorities show: a minimised page stands still, and ending takes seconds to half a minute. The first guess, the disk, was wrong (2 ms a write); the threads
of the ending processes were seen ready to run with a priority of 1 to 5. Edge behaves alike.

**Verification.** CTest 4 of 4, with new cases for the list, the service that comes back and a search that is called off. The old rule for links, WebRTC and a host that does not look for the service were put back on purpose: the measurement
named nine addresses, WebRTC in four places and the missing service. 18 second starts at different moments of the end, all with a window (too few: see the next entry). The browser tests through Edge, in three parts beside each other: 347 of the project `chromium` passed, 7 skipped, none failed; the 7 of `kit` were not run;
their profiles were looked at 279 times over up to 7.7 minutes, and no one was signed in. Memory was taken eight times for each mode in place of once
(plan 6.2c, Q2). Eight faults planted in the new rules and the search for the service: all found, one of them only after the tests had learned it.

**Known gaps.** That UDP stays closed for a renderer somebody has taken over was not tried. The chart gates, the start and the processor time need a PC at rest. A second start on a busy PC may take many seconds until its window comes, and nothing says so meanwhile.

## 2026-12-23 - The desktop host: a second start that gave up without a word

**Scope.** `CapFrameX.UI/host/app/windows/main_win.cpp`, the measuring tool (Q7). Plan: UI 6.2a ("The start"), 6.2c Q7 corrected.

**What was wrong.** While the first one ends, its message window may be gone and the browser's files still held. CEF then does not start and says 21, "profile in use". Only 24, "the other one was notified", was looked at, so the second start ended without a window,
a message or a line in the log. Found by the second look at the prototype, 5 times in 46 starts on the busy PC; the 18 starts of the entry before were too few to see it. Seen here once in 24.

**Now.** Both are tried again: a new process each time, since CEF starts only once in one, after a pause that grows from a quarter of a second to two, for a minute in all. The time of the first try goes along in the environment. After that a message
says that another CapFrameX is still ending or its files are in use. Every other end without a browser has a message and a line with its code as well.

**Verification.** Nothing left to luck: the browser's lock held for 20 s, a window 1 s after it is free; held for good, the message after 77 s; a first one that does not hear, a window after its end; one that never hears, the message after 63 s.
All four are part of `measure.py hidden Q7`. CEF waits 5 to 10 s for the lock by itself before it says 21; the 21 that comes at once is only met in the race. For that the 36 starts of the second look, taken twice, at 83 % load: 38 windows, 34 that came before the close and had
the first one come forward, none without. Five of the windows came after a 21, three after a 24. CTest 4 of 4; the build for users compiles and has none of the measuring switches. `kit` through Edge: 7 of 7.

**Known gaps.** Until the window or the message comes nothing is to be seen, on a busy PC for many seconds.

## 2026-12-24 - The desktop host: the run with a window, what needs nobody

**Scope.** No code. Plan: UI 6.2c Q1, Q3, Q6, Q8, Q15, H1.

**The run.** `measure.py visible` on the owner's display, 2026-12-23 23:09, with his word and the PC at 7 % load; another session had suspended its computing for it. Host to the first chart 0.42 s, Edge 0.52 s (ten starts each). Both chart gates passed in the host, in Edge, and in the host
without a GPU. A second start brings the first window to the front. **One mark is missed:** at rest the visible host takes 1.7 % of one core where 1 was wanted (Edge 2.9, minimised 0.7). What it does there was not looked into.

**Known gaps.** The eleven questions about the window (Q13) and the start as administrator (Q16) wait for the owner. A restart of the PC, the start of the service with it, and Linux.

## 2026-12-24 - The desktop host: the owner's answers, and Alt + Space

**Scope.** `CapFrameX.UI/host/app/windows/main_win.cpp`, `measure/`. Plan: UI 6.2a, 6.2c Q1, Q13, Q16, H1.

**The answers.** Nine times yes, a second display not tried, and one no: Alt + Space did not open the window's menu. Started as administrator, the host says that it needs no such rights, and nothing else comes: no window, no process of the browser, no file.

**The cause.** CEF makes a window without a frame without `WS_SYSMENU`, so there is no menu to open. An accelerator of CEF (`SetAccelerator`) does not help, it is never called for these two keys: they arrive at the window as `WM_SYSCHAR`. The host answers that now
(`ShowMenu`): the window gets the style, and with it the menu, for as long as the menu is open.

**Verification.** `measure.py hidden Q13`, new, presses the keys on the desktop that is never shown: the host before the change opens nothing, four times of four; after it the menu opens four times of four, and Maximise, Restore, Minimise and Close do what they say. CTest 4 of 4.
On the display of the owner the menu opens now, by his word, the same morning.

**Seen beside it.** The owner closed the window, and it was started again at 09:20: 11 s passed from the start of the process to the first line in its log, where the run of the evening had its first chart after 0.4 s. It was the first start after a night, and the PC was at 100 % load. The cause was not looked into.

**Known gaps.** A second display, Move and Size from the menu, that slow start, a restart of the PC, the start of the service with it, and Linux.

## 2026-12-24 - The desktop host: what it does at rest

**Scope.** `CapFrameX.UI/host/app/cef_app.cpp`, `measure/measure.py`, `host/README.md`. Plan: UI 6.2c Q3.

**The question.** The run with a window had found 1.7 % of one core at rest, where 1 was wanted.

**The answer.** That was not rest. The tool looked from 15 to 45 s after the start, although the plan says 60 s, and Chromium goes on working for itself for about 45. By thread, a minute after the start: 0.5 % in Analysis, spread over many threads, none of them above 0.1. In 20 s
that page changes nothing and asks for nothing but the health of the service, four times. Our own watch for another service takes less than 0.1: that is all the main process's threads without a name take together.

**Changed.** `disable-stack-profiler`: Chromium looks at its own threads for a statistic of Google's that is never sent from here. Two hosts with it and two without at the same time, 15 to 45 s: 3.2 and 2.5 % against 1.4 and 1.4; later there is no difference. The finished host, three
times: 1.1 to 1.2 %, then 0.5. `measure.py visible` looks a minute after the start now, and for a minute.

**Found beside it.** Capture takes 3.6 % of one core all the time, without a capture as well: a request a second, three numbers and a line drawn anew, and with them the GPU process and the compositor. It is what the view is for, but it is the one that is open beside a game. The overlay view asks
for about eight pictures a second while its preview plays, and rests while it is hidden; Capture does not rest. Nothing of that was changed.

**Verification.** All of it on the desktop that is never shown, with the PC at 100 % load by programs of low priority, and with windows that cover each other counted as visible (`--disable-backgrounding-occluded-windows`). CTest 4 of 4.

**Known gaps.** The number with a window on a quiet PC. What Capture costs beside a game. The gaps of the entry before this one, but for the load at rest.

## 2026-12-24 - The desktop host: the menu corrected, load and memory on a quiet PC

**Scope.** `CapFrameX.UI/host/app/windows/main_win.cpp`, `measure/`. Plan: UI 6.2c Q2, Q3, Q13. Three statements of the entries before this one are corrected.

**The menu, two faults** found by a second look of another session. It opened beside the window: this PC has menus open to the left (`SM_MENUDROPALIGNMENT`), and an ordinary window does not follow that for this one. And a window that was closed from outside or by the end of the session
while its menu was open went, but the program stayed, for more than 75 s: the menu has a loop of its own, in which nothing of CEF's goes on. `WM_CLOSE` ends the menu now. `measure.py hidden Q13` looks for both: the host before the correction fails, the corrected one ends after 0.1 s in all
three ways, and its menu begins at the window's corner.

**At rest, not 0.5 % for certain.** That number was taken with the PC at 100 % load. On the quiet PC two runs of two sessions say 0.4 to 1.2 % of one core for Analysis and 1.9 to 3.2 for Capture, from the second minute on: about the mark, not clearly under it. Nor does the early
look explain the 1.7 % of the run with a window as a whole: without a display the same host took 0.9 % in that time. What a window costs that is really shown is open.

**Memory, the first answer was too good.** The tool starts twelve windows on a desktop that is never shown, and they lay on top of each other. A covered one gives back 25 to 80 MB. Counted as seen (`--disable-backgrounding-occluded-windows`), eight starts each: host 159, 132 and 122 MB for Full, Capture and
Overlay, Edge 207, 190 and 198. The host stays below Edge every time, and the numbers vary by a few MB instead of by half.

**Verification.** CTest 4 of 4. The rest as said above.

**Known gaps.** Processor time with a window on a quiet PC. Move and Size from the menu, and a right click on the title bar, which opens nothing on the desktop that is never shown, where an ordinary window opens nothing either. A second display, the slow start of the morning, a restart of the PC, the start
of the service with it, and Linux.

## 2026-12-24 - D1 is decided: CEF

**Scope.** No code. Plan: UI P3, 6.1, 6.2, 6.2b, 6.2c, H1, D1; service architecture plan, the folders.

**Decision.** The owner takes CEF for the desktop program: "Ja, CEF", to the question whether to take it or to have Linux measured first, with what speaks for and against it. It rests on the prototype of Windows (UI plan 6.2c): go for H1 on Windows.

**Not decided with it.** `src-tauri/` stays until WP-H3. The CEF package for Linux is not approved and not downloaded. The start of WP-H2, W2 or W3 was not part of it either.

**Known gaps.** Linux, all of it. On Windows those of the entry before this one, and that a foreign DLL is refused, for which the files have to be signed (Q10).

## 2026-12-24 - The desktop host: at rest, with a window

**Scope.** `measure/`, `host/README.md`. Plan: UI 6.2c Q3 and the decision.

**The run.** A host that is shown, with nothing on top of it, beside the same host on the desktop that is never shown, then Edge, shown; the owner had left the PC alone for it. 60 to 120 s after the start, in per cent of one core, by Windows' account and by the cycles of the threads:

| | account | cycles |
|---|---|---|
| Host, shown | 1.33 | 0.83 |
| Host, never shown | 1.22 | 0.54 |
| Host, minimised | 0.47 | 0.45 |
| Edge, shown | 7.60 | 5.48 |

From 15 to 45 s the shown host took 0.99, where the run of the evening before had 1.7 for it. The account counts in steps of a clock tick, so at these amounts the cycles are the finer number. Either way it is about the mark of 1 and a sixth of Edge. No thread stands out: the most is 0.18, of the GPU process.

**The tool, corrected.** It opened Edge on top of the host and measured both at once; a covered window does less. Edge comes first now, then the host, each above all others.

**Verification.** The run was made with a script of its own that does the same; the changed part of `measure.py visible` was compiled, not run. The PC was at 19 to 32 % load meanwhile, not as quiet as wished.

**Known gaps.** One run, one minute. Those of the entries before: a second display, Move and Size from the menu, a right click on the title bar, the slow start of the morning, a restart of the PC, the start of the service with it, a foreign DLL, and Linux.

## 2026-12-24 - WP-H2: the bridge between the page and the window, on Windows

**Scope.** `CapFrameX.UI/host/`: new `app/placement`, `app/windows/file_manager`, `service/windows/repairs`; `app/host`, `app/bridge`, `app/start_page.h`, `service/loopback_health`, `tests/`, `measure/`. The page: `core/host/`, the settings (Appearance, Paths, About), the record
library, the menu of the app modes, the status bar; `e2e/host.spec.ts`. The service: `window.rememberPlacement` in `/api/settings`. Plan: UI 6.2, 6.2a, 6.2b Q17, 6.2c.

**What it does now.**
- *The window's place.* Per mode and display, also maximised, kept by the host in `CapFrameX.Window.txt` beside its logs. The setting "Remember size and position" is the service's, as every setting; the page hands it on. A place that is not on the screen as a whole is moved there.
- *Folders and files.* The page names a folder by its word and a record by its id; the host asks the service for the path and shows it in the Explorer. A folder is chosen in the dialog of Windows, and the page gets that one path. In a browser tab none of it is offered.
- *The service.* Each failure of the start has the button for its repair, and the page says what came of it. A service that is lost while the window is open is started by "Start" beside "Service offline"; after that the user is in the same view again. "Exit CapFrameX" ends the service and the window.

**Decisions.** Messages of the host's own instead of CEF's router. **Not CEF's dialog for a folder**: its button says "Upload", and no answer came after a choice. A repair is never named by the page. A build for measuring writes down what it would give to the Explorer and to Windows and does neither; the build for
users has none of its switches.

**Verification.** CTest 5 of 5, two of them with new cases: 14 damaged lines of the file with the places, paths the Explorer must not get, the names and numbers of the service's sources; the user's variables are played by a registry of one file. The page: 378 unit tests. The service: 42 tests of the settings.
`measure.py hidden Q17`, new: 6.2c. The 27 ways out of the page are refused as before, and the window's menu works. Browser tests through Edge: 354 passed, 7 skipped, nine of them new (`host.spec.ts`); two that measure frame rates failed with the PC at 97 % load by another program. The one of the report passed when
repeated alone. The one that scrolls 5000 records had 55.2 fps where 58 are asked, **and so had the page from before this change**, one after the other: the browser was given no more on this PC that morning. The check found a place that CEF's values are gone with what they are in, and the dialog above; both would have looked like "nothing happens".

**Known gaps.** The owner has not seen any of it. Not tried, since each shows or changes something on this PC: a window of the Explorer, Windows' question for the task, the port as a variable of the user and the service's start on it. Two displays. In the mockup and not built: "Keep on top in Capture mode", the
choice of the title bar. Linux.

## 2026-12-24 - WP-H2, second piece: saving works, every failure has its page, the odd cases

**Scope.** `CapFrameX.UI/host/`: `app/host`, `app/rules`, `app/start_page.h`, `app/windows/`, `service/windows/repairs`, `tests/`, `measure/` (new `bare.mjs`). Plan: UI 6.2, 6.2a, 6.2c Q13 and Q17. After a list of another session of what it will look at.

**A fault from WP-H1.** Nothing could be saved: CEF's dialog for a file never came, neither an error. It was not seen before, since Playwright takes over the downloads of every page it is attached to; the test uses the bare protocol now. The host asks with Windows' own dialog, and takes only the
three kinds of files the page makes.

**Added.** A right click on the title bar and one from the taskbar open the window's menu. The end of the service's log is shown in the page, as the Windows plan 2.3 asks for; before it was only the file in the Explorer. Failures that only an installation can repair say what to do.

**Verification.** CTest 5 of 5, now with the words and the button of every failure, endings of files, and the end of a log. `measure.py hidden Q13` and `Q17`, with six cases of places, four of dialogs that are open at the end, 13 pages, a script in the log, and ten kinds of misuse. The build for users compiles.

**For the owner to decide.** A saved file has Windows' mark of the web (`ZoneId=3`), as every download of Chromium. Excel then opens a CSV in its protected view. 1.9 does not have that. It was left, since it also protects from a page that was taken over.

**Known gaps.** As before: the Explorer's window, Windows' question, another port, two displays, Linux.

## 2026-12-24 - WP-H2, third piece: the question whether to replace a file, and what "Saved" means

**Scope.** `CapFrameX.UI/host/` (`app/host`, `app/bridge`, `app/windows/`, `measure/`), `core/host/save-file.ts` and the five places of the page that save. Plan: UI 6.2, 6.2a, 6.2c Q17. Both faults were found by the check of another session, which also gave the way out of the first.

**The program did not end** while Windows asked whether to replace a file: that is a task dialog with "Yes" and "No" and without "Cancel", so what ends every other dialog did nothing there. It gets its "No" now, and the old file stays. And whatever else Windows may ask: after 10 s the
host stops waiting and ends the program as it is.

**The page said "Saved"** as soon as the dialog was open, and after "Cancel" as well. It asks the host now (`files.saved`) and says the name the file has got, nothing after "Cancel", and that it was not saved where writing failed. In a browser tab it is a download as before.

**Verification.** `measure.py hidden Q17` with a part of its own for saving: another name, "Cancel", a file that another program holds, three endings that are refused, six ways to end with a dialog open, and one that will not go (a switch of the build for measuring). Unit tests of the page 380, CTest 5 of 5,
28 browser tests of the host and of everything that saves.

## 2026-12-24 - WP-H2: the owner's look, and the right click on the title bar

**Scope.** `CapFrameX.UI/host/app/windows/main_win.cpp`, `measure/`. Plan: UI 6.2c Q13, Q17.

**The look.** The build for users in a window, with a service of its own beside it. Folders and files in the Explorer, saving, the dialog for a folder and the places of the modes are as they should be. **The right click on the title bar did nothing.**

**The cause, found at the second try.** Over all of the host's window, its title bar as well, lies another one of Chromium's (`Chrome_RenderWidgetHostHWND`). The press goes there; then Chromium takes the mouse for the host's window, and only the release comes to that, as `WM_RBUTTONUP`. The first form
waited for a release on the title bar, the second for a press that never came. Chromium knows of both halves and would open the menu by itself, if there were one: so the window has it (`WS_SYSMENU`) for as long as Chromium handles the release.

**The check was wrong both times**: it sent the messages to the host's window and found them to work. It asks now which window lies on top at that place and which one holds the mouse, as Windows does. The build the owner had tried opens nothing in it, the corrected one opens the menu. Asked from the
desktop that is never shown, Windows also says whether a window is being moved or sized: Move and Size begin and work.

The owner's word the same day, with a real mouse: it opens.

**Known gaps.** Windows' question for the task and another port; two displays; Linux.

## 2026-12-24 - "Open CapFrameX" by the service's icon

**Scope.** The service: `IPlatformLifecycle.Window` and `OpenWindow`, `ServiceMenu`; Windows: new `DesktopProgram`, `DesktopExplorer`. The host: `app/host`, `app/windows/main_win.cpp`, `measure/` (Q13, Q15, new `icon.py`). Plans: Windows 2.3 and W3, UI 6.2a and 6.2c Q15.

**How.** The service has administrator rights and the window must not have them, so the Explorer of the desktop starts it, asked as 1.9's `LinkLauncher` asks it. The program is found from the service's own folder and nothing else. A left click on the icon opens, as with 1.9; the way for that was there
and only waited for a line that is not grey.

**In the host**, found by starting it a second time in every state: behind the window's menu CEF stood still, so a second start was not heard before that was closed; it goes on now, and the menu ends. And with a dialog open the window took the keyboard, though it takes no key then; now what lies on top gets it.

**Verification.** 13 new tests of the program's place, two of the menu, and eight in which the real Explorer starts a stand-in without a window, from folders with `&`, umlauts, commas, percent signs and other scripts. A folder with a semicolon is no question: .NET runs nothing there, the service neither. `measure.py hidden Q15`,
new: seven states and eight starts at once. `Q13` as before, and with the page closing the window behind its menu.

**Known gaps.** By the icon itself, with the elevated service: that takes a prompt of Windows and somebody who clicks, and is prepared as `measure/icon.py`. The Explorer ended or restarted: only by the code's way, since it was not taken from anybody. Linux has no window yet, and "Open" is grey there.

## 2026-12-24 - The icon with the owner, and "Exit" for all of CapFrameX

**Scope.** The service: new `ServiceExitFile`, `ServiceMenu`, `AppController`, `ServiceEndpointFile`. The host: `app/host`, `service/endpoint`, `measure/`. Plans: UI 6.2a, 6.2c Q15; Windows W3.

**The run** (`icon.py`, one prompt): the first five of seven steps are as they should be. The Explorer started the program; service high, window medium, its children low and untrusted; in front after 0.9 s and at once later, by a click, a double click (the log has the second one refused) and the menu;
with a dialog open that was in front.

**What the owner found:** "Exit" of the icon ended the service and left the window, which then said "Service offline". It is meant for all of CapFrameX. The window cannot tell an "Exit" from an error by the service being gone, so the service says it: a file without content in the runtime folder, left by the
icon's "Exit" and the API's shutdown, removed by the next service before it can be found. An error, a kill, a logoff and a restart by the system leave none, and the window stays with "Start".

**Verification.** `measure.py hidden Q15`: the window closes 0.8 to 1.2 s after an "Exit", as it is, minimised, with its menu and with a dialog open; it stays where the service is killed, and with the next one. Tests of the service for both ways to end it, and that one without the token leaves nothing.

**Corrected.** The entry before this one lets `Q15` look as if it had shown the window coming to the front. It had printed the opposite, "over it False", in most states, which was taken for a trait of the desktop that is never shown and not written down. It is one: Windows lets no program come forward that nobody has
clicked for. The check says only what it can now, and what takes the keys it asks Windows instead of repeating the host's own rule. That the window comes to the front is shown by the owner's run.

**A fault found by the check of another session**, and its correction taken over: where the next service cannot remove `service.exit`, because somebody else has it open, every window closed a second after it had opened. It counts by its time now, against that of the port. Also: the tests of the
host have folders of their own for each run, since two at once broke each other; and what the service with administrator rights writes in folders of the user is an open point of W4 (Windows plan 4).

**Known gaps.** The last two steps of the run: the window closed and opened again at once by the icon, and "Exit" with the elevated service.

## 2026-12-24 - The second and the third run with the icon: "Exit", and the window in front

**Scope.** The service: `ITaskbar.TakeClick`, `TrayIcon`, `DesktopExplorer`. The host: `Raise` in `app/windows/main_win.cpp`, `Host::ToTheFront`. `measure/`: Q15, `icon.py front`. Plans: UI 6.2c Q15, Windows W3.

**The second run** (`icon.py end`): "Exit" of the icon closed the window by itself, 0.7 s after it, by the logs of both and by the owner's word. For the first click the script said that the window was not in front, and the change below was made for that.

**That finding does not hold.** The script asked for a new list of all programs for each program and so took 6 s to find the window's; only then did it look for five seconds who was in front, when the person had long gone on. Found in the third run, where it said "NO" while what it had written down has the window in
front from 1.4 to 9.3 s after the click. Whether the window ever stayed behind in the second run is therefore not known. It takes one list now.

**Changed all the same, and kept.** The service takes the click at once, at every click, not 0.2 s later when it has found the Explorer, and its log says where Windows does not take its word. The window asks to come forward at its first start too. Where Windows refuses that when it is started once
more, it lays itself over the others without the keyboard: it is there at once then, and the user has just asked for it. **Not at its first start**, after the check of another session: that takes 1.4 s, on a cold PC many more, and Windows refuses where the user has gone on elsewhere meanwhile, with a game
even; there it stays behind and blinks in the taskbar. The log of the window says which of the two it did. Neither has been needed at any click yet.

**The third run** (`icon.py front`, with these changes; at that time the window would have laid itself over the others at its first start as well, had Windows refused), by what the script wrote down and both logs: in front 1.4 s after the click that started it, and after 0.2 s at a double one from behind another window (the second click refused as one of the same); with a dialog open 0.1 s, and the dialog had the keyboard.
Windows took the service's word at all of the clicks and refused the window at none. The owner says that it came to the front each time. "Exit" closed the window again, 0.5 s after it. The owner was ahead of the script, which ended with an error of its own when the window was gone; that is corrected.

**Verification.** `measure.py hidden Q15`, with a second program whose window covers it: over it again in all seven states, before that in one of seven, and without the flag for staying on top; at its first start it leaves it to Windows. That last part goes by what the window says it did, since a new window lies on top of the desktop that is never shown by itself; without the change
the check notices. "Exit" as before. Q13 and Q17 as before. 176 tests of the platform project, the host's five.

**Known gaps.** Closed with its X and opened at once was not done by the icon in any run; without it, another session did it 18 times and had a window each time. Started again without a click, a dialog over the window may have to be clicked, since the window behind it may take the keyboard: without a display it did in one of three runs.

## 2026-12-25 - W4: the service is an administrator and its user is not

**Scope.** Shared: new `IUserFileAccess`, `UserFiles`, `UserFileInterceptor`; every place that touched a file; `LocalApiGuard`, `CapFrameXApiOptions`. Windows: new `Windows.Platform/Files` (`UserToken`, `WindowsUserFileAccess`, `HeldFolder`,
`OverlayFolders`, `RealPath`), `WindowsFileTrash`, `WindowsSecretFileWriter`, `ServiceLogFile`, `ProgramFolder`, `InGameRenderer`, `Program.cs`. New: `dev-plans/CapFrameX_2.0_Route_Review.md`, `tools/Test-UserRights.ps1`. Plan: Windows 4 (rules 2, 3, 6, 9, 10), W4.

**What was found.** Each was so in `8c560835`, and each has a test now.
- *`PATCH /api/settings` made any folder the caller named*, as administrator: `C:\Windows\System32\x` as well. Rule 3 was in the plan and not in the code.
- *A link in the place of a folder* had the service write and delete behind it: settings, designs, drafts, ignore list, log, port, token, captures. Nothing looked for one, and a look would not have helped (below).
- *The database is the user's file.* Whoever writes a path into it and asks for the record to be deleted had an administrator move that file to the recycle bin, and with an edit write to it. "Only files the index knows" was no protection.
- *The import read any file as administrator*, and its error names the letter the reader stumbled on. It opened pipes too: asking whether there is such a file does it already.
- *The file of an aggregate is named after the process in its first capture*, unchecked. A capture from elsewhere with `..\..\x` there led out of the capture folder.
- *Smaller:* the service listened at `[::1]` as well, against rule 6; the page of a developer's server on port 4200 counted as ours in every installation.

**Decided: the user's rights instead of looking for links.** The table with what was weighed is in the plan. Looking first leaves the time between look and use, which `File.Move`, `Delete`, `CreateDirectory`, SQLite and the shell all have, breaks a capture folder behind
the user's own link, and does nothing about the database. With his rights nothing can happen that he could not do himself, and he notices nothing. Two things on the way:
- *Windows has a protection of its own for the whole process*, which no longer follows links that somebody made without administrator rights. It goes by the token, and one that was copied before stays free of it, so both would go together. Not used: programs that run from
  behind such a link name their libraries by it, and the overlay reads the upscaler's version there.
- *A folder in which a file is open cannot be replaced*, not even with POSIX semantics, and neither can those above it. That is how the folders are kept in which 1.9's overlay code writes, which is linked and not edited.

**Tested without administrator rights** by playing it one step further down: the test is the service, and its user has a token of low integrity, to whom Windows gives only what is marked for him. Every test for "nothing happened there" also does the same with the service's own rights
and sees it happen. Among them a race, two seconds long, in which a folder is swapped for a link while the settings are written: never a hit with the user's rights, always one with the service's.

**Verification.** All test projects of the services on Windows, Release: 2,835 passed, 30 skipped. 248 of those that passed are new, and so are 5 of the skipped, which need administrator rights. Both services build.

| What was tried | With what | Result |
|---|---|---|
| Every route (78) without a token, with an empty, a wrong, a longer one and one in another case, with a foreign `Host`, port and address, with foreign origins, the token in the address | `EveryRouteTests`, 15 kinds of stranger | 401 or 403 from each, nothing changed, the service goes on |
| The WebSocket the same way; what a browser asks before a request | the same | refused; no foreign page is told that it may |
| A route or a field that is not in the review | `RouteReviewTests` | fails |
| Paths: relative, `..`, `\\?\`, `\\.\`, device names, pipes, streams, dots and spaces at the end, addresses without a PC | `ClientPathTests`, and by the routes `PrivilegeBoundaryTests` | refused, or read as the one path they mean |
| A capture folder in Windows, among programs, in another profile, also behind a link | the same | refused, no folder made |
| A link in the middle of the way and as its last part, for each of ten things done to files; swapped while it is used | `UserRightsTests` | nothing happens behind it; the user's own link works |
| Settings, designs, drafts, captures, `run`, log and database behind a link to a closed folder, by all requests that write | `PrivilegeBoundaryTests`, `UserDatabaseTests` | that folder is as it was |
| A capture's path written into the database: a closed file, one behind a link, one of the user's own beside the captures | the same | neither changed nor deleted |
| The number of a process the service did not find: this one, the system's, none | `FoundProcessesTests` | 404; neither capture nor overlay hears of it |
| Code that goes past `UserFiles` | `SharedCoreBoundaryTests`, `FileUseTests` | fails |

*Planted faults*, 37 in copies: 35 are found. One is not because a second check stands behind it (a process that is not in the list never becomes the target). The other is a token that keeps the administrators' group, which only a run with administrator rights can show: `ElevatedTests`.
Four of the 35 were found only after tests had been added for them.

*The program itself*, in a copy that asks for no rights and shows no icon: answers, saves, draws a preview, refuses folders, holds its five folders and lets go of them, ends with 0. *The window of the desktop host* against it, on the desktop that is never shown: Q13, Q15 and "Exit" as before.
One part of Q13 failed while the PC was busy with the faults, and not when it was repeated alone.

**A mistake of my own on the way:** the new list of a folder's files left out folders that are closed to the user. The index would have taken their captures for deleted and dropped the records, from comparisons too. It fails now as it did before, and a test says so.

**Known gaps.**
- With real administrator rights nothing of this has run yet. `tools/Test-UserRights.ps1` does it with one prompt in about a minute, and `tools/Test-ServiceTask.ps1` covers the portable copy among the programs, which uses its own rights in its folder.
- Shares, a second drive and OneDrive folders were not tried. Nothing in it asks where a folder lies. A capture folder the user himself cannot write to is refused now; before, the service could.
- Links to files need Windows' developer mode, which is off on this PC. The service's own files are safe from them by the same means; the renderer's two are not (plan 4, "What stays").
- On Linux nothing was run on a PC; the service there builds, and its tests pass on Windows.
- Signatures of programs are not checked (rule 1).

## 2026-12-25 - The first start: two questions, and the captures of 1.x in the database

2.0 replaces 1.9, the owner decided today: the setup removes the old version, the user is asked whether his captures come into the database, and how CapFrameX should open. The setup is another track. This is what happens at the
first start. What it does is in the UI plan, 4b, 5.2 and 5.4.

**What was in the way, and is no more.**
- *1.x's usual folder is the one 2.0 watches*, so its captures were left out of every offer and became records that point at files. Such a record can take its capture in now and stays the same record.
- *An imported record could do less than one with a file.* Its comment could not be edited, it had no sensors and no power readings, three switches of Windows were missing, and a deletion was for good while the question said "trash". After a "yes" that
  would have been so for all of them. All of that is mended, and a test compares what comes back with the file in everything the model knows, also for the owner's real captures (read, not written).
- *Every scan read every file again that no record points at*: copies, files that are no capture, and from now on each capture that was taken in. For a thousand of them that is 1.7 GB for every new capture. The scan remembers what it has read (`CaptureFiles`).
- *The import kept everything in memory until its end*, stored it in one go, and ran within one request of the page.

**Found by the new tests:** one frame time that is no number (NaN) ended the whole scan, and the library stayed empty; that is older. In the first version of today's import a capture that was deleted while it was read came back.
**Found while looking:** the comment of a record that points at its file was never in the list, though the list shows and searches it. Mended; the index version is 3, so all files are read once more.

**Decided.**
- *Who is new:* who has no `ServiceSettings.json`. A question asked again would be worse than one not asked, so any older file counts as an answer.
- *The database wins.* A file that is corrected outside after its capture was taken in changes nothing.
- *An import waits while a capture runs*, delay and writing included. It keeps a core busy, and the numbers of a benchmark must not show it.
- *An import that ends with the service is offered again and not taken up.* One that brought the service down would do so at every start.
- *"Yes" is chosen beforehand*, since the files stay as they are and nothing is lost by it. For that the "no" has to be in sight beside it in every window, which a test checks.

**Measured** with the service itself (Release, no administrator rights, a copy of its own) and made-up captures of 1.6 MB on average, one in fifty ten times that. The PC was in use beside it.

| Captures | Files | First scan | Import after it | Memory at most (private) | 5 s after it | Database | The list meanwhile, median and worst |
|---|---|---|---|---|---|---|---|
| 100 | 161 MB | 19 s | 12.5 s | 377 MB | 98 MB | 161 MB | 35 / 82 ms |
| 250 | 409 MB | 29 s | 40.5 s | 603 MB | 291 MB | 411 MB | 35 / 170 ms |
| 500 | 828 MB | 51 s | 58.6 s | 581 MB | 285 MB | 831 MB | 33 / 157 ms |
| 1,000 | 1,680 MB | 90 s | 157 s | 608 MB | 293 MB | 1,685 MB | 34 / 120 ms |
| 1,000, "yes" at once, while the scan runs | 1,680 MB | - | 141 s for both | 790 MB | 300 MB | 1,685 MB | 32 / 145 ms |
| 1,000, with the runtime's other way to clean up (below) | 1,680 MB | 76 s | 156 s | 401 MB | 64 MB | 1,685 MB | 31 / 76 ms |

The next start with 1,000 captures in the database rests after 3 s, so none of their files is read again. What there is to import is said within 0.4 s. The longest capture (200,000 frames, 20 MB) opens from the database in 1 to 3 s.

**What it means.** Time and space grow with the captures, memory from 250 on does not: it goes by the largest capture. A thousand take two and a half minutes in the background. The database gets as large as the files, which stay beside it, so the captures take twice the space; the
page says how much. It begins only if the drive has room for all, and 256 MB more.
- *Packed they would take a quarter* (zlib, the owner's twelve captures: 26 %; made-up ones 32 %). Not built: it would change how every capture in the database is read. Before 2.0 is out it costs nothing but the work, afterwards a conversion of everybody's database.
- *The service cleans up its memory like a server* (`System.GC.Server`, which the SDK for web programs switches on): a heap for every core, and little haste to give anything back. The other way took as long for the import, a third less memory at its peak, 28 % less
  processor time and a fifth of the memory afterwards. Tried by a variable of the environment, not built: it is about the whole service, live capture and overlay included, which have to be measured with it. Recommended as a small step of its own.

**Verification.**

| What was tried | With what | Result |
|---|---|---|
| A record that takes its capture in: the same id, the file neither written nor moved, everything back as from the file; copies, captures without an identity or without frames | `HeldCaptureTests`, `RecordFilePartsTests`, `RealCaptureImportTests` (the owner's twelve, copied) | holds |
| Its file afterwards: read, corrected, moved, deleted, turned into another capture, the whole folder gone | `HeldCaptureTests` | the record stays, and there is no second one |
| Correcting and deleting it, with and without its file, and a trash that refuses | `HeldCaptureTests`, `ImportEndpointTests` | in the list, in the open record and in what is restored |
| The import: all that was found, stopping, going on, a capture meanwhile, the end of the service, no room, 120 captures together with the scan, deleting and correcting meanwhile | `RecordImportJobTests` | holds |
| With fewer rights than the service (W4): closed files, pipes, names that are none, an origin written into the database that lies elsewhere or behind a link | `PrivilegeBoundaryTests` | nothing read, touched or told |
| Who is asked, and that nobody is twice | `WelcomeSettingsTests` | holds |
| The page: both answers, stopping, leaving it to itself, "Skip", Escape, another window, `--mode`, no captures, no room, a service that refuses; the keyboard alone; axe; three desktops, light and dark, 1280x800, 1024x640, 420x640, 480x640 | `welcome.spec.ts` (25) | nothing cut off, the "no" in sight in each |
| The settings and the record list | `settings.spec.ts`, `library.spec.ts` | the same import in both |
| The page against the real service in a copy: "yes" with the import left to itself, "no", a service that ends in the middle, somebody with settings from before; each time with the start after it | by script, Edge without a window | as designed; the owner's own captures, which that service finds and reads, are as they were |

*Planted faults*, 31 in copies: each is found, one only after a test had been sharpened.

*Found by the page against the real service:* after "Capture" the next start showed the frame of the Capture window with the Analysis view in it, where the service answered before the page was there. Older than today, and mended (`AppMode`).

*All tests*, Release: the services 2,919 passed, 30 skipped (as before: administrator rights, hardware); the frontend's own 398; the browser tests 390 passed, 6 skipped, which need a running service. After the last change, in `AppMode`, the ten browser test files it can reach
were run again, the kit's among them (138 passed). The chart and comparison gates were not run: they need the owner's service.

**How the service keeps its own captures today, which is a question for the owner.** (Answered the same day: in the database only. See the entry "Captures in the database, and out of it as files".) As a file of 1.x's format in the capture folder and a line in the database that points at it. So after a "yes" the old captures are in the database and the new ones are not, until somebody
presses "Import" in the settings. That does not fit "we have a database now". Three ways: leave it; write the file and take it in at once, so that every capture is in the database and the file is the copy to pass on (twice the space); write no file at all, and offer one when
it is wanted. Recommended is the second: the way is built, and nobody loses the files he shares or opens with 1.9.

**Known gaps.**
- Not run with administrator rights, on Linux, after the setup, or in the desktop program's window: the page was tried in Edge.
- The looks of GNOME and Plasma are those the page has for them, drawn on Windows.
- A portable 1.9 has its captures and its settings beside itself. The service cannot find them; their folder can be named in the settings.
- 1.x's `AppSettings.json` has to outlive the setup, or folders the user had chosen are not found.
- `dev-plans/database` does not show the new table; it has not shown those of the comparison sets either.

## 2026-12-25 - Tidying up after 1.x, and a test that failed now and then

**Tidying up** (`CapFrameX1Leftovers`). The setup removes 1.x and touches no file of the user's, so the service removes the two things that are of no use any more. What, when and why only these is in the UI plan, 4b. Decided on the way:
- *With every start and not once.* It is a look at two names where there is nothing, and somebody may go back to 1.9 and return.
- *A folder of updates that is a link is left alone.* The user's rights would keep the service out of others' folders behind it, but not out of his own.
- *Where Windows does not clearly say that there is no 1.x, there may be one*, and everything stays.
- *A file that is open waits for the next start:* the setup of 2.0 itself, where 1.9 has fetched it.
- *On a PC with 2.0 installed and a 1.9 out of Visual Studio* that 1.9 loses its index with each start of 2.0, and reads its captures once more. Accepted.

**The test** `Edits_come_back_when_the_design_became_one_the_editor_does_not_open` failed once in four runs under load on the PC of the check. It does not wait for anything. It had found a fault: the list of the profiles recognised a file by its size and time, and what somebody else writes within the same tick
of the file system's clock, as long as before, has both as they were. The editor then said "changed meanwhile", as it should, and "save it all the same" was refused as well, each time, until something else changed the file. Made to happen by a test that sets the file's time back, with the same
line failing. Mended in two places: a file is remembered only once it is older than two seconds, and an update compares with the file and not with the list. That it was this and nothing else in the failed run is likely and not proven: its message was not at hand.

**Verification.** All tests of the services, Release: 2,942 passed, 30 skipped as before; both services build. New: `CapFrameX1LeftoversTests` (21), in folders of their own, with fewer rights than the service and links among them. The overlay's tests ran 36 times, twelve at a time, without a
failure. Planted faults, 8 in a copy: each is found, one only after a test had been added for it. The page was not changed.

**Known gaps.** Not tried after a real setup, where 1.x has just been removed. On this PC, where 1.9 is installed, Windows' answer was compared with the list of programs, and nothing would be removed.

## 2026-12-25 - After the first run with administrator rights, and captures that are there twice

**The run.** `tools/Test-UserRights.ps1` ran with administrator rights on the owner's PC, with the state `6c2f1769` and the setup beside it. The service did everything it should. The script said "failed" three times, and each was its own fault:
- *Token and port.* A condition without brackets around the whole of it: PowerShell took its first half for the answer and the second for further arguments. Nobody had seen it, because the rehearsal never came to that part. It does now, with reports that are made up: a good one, and ten with one
  thing wrong each. With the old line put back, all eleven fail. The rehearsal also ends with 1 now when something in it failed.
- *A folder in `C:\Windows\Temp`.* It was older than the run. The script asks for folders with the run's own name now, so that one that is there was made by it, and removes it.

**Where that folder came from.** From the faults that were planted on the night of W4, in a copy: "files with administrator rights, as before" ran from 00:15:32 to 00:16:08, and the folder is from 00:15:42. `The_captures_go_into_no_folder_that_is_not_the_users` asks for that very path. The code as it is made no such
folder; a service that keeps its rights does, since everybody may make one there. Shown by the same fault and test with another name. The tests' user is refused in Windows' folder by its name as well now, as in the service, so that no fault alone leaves anything there; with the fault planted again 26 tests fail and no
folder is left. The empty folder was removed.

**Twelve captures in the question, nine in the list.** The question counted files, the list captures: three were in the folder `Cloud` a second time. The import stores each once; it said "9 imported, 3 in the database already". Now a file is not offered whose capture belongs to a record with a file of its own that is there. Then the
question, the progress and the result say nine. The page asks again when the service has read the folder, since it knows the copies only then, and the scan says so when it finds one. In a folder the service does not watch, copies are found by the import.

**A capture that was in the folder and in no list.** Found on the way, and from this day's work on the import: the service remembers a copy as a file of the record that has its capture. When the file of that record was overwritten with another capture, the record became that one, and the copy was still taken for its
own. The same where a file was moved aside for another one between two scans. Three tests failed; such copies are forgotten now, and a scan deals with changed files before new ones.

**Verification.** All tests of the services, Release: 2,948 passed, 30 skipped as before; both services build. The page: 401 unit tests, and the 82 browser tests of the first start, the list and the settings. Planted faults: two for the folder, six for the records and three in the page, all found.
The page in Edge against the real service in a copy of its own, with 120 made-up captures of which 80 were there twice, opened while the service still read them: the question went from 200 to 120, where the list was. The first try stopped at 128: the last word of the scan came while the page was still waiting for an answer, and an Angular
resource takes no second request then. It asks once more now when it has the answer. A copy of the owner's folder in a temporary one: 12 files, 9 in the list, 9 in the question, 9 of 9 imported; his folder is as it was.

**Known gaps.** The corrected script has not run with administrator rights, only its rehearsal. Other places of the page reload a resource on an event in the same way and can miss the last of two that come close together (`core/settings/app-settings.ts`, the games of the record list); seen by reading, not tried, not changed.

## 2026-12-25 - W2: the setup of 2.0, which replaces 1.x

**Scope.** `CapFrameX.Service.Windows/installer` anew (`Build-Setup.ps1`, `Package`, `Actions`, `Bundle`, `Test-Setup.ps1`, README), `tests/CapFrameX.Setup.Actions.Tests`, `version/Version-2.0.txt`. The former package, which installed a Windows service, is gone.

**Decided by the owner** (D7): the old version has to go in any case, and be tidied up after; 2.0 asks whether to take the old data over into the database, and lets the user choose the mode it starts in. The setup does the first half. The questions are the application's, at its first start: the data are the user's, and the setup is an administrator.

**How 1.x goes.** Package and setup have the identity of 1.9's, so Windows removes both. That matters where they differ, as on the PC this was built on: the setup of 1.9.2.3 is registered with the package of 1.9.3.3. What Windows does not take along is listed in the README: the task of 1.x, every registration of our Vulkan
layer, four variables of the user for logging. The task is the one that would have hurt: it starts `CapFrameX.exe` as administrator, and that is 2.0's desktop program afterwards. Who had 1.x start with Windows has the service do so.

**In one transaction.** 1.9's own setup removes the version before first and installs then; where that fails, there is none. Here the removal belongs to the installation, and the task of 1.x goes only when all went well.

**Self-contained.** 1.x' users have .NET's runtime for desktop programs and not the one with the web server. The service brings its own now; the setup has 196 MB and fetches nothing.

**Verification.** The tables of the finished packages read out, and all 563 files compared with the payload by their hashes. 40 tests of the steps: folders, registry, tasks, how a running service and a hidden window are asked. The setup's first page looked at on a desktop that is never shown; it recognised the 1.x on this PC.

**A fault found on the way.** MSBuild took the package that was there although it was to be built with other constants. So the first setup for a trial had the real package in it, and would have replaced the installed CapFrameX. It was never started. Both have folders of their own now, and the finished package is asked for its identity by the build and by the test.

**The first real run** (`Test-Setup.ps1`, two minutes, one prompt, beside an installed 1.9). Installed, updated while window and service ran, and removed while they ran; the service answered after 3 s without a prompt, the first start asked its questions and named the captures of 1.x, and 1.x, the settings, the database and the
captures were as before. It found one fault: a folder outside Program Files stayed behind, empty. Windows Installer removes by itself only folders it has made, and this one is made by `OwnFolder`, to have its permissions from the first moment; the package says now that it goes. Two other failures were the trial's: it did not ask its own
task whether to start with Windows, only to keep 1.x' wish out, so an update of a trial always lost it, and the script expected the permissions written in another way. The script now updates in a folder of its own as well, since that folder is removed and made again there. The second run, twenty minutes later with the corrections, had nothing to complain about: all 65 checks, in a chosen folder and in Program Files.

**Known gaps.** The replacement of a real 1.9 has not been tried yet. A folder the user chose is not remembered for an update, as in 1.9. Not signed. No update from within the application. What 1.x leaves in the user's folders (packages of updates, the index of its records) the service tidies up, which only the replacement of a real 1.9 can show.

## 2026-12-25 - Captures in the database, and out of it as files

**The decision** (the owner, 2026-12-25): "Nur Datenbank." What was put to him: "Es entstehen keine Dateien mehr. Wer eine braucht, exportiert sie." It holds for Windows and Linux. What follows from it is in the UI plan, 5.2 and 5.4.

**Built.**
- `CaptureRecorder` stores a finished capture, and an aggregate, as a record that holds it. `ICaptureRecordWriter` answers with the record, or with a file and the reason. `StoredRecordFactory` is the one place that knows how a held capture lies in the database, and `RecordFileParts` the one that makes its text:
  packing would touch these two.
- `RecordExporter` with `GET /api/records/{id}/file` and `POST /api/records/export`. The page: the menu of a card, the line below the list, the Export menu of the analysis, Settings.
- `DatabaseMigrationService` ends the start of the service at a database that is damaged, that cannot be opened, or that is from a later version, each with an exit code of its own (6, 7) and words in the desktop program.
- The texts: the capture folder in the settings, the note of the edit dialog, the empty list, the aggregate, the run history. "Show file in folder" is only there for a record that is a file.

**Decided on the way.**
- *An archive and no folder* for several captures. Writing into a folder would have been a second route that takes a path. The archive is not packed as tightly as it could be: of real captures the fastest way leaves 40 % at 200 MB a second, the next one 26 % at 46.
- *The archive says at its end whether it is whole.* Its answer has begun long before the last capture is read, so a failure cannot stand in its head. The page saves none without that line.
- *Two seconds* is what the recorder waits for somebody else who uses the database. Windows gives the service five at the end of the session, for everything.
- *The columns of a capture are written side by side*, on up to four threads. The first version took 4.7 s for an hour at 200 frames a second, where the file had taken 2.7 s; at the end of a session that would have lost the capture. The text is the same, letter by letter, and a test compares them.
- *What the file was called stays the name of the record*, in the list and for an export, though there is none.
- *"Open folder" below the list became "Export all"*: the captures are not in that folder any more. The settings have it beside the folder.
- *Where both the database and the folder are full, the capture is lost*, as it was before. It stays in the memory of the run history until the service ends, but nobody can save it from there. Not built.

**What a database in trouble did, tried with one of every kind** (before / now):

| The database | Before | Now |
|---|---|---|
| no database, its beginning gone, its first page damaged, cut in half | the service ended with 1, "ended with an error"; the file unchanged | ends with 6: "CapFrameX cannot open its database"; the file unchanged; the log names it |
| from a later version | **used as if it were its own** | ends with 7, and says so; nothing written |
| another program has it for itself | as the first line | as the first line |
| damaged further in | starts; what lies there fails when it is read | the same. A look at all of it at each start would cost seconds. A capture that is refused becomes a file |
| only to be read | starts | starts; captures become files, with the reason |
| gone, or an empty file | **a new, empty one is made** | the same: from the outside it is a first start. See below |

Nothing in the service deletes a database or puts another one in its place, and neither does the setup.

**Recommended, not built.** (1) A copy of the database before its form is changed by an update: decided and built, see "A copy of the database before an update changes its form". (2) A word to the user where the database is gone although there are settings from before. (3) Packing: decided and built, next entry.

**Verification.** All tests of the services, Release: 2,982 passed, 30 skipped as before; both services build. The page: 409 unit tests, 396 browser tests, 6 skipped, which need a running service; the chart and comparison gates were not run. The desktop program: its five test programs.
Planted faults, 17 in a copy: each is found, one only as a test without an end, which has one now.
- *A real service in a copy of its own, the page in Edge without a window:* 200 made-up captures (221 MB) taken in and exported with "Export all": an archive of 110 MB after 3.1 s; none of the 200 differs from the file it came from. The service went from 138 to 387 MB at its peak.
- *The desktop program on the desktop that is never shown*, with the same service: its save dialog, cancelled (nothing is left) and with a name of the user's (the archive is whole).
- *The service's program* with a database from a later version and with a damaged one: ends with 7 and 6, the file unchanged; with the whole one again it has its 200 records.
- The owner's own captures were only read, and are as they were.

**Measured**, from the end of a capture (without the 2.5 s it waits for late frames) at 200 frames a second with 40 sensors:

| Capture | As a file | written | in the list | In the database: stored and in the list |
|---|---|---|---|---|
| 20 s | 0.4 MB | 0.02 s | 2.1 s | 0.02 s |
| 5 min | 6 MB | 0.2 s | 2.5 s | 0.2 s |
| 30 min | 37 MB | 1.2 s | 4.9 s | 1.5 s |
| 60 min | 74 MB | 2.7 s | 8.1 s | 2.7 s |

The next capture can begin when this one is stored, which takes as long as the file took. The memory it needs for that is about the same too.

**Known gaps.** On Linux nothing was run on a PC; the service there builds, and the shared tests pass on Windows. The desktop program's new page for a database in trouble was not seen in its window, only its words and codes are tested. `Test-ServiceLogon.ps1` looks into the database now and has not run since.

## 2026-12-25 - The measurements in the database are packed

**The decision** (the owner, 2026-12-25): to "Soll die Datenbank die Messdaten gepackt speichern" the answer was "Ja, packen", after the condition "Die Metadaten müssen schnell geladen werden können."

**Built.** `PackedText` packs what `SessionRuns` holds of a run with Zstandard, which .NET 11 has built in, and is the one place that does. `StoredRecordFactory` calls it. The columns lost the "Json" of their names (migration `PackCaptures`) and hold bytes. Nothing of `Sessions` is packed.

**Decided on the way.**
- *A checksum for each part*, four bytes. Of 1,500 turned bits in a packed capture 1,046 gave other numbers and no error without it, and none with it.
- *Level 1 and not the default, 3.* For columns of numbers it is the better one: frames of the owner's captures 25.5 % at 160 MB/s against 26.6 % at 95.
- *Captures from before stay as they are* and are read by their first letter. To convert them would copy every capture once; 2.0 is not out, and only developers and testers have such a database. Whoever wants his small imports his captures anew into an empty one.
- *The columns are still declared as text.* SQLite keeps bytes in them as they are, and another declaration would have had the whole table copied. The migration takes no time that could be measured (200 captures, 222 MB: starts between 1.6 and 2.8 s with and without it). A version from before finds a migration it does not
  know and ends with 7, instead of taking packed captures for empty ones.
- *A damaged capture* stays in the list with everything it shows. Opening, exporting and aggregating say which part of which run cannot be read. Deleting it works, and what can be read of it is in the file for the trash. The scan goes on, and keeps its numbers.
- *What an import takes* is said by the packed size, a third of the files, in the first start, the settings and the check of the drive.
- *Not read straight out of the stream.* Tried: no faster, and a fifth less memory for an hour of a game, nothing for twenty seconds.

**Measured** (made-up captures, own service copy): 200 captures of 221 MB are 73 MB in the database, before 222. Imported in 25.6 s against 24.4, processor 73 s against 65, peak 418 MB against 358. The list of 200 answers in 31 ms against 28, both with the way over HTTP. An hour at 200 frames a second is stored 2.6 s after its end, where the file took 3.3 in the same run,
and is 24 MB instead of 74; opening it takes 2.5 s, of which 0.2 are unpacking.

**Verification.** Services, Release: 3,004 passed, 30 skipped as before; both build. Page: 409 unit tests; the browser tests of the first start, the settings and the list (85), the others not again. A database of 200 captures from the version before, opened with this one: the 200 exported files are the same as from the packed one. Planted faults: ten,
nine found; the tenth took away a check that another one makes already, and it is gone.

**Linux.** Neither PC answered, so nothing ran there. The service builds for `linux-x64` with the runtime in it. The native library of that runtime (11.0.1) offers every function of Zstandard the managed one calls and needs only `libc` and `libm`. `PackedTextTests` reads a part that was packed on Windows and knows no operating system; it is there for the next run on a Linux PC.

## 2026-12-25 - A copy of the database before an update changes its form

**The decision** (the owner, 2026-12-25): "Ja, sichern", to "Soll 2.0 die Datenbank sichern, bevor ein Update ihren Aufbau ändert?" with "2.0 legt vor so einer Änderung eine Kopie der Datenbank an. Das kostet kurz Zeit und vorübergehend so viel Platz, wie die Datenbank groß ist". What it does is in UI plan 4b, the exit codes and what the
window waits for in Windows service plan 2.3.

**What Entity Framework leaves behind** (tried with three migrations of a test's own):

| | The database |
|---|---|
| the second of two pending steps fails | the first is through and stays, with its entry in the history. Each step is a transaction of its own |
| the service is killed in the middle of a step | that step is rolled back; those before it stay; **the row in `__EFMigrationsLock` stays as well, and every later start waits for it without an end** |

The second line was a fault from before this: a service that was ended in the middle of a change, by a logoff or a crash, would never have started again. The row goes now before the change begins. Nobody else can hold it, since there is one service for a folder (`ServiceInstance`).

**Built.** `DatabaseCopies` (the copy, its name, whose it is), `DatabaseStamp` (two numbers in the head of the file), `SqlWatch` (a long statement says that it goes on, and can be ended), `ServiceProgressFile`, exit codes 8 to 10, and in the desktop program the waiting and the words.

**Decided on the way.**
- *SQLite's backup interface and not `VACUUM INTO`.* It copies page by page, so it can say how far it is and stop at once. It copies a damaged page as it is, where `VACUUM` would fail: an update is no reason not to start with a database that worked.
- *A mark in the file, and not only its name.* It says that the service made it, and whether the change is through. By that a copy from before the first of two steps is not replaced by one of the state in between, and a database the user puts aside under such a name is never touched.
- *The database says which version worked with it last* (`user_version`, 20005015 for 2.0.5.15), written at the first start of each version. Nothing said so before, so the first copies of databases from today have no version in their name.
- *A database that is found damaged keeps its copy.* 14 days say little by themselves, so SQLite looks through it before the copy goes (1.6 s for 1 GB).
- *At most one*, as the owner was told, also where a second update comes within the 14 days. The copy is then from before the second one.
- *Not all steps in one transaction*, which would leave nothing behind when one fails. Entity Framework refuses that where a step rebuilds a table on SQLite, as `AddRecordSource` does (tried), so it would hold for some updates and not for others.

**Measured** (own copy of the service, a database of 1 GB from the version before, a laptop): ready after 10.7 s, 14.8 s in the first of four runs; without a change 2.4 s. 7.5 s of it are the copy, 0.4 s the change. 50 MB of memory at the peak. The longest silence between two words was 1 s, and the window gives up after 30.

- *Killed at 41 %:* what was there of the copy is gone after the next start, which makes a whole one; all 1,024 captures are there.
- *The end of the session* at 20, 40 and 60 %, told to the service's window as Windows tells it: answered after 0.16 to 0.17 s, exit code 0, no part of a copy left. The next start does all of it.
- *The desktop program on the desktop that is never shown:* counts from 5 to 99 % and shows the application. It shows 8, 9 and 10 in its words, and the end of the log with the name of the copy.

**Verification.** Services and setup, Release: 3,076 passed, 30 skipped as before. The five test programs of the desktop program. Nothing of the page changed, so its tests did not run again. Planted faults: 32 in the service and 15 in the desktop program. One in the service is not found and is none: an error of the copy is told twice, by its step and by its end. Two others made a test of ours wait without an end; both tests have one now. One showed that no test had a real database of the user's under such a name; there is one now.

**Not checked.** A drive that is really full: there is a test with a file that may not grow, and one with a made-up number for the free room. The service as an administrator: the rights are tried with the user the tests make up, links in the place of the copy included. A setup that updates an installed 2.0. Linux: neither PC answered; the tests, one for the permissions of
the copy among them, are there for the next run.

## 2026-12-25 - What 1.9.4 corrected since the 23rd, in 2.0

**Scope.** `release/1.9.4` (`01c7702d`) merged: 88 commits, nearly all about the pages of 1.9. The services compile two things of it, the English texts and a new helper; PresentMon 2.6.2 was here already. The only conflicts were in `external/CapFrameX.OSD-prebuilt`, which stays the one of this line (OSD `613c944`,
with both corrections 1.9.4 got). Then every correction was held against 2.0: two of the faults were here too, and two of the improvements were worth having.

**Corrected.**
- *The distribution showed frames where there were none.* The service sends the bins that have frames, and a chart joins its points by a line. In a capture with hitches of 72, 79 and 146 ms that was a rising line from 40 to 146 ms. The service sends the line with its zeros now (`FrametimeDistributionLine`, as 1.9.4).
- *A decimal comma was dropped.* The number field of an English browser takes none, and the desktop program is always English: 16,7 became 167, and 3,5 as the stuttering factor 35. `core/decimal-comma.ts` puts a point in its place, once for every number field there is or will be.

**Taken over.**
- *Names of their own in a legend* (`distinctNames`): captures with the same label get the game beside it, or the time they were taken, to the second where the minute is not enough. In the legend, the readout and the picture of the charts, and where the baseline is chosen. The rows keep the short label, since game and date stand below it.
- *Every word of a search on its own* (`core/search.ts`, and `RecordLibrary` for the captures): sensors, by what they measure as well, processes, overlays, settings and captures. The pickers of the editor did that already, each with lines of its own; they share these now.

**Here before, or not a fault of 2.0.** The question before a capture is deleted, the sections by game, the reason beside a run that does not count, the overlay that comes back after a capture (it follows the state and keeps none), the reason why it is not drawn.

**Not taken over.** The lines of refresh rates in the distribution. Resizable BAR, HAGS and Game Mode, which the service sends and no page shows. The newer packages. 1.9.4 writes "frametime" everywhere and 2.0 "frame time": the owner has been told, and has not decided.

**Verification.** Both service solutions; services, setup and Linux project: 3,082 passed, 30 skipped as before. The page: lint, 416 unit tests, 399 browser tests passed. One fails, the frame rate of the list with 5,000 captures: it wants 58 and got 57, and so it does without these changes, on a PC where an empty page gets 56.
A second one read the report's table before it was drawn anew, now and then and here before as well; it waits now. The curve of the capture named above was drawn before and after with the page itself.

**Not checked.** The desktop program with a German keyboard: the comma was tried in Edge, in English and in German. Linux: neither PC answered.

## 2026-12-25 - Updates by CapFrameX itself

**Scope.** The owner: "Wenn du damit fertig bist Updates aus dem Programm umsetzen und RTSS als Renderer einbauen". This is the first of the two. What it does and why is in Windows service plan 2.5, the routes in the route review.

**Built.** `UpdateCatalog`, `AppUpdates` and `UpdateWatch` (`Service.Application/Updates`), the port `IUpdateInstaller` with `WindowsUpdateInstaller` and `NoUpdateInstaller`, `/api/updates`, the event `updates.changed`, the settings `updates.automatic` and `updates.betas`, `--open-window` of the service, `CFXSTART` and
`RemoveUpdates` of the setup, the page Updates and the hint in the status bar.

**Taken from 1.9 and not.** Its list, its rules for a package and its check of the signature. Not its marker for the next start (1.9 has to defend that with a question before its window is there), nor its folder in the user's profile, nor the arguments of the list. Its service is one class of
700 lines with the texts of six languages in it; this one is written for the port, so that Linux says who updates it.

**Verification.** Services, setup and Linux project: 3,141 passed, 31 skipped, one of them new, which needs administrator rights. The page: lint, 419 unit tests, 408 browser tests; the frame rate of the list with 5,000 captures fails on this PC, as in the entry before.
The server and the installer are played by the tests; the signature is tried with a program of the publisher's, one of Microsoft's, an unsigned one and one that was changed after it was signed. Planted faults, 28: four were not found at first and showed three tests that proved less than they said, and one that was missing.
What is still not found changes nothing: the checksum is compared twice, and a list that is too long is no list once it is cut.

**Not checked.** An update from one installed version to the next: it needs two signed setups and the owner's PC. The live list was read once and has no 2.x in it yet.

**2026-12-26, the setup.** Built once the WiX packages were there again. In the finished package: `CFXSTART` goes from the setup's command line into the package and may do so (`SecureCustomProperties`), `RemoveUpdates` runs before the files go, and not where another version comes, and the DLL of the steps has it.
Reading the setup's rules again showed a fault of the updates: it does not remember the folder CapFrameX is in, and the service did not name it, so an update would have moved CapFrameX to Program Files. It names it now. `Test-UserRights.ps1` did not run the new test for the updates' folder, and does now.
`Test-Setup.ps1` calls its update as the service does, with `CFXSTART=1`, and looks whether the window comes back by itself with the user's rights.
`Build-Setup.ps1` kept a finished package open, so a second build in the same window failed, which is how its README has the two trials built.

**2026-12-26, the run on the owner's PC.** `Test-Setup.ps1` with real administrator rights, one prompt, beside an installed 1.9: every check passed. A folder chosen on the drive stayed the folder of CapFrameX after an update. The update called as the service calls it, while window and service ran, took 31 s;
both were ended in order, "starts with Windows" was still on, and the window was open again by itself, with the user's rights. Nothing was left after the removal, and settings, database, hook copies and 1.9 were as before, also compared with a copy made outside the script. Both trials have the same files in them,
only the setup's version differs. **Still not tried:** fetching and checking a signed setup before that, a downgrade, and `Test-UserRights.ps1` with administrator rights since it has the test for the updates' folder.

## 2026-12-25 - RTSS as a way of the overlay (W9.7)

**The decision** (the owner, 2026-12-25): "Wenn du damit fertig bist Updates aus dem Programm umsetzen und RTSS als Renderer einbauen". What it does is in Windows service plan W9.7.

**Built.** Shared: `Overlay/Rows` (`OverlayRowReader` reads the rows off a design, `OverlayRowValues` writes the readings, `OverlayRowsPicture` makes a design of them for the preview), `OverlayWay.Rtss`, `rows` in the question for a preview. Windows: `Rtss/RtssMemory`, `RtssText`, `RtssServer`, `RtssRenderer`,
`WindowsOverlayBackend` as the one who chooses, `AdministratorsFolder` for the check of a program that is not ours. The page: the fourth choice, the state, the preview as rows.

**Found on the way.**
- *Groups are not in the containers.* 33 of the 35 shipped designs have a single container around everything; what makes a group to the eye is the picture behind it. So that is what is asked.
- *An outline is drawn as copies.* The Performance Strip has nine texts for each outlined one. The same thing that lies over itself is one now.
- *Dark texts.* Most designs write dark on bright tiles. Without the tile such a text would be lost in a game: it keeps its hue and gets lighter.
- *What is missing was hidden behind "No game is presenting".* A way that would fail in any game says so before there is one now, also the others.
- *Four choices did not fit* where three had: the space beside a label is only a minimum in a control that shares out a width.

**Other than asked for.** The proposal was a sentence or a preview of the rows; it is both. RTSS can do more than rows: its own editor puts layers with coloured backgrounds and rounded corners at places of their own (`<P>`, `<E>`, `<B>`), so that a design could look much more like itself. Not built, since it depends on the font the
user has there, and nobody has seen the rows in a game yet.

**Verification.** Services, setup and Linux project, Release: 3,486 passed, 32 skipped: two more than before, those that need the real RTSS. The page: lint, 416 unit tests, 400 browser tests; one fails as before, the frame rate of the list with 5,000 captures on this PC. 44 planted faults, all found: one of them, a memory whose
offsets are believed, by the end of the test program with an access violation.
- *A real service and the page in Edge without a window*, with a memory of another name in the place of RTSS' and without the start of any program: the preview is the rows; the place of a killed service is empty after the next start, those of others and of 1.x are as they were; what is missing is said before a game runs.
- *The fields of the memory* are where the compiler puts those of `RTSSSharedMemory.h`.

**Not checked: RTSS itself.** It was not started, and its memory was never opened while it ran. What only it can show: whether a layer in a corner has its margins as meant (the top left corner is 1.x's way and known), whether numbers line up, the columns of the cores, the size of the gap between groups. `RtssHostTests` asks for all of it in a Direct3D
program of ours and takes pictures: about two minutes, no administrator rights, and RTSS has to be started by the user before. Nor a game, nor a PC with MSI Afterburner beside it.

**For the owner.** The run above. And whether a design should look more like itself in RTSS (above), once the rows were seen.

## 2026-12-26 - The rows in the real RTSS

**Scope.** The run W9.7 left open: `RtssHostTests` with RTSS 7.3.5 on the owner's PC, zoom 2, its own statistics and its background switched on. RTSS shows the rows, the charts and the columns of the cores. Four things were wrong.

- *The test.* It gave the backend the design before the way, so that all six ended before RTSS was asked for anything. The service does it the other way round. It also held pictures against each other, and the background of the test program goes up and down.
- *Right and bottom.* The margins had the wrong sign, and the rows were cut off by as much as the margin.
- *The columns.* With a margin on the left, RTSS' tabs do not line up; without one, a number began right behind the longest name. Names have a width now, the one the page's preview has.
- *The end.* The line break after the last row was an empty line of the layer once something came after it.

**How it was measured.** RTSS' own editor draws its preview with functions of `RTSSHooks64.dll` (`InitPreview`, `RenderPreviewBeginD3D9`, `GetPreviewStats`, see `SDK/Plugins/Client/OverlayEditor`), into any Direct3D 9 device and with the user's settings. In a window that is never shown they gave the same faults as the
pictures of the run, to the pixel, and so could answer for the correction: 53 variants of the tags, and 45 pictures of the shipped designs. In each corner the rows have the same size, and the margin of 20 is 40 pixels on every side.

**Verification.** `RtssHostTests` again with the corrected rows and the real RTSS, in Direct3D 11 and 12: all six passed, and the pictures were looked at. Overlay, application, API and shared tests: 1,856 passed, 21 skipped.

**Not checked.** A game, MSI Afterburner beside it, another font than Unispace, RTSS' display in another corner than the upper left.

**The background, the same day.** With RTSS' "fill" switched on it was behind the rows in the upper left corner only. The owner wants it everywhere. `RtssProfiles` reads whether it is on and its colour, and the rows ask for it themselves, with half a letter of room beside them and a quarter of a line above and below.
The upper left corner is one like the others since: its margins are counted from the edge of the picture and no longer from where the user has RTSS' display. A test that lets the text end wherever it can showed that the end of a full one could be left out; it has its room now.
Overlay tests 218 passed, 14 skipped; Platform 365 passed, 18 skipped (the starter was not built there); the page: lint, 419 unit tests, the 35 browser tests of the overlay. Eleven planted faults, all found. 43 pictures of the shipped designs in RTSS' preview, with the owner's setting: the background ends 40 pixels from the edge in every corner.
**Not checked:** the background in a program, and a change of it in RTSS while a game runs: that RTSS writes its file at once is taken from how its own hooks learn of it.

## 2026-12-27 - The comparison's variances, changes that got lost, and RTSS switched off

**Scope.** Three points that needed neither the owner's PC nor a decision. The service: `AnalysisService`, `VarianceShareDto`, `RtssProfiles`, `RtssRenderer`. The page: `features/comparison/comparison-variances.ts`, `core/reread.ts` and the stores that use it.

**Variances.** The tab the mockup has between the L-shape and the distribution, open since 2026-12-08 for want of an endpoint. The shares are 1.x's `GetVariancePercentages`, handed over as 1.x's comparison does it: run by run, inside the range, without what is no frame time. They come with the details of a record's
analysis, so the record index does not pay for them. Outliers stay in, whatever the request says: without a long frame its neighbours would stand side by side, and that is a difference nobody recorded.

- *A bar and the numbers beside it, in one table.* What tells two captures apart is often a tenth of a percent above 12 ms, which no bar shows. The headings carry the colours of the bar's steps and are the legend. Every capture has a row, also beyond the eight of the charts.
- *The steps are one hue from little to much* (`--cx-step-1` to `-5`), not 1.x's blue, yellow and red: the captures' own colours stand in the same row and say who, these say how much. Checked on the cards of all looks for even steps in lightness and for contrast against the card.
- *The bar is the whole, from 0 to 100 %*, as in 1.9.4. 1.x's "Auto scale", which cuts it at the left, is not taken over. The table as CSV and on the clipboard has the variances after the metrics; the tab itself has no picture to save.

**Changes that got lost.** An Angular resource takes no second request while it waits for an answer, and that answer may be from before the change. Of two changes that came close together the last one was not shown, until something else happened. Noted on the 25th for the settings and the games of the filter; the report and the
open record had it too. `rereader` asks once more when the answer is there, and for the settings not before an own change is through, whose answer throws away the request that is on its way. The saved comparisons read their list without a resource and took whichever answer came last; it is the one to the last question now.
`AppSettings.saving` counts: with two changes on their way it ended with the first.

**RTSS switched off.** The overlay said "Drawing" where "Show On-Screen Display" is off in RTSS. It is in the files the background is read from, so it says so now, and whether it is for this game alone. The text stays in RTSS' memory and is there as soon as the user switches it on.

**Verification.** Services, setup and Linux project: 3,584 passed, 33 skipped as before. Among them the variances of every capture in this PC's folder against 1.x's provider. The page: lint, 428 unit tests, 409 browser tests. Three more failed, those that measure frame rates: the laptop was on battery, where
an empty page gets 40 fps. Four faults planted in the page, all found.

**Not checked.** The three frame-rate tests on mains power. The variances in the running application: the browser tests answer for the service. The switch in the real RTSS: which key it is comes from the header of its SDK's profile interface.

## 2026-12-27 - Captures from one user to another, in a file

**The decision** (the owner, 2026-12-27): the exchange of captures without a web server, as a file. What it is and why: UI plan 4c; the routes: route review, "Captures for somebody else".

**Built.** Service: `SharedFile` (the form of the file), `CaptureShare` (writes one, says what is in one, takes captures over), `RecordImporter.ImportTextAsync` for a capture that is no file of this PC, `ShareController`. Page: `src/app/share` (client, dialog, dragging a file into the window), the view Share in the place of
Cloud, "Share…" in the menu of the list and "Share with its captures…" in that of a comparison. Desktop program: the file it is started with, `cxHost.files.opened`, `/host/opened`. Setup: the ending `.capframex`.

**Found on the way.**
- *The desktop program would have refused to save the file*: it only saves endings of a list.
- *The page's first load grew from 382 to 510 KB* when the window itself knew the dialog. What opens a file is loaded when there is one.
- *`StreamReader` can open files by their name*, so the architecture test refuses it in shared code, also for a stream. The text is counted and decoded without it.
- *Every view has a list now.* Two browser tests asked for one without, which was Cloud; what they asked is gone with it.

**Verification.** Services, setup and Linux project: 3,610 passed, 33 skipped as before. The page: lint, 431 unit tests, 421 browser tests and 7 of the kit, those for frame rates among them. Files that are damaged, broken off, of a later version, with names that lead out of the archive, with a text that unpacks to 64 MB, with
a thousand captures too many: refused or harmless. The desktop program with the real service on a desktop that is never shown (`measure.py hidden Q18`): a file at the start, another one while the dialog is open, a program, one that is not there. The setup was built, and the package has the ending.

**Not checked.** The setup itself, for which the trial has an ending of its own and `Test-Setup.ps1` a check. A double click in the Explorer. Dragging a file into the real window: the browser tests do it in Edge. The dialog for saving in the desktop program with this ending. Linux has no desktop program yet, so there it is
the page in a browser.

**The same day: no tab.** The owner: "Wir werden die Account Funktion mit Capture Upload usw abschalten mit der 2.0. Das Auth Management ist komplett veraltet. Das heißt, wir brauchen keinen Cloud Tab mehr." The view Share, which stood in the place of Cloud, is gone as well: `ShareDialog` asks for the title and the note
wherever captures are listed or open, and a button above the list opens a file. 2.0 has no account and does not know the numbers of 1.x' uploads, so whether to download by one is no question any more. The rail has eight entries, and Ctrl+9 opens nothing.

**Verification**, together with the ignored programs and crash reports below. Services, setup and Linux project: 3,643 passed, 33 skipped as before. The page: lint, 433 unit tests, 429 browser tests and 7 of the kit. The one for the frame rate of the list failed beside the others and passed twice by itself.

**Open.** 1.9 keeps its sign-in in `OAuthToken.dat`, in the folder it was started in, which is the program's: encrypted for the user, but nobody removes it when 2.0 takes its place. Nothing in 2.0 reads it. The setup could remove it by its name.

## 2026-12-27 - The list of ignored programs and crash reports, through the new server

The owner: both go through the Strato server from now on, and the names of games' processes no longer matter. What was built is in the Windows service plan, 2.6; the server's part is on the branch `claude/ignored-processes-and-crashes` of
CapFrameX.UpdateServer and is not deployed.

- `ProjectServer` is the one way there besides the updates: the address is in the program, no redirects, limits for every answer. `IgnoreListExchange` fetches the list and sends suggestions, `CrashReports` keeps, shows and sends a report.
- New in the settings (Capture): "Keep their list up to date" (on) and "Suggest my changes" (off), 1.x' defaults. New routes: `GET /api/crash-report`, `POST /api/crash-report/{id}/send`, `DELETE /api/crash-report/{id}`.
- Tried with the real code of the server on the development PC: the list fetched (the same 476 names, its own programs included) and not fetched twice, two suggestions counted, a report of 230,000 characters sent and stored, a name added on the server and given out at once.
- `WindowsCrash` was tried on entries that were in this PC's event log. They showed that a copy of the service elsewhere has the same name there, so the path is compared.
- Not tried: a real end of the service with an error, with administrator rights, up to the question in the window; the real server.

**Verification.** Services, setup and Linux project: 3,617 passed, 33 skipped as before. The server: 39 passed. The page: lint, 430 unit tests, 419 browser tests and the 7 of the kit. Three of the browser tests failed in the large run
on a loaded PC on battery (two ran out of time, one measures the frame rate) and passed by themselves.


## 2026-12-27 - What 1.9.4 corrected since the 25th, in 2.0

**Scope.** `release/1.9.4` (`53d33425`) merged: 68 commits. The only conflict was the index in `CLAUDE.md`. The services follow three things of it: the statistics take their samples as `MetricSamples`, the overlay status asks whether the overlay is on, and the system information asks for the selected graphics card.
The hardware code was brought over with `sync-hardware-copy.py apply`. Then every correction was held against 2.0.

**Corrected in 2.0, too.**
- *"CPU Total" fell to 0 %*, and single threads read up to 43 points wrong. The new `CpuLoad` comes with the hardware copy.
- *A capture could hold frames of another moment.* `CaptureWindow` chose the swap chain by all frames it had: those from before the start and those that arrive after the stop as well. Only the frames between start and stop count now, and without one there is no run.
  A pause around the start was taken off the end, and a capture shorter than the pause was lost.
- *The last frames of a capture could be missing.* PresentMon's frames arrive in waves about a second apart, some up to 4 s late on a Core Ultra X7 358H, and the stop waited 2.5 s. It waits until a frame from after the end is there now, for another 2.5 s at most (`GatherLateFramesLimit`), and no longer once the game has ended.
- *Resizable BAR of an integrated GPU* read as partial or off. It is "Not applicable" now, by 1.9's rule. 2.0 has no selected card, so all cards count.
- *A run history that fails* cost the capture. It is saved on its own then.
- *Settings could get lost.* Two changes at once wrote the same temporary file. A file that could not be read was written over with the first change: it is kept as `ServiceSettings.damaged.json` now, and one that another program holds is tried again for two seconds.
- *A number field left empty in the capture view* sent 0: no start delay, or a capture until stopped. It shows the stored value again, as the settings page did already.
- *The L-shape over the frame rate* was called frame time, in ms.

**Taken over.** The row of averages in a report has the number of frames.

**Comes with the code both compile.** An overlay hidden by its hotkey reads as hidden and not as being tried.

**Not a fault of 2.0.** Captures lost beside a program that presents a lot: the service subscribes to the frames of the target alone. The metrics of run history and aggregation that were computed from the wrong data: 2.0 offers only those of frame times. The hotkeys in CapFrameX' own windows, the start during a countdown, closing
during a capture, limits for delay and capture time, the decimal comma, the black line. The pages of 1.9, its MCP server and its cloud have no counterpart.

**Verification.** Services, setup and Linux project: 3,625 passed, 45 skipped as before the merge on this PC. One test (`IgnoreListExchangeTests`, once a day) failed once in five runs of everything, on a busy PC, and never in 40 runs by itself. The page: lint, 434 unit tests, and the 172 browser tests of capture, analysis, comparison, report and settings; the others were not run.
The new tests of the capture fail with the former code. The project of 1.9 still builds. Live, the orchestrator with the real PresentMon and a cube at 60 fps: 12 of 12 captures complete, every frame a neighbour in the stream; four waited longer than 2.5 s, the longest 4.1 s. This PC (Arc B390) answers "Not applicable" for resizable BAR.

**Not checked.** The merged service with a real game, and Linux on a PC. A PC with an integrated GPU and a card.

## 2026-12-28 - What 1.9.4 changed on the evening of the 27th, in 2.0

**Scope.** `release/1.9.4` (`a0a00a05`) merged: 25 commits. The conflicts were the prebuilt designer and its README. The hardware code was brought over with `sync-hardware-copy.py apply`, one file. Then every change was held against 2.0.

**Corrected in 2.0, too.**
- *A device that fails kept its last value.* `LhmTelemetrySource` read the others all the same, but the sensors of the failed one went on with what they had read before, as if it were now: in the live view, in the overlay and in captures.
  They have no value now until the device can be read again. The failure is logged once and not at every read, which is several times a second, and so is its end.
- *The names in the legend of a comparison.* With several games and one of them twice, captures with the same label were told apart by their time alone, and the games were gone. A capture has the game beside its label now where there are several, and the time where its game is there more than once.
  An entry of the legend was cut off after 180 px, and the time stands at its end: it may be 420 px wide now, and a longer one says its name in a tooltip.
- *"CPU Max" and "CPU Clock" of a Ryzen* read 0 MHz or a former clock at the first reading. They have no value then. Comes with the hardware copy.

**Taken over.** The designer's Brazilian Portuguese: Controls and the design model were built anew from the 2.0 line of the OSD repository. 2.0's page is English and has no catalogs.

**Not a fault of 2.0.** Unsaved overlay edits survive an update: the service keeps them (`DraftStore`). Programs with the same name are told apart by their process, so none of their captures is refused. The page says what to do without a capture and what a search did not find, clears a deleted capture, and disables what has nothing to act on.
Its exports of sensors are statistics, without rows that could shift. What is off is not red. The timer of 1.9's web server library is not in Kestrel. On Linux a sensor that cannot be read has no value, and nothing is logged. The switches, tabs and texts of 1.9's pages have no counterpart.

## 2026-12-28 - What 1.9.4 changed during the day, in 2.0

**Scope.** `release/1.9.4` (`216905ad`) merged: six commits, pull request 540 and the chart help that was missing after some starts. No conflicts, and neither the hardware code nor the designer changed. Then every change was held against 2.0.

**Corrected in 2.0, too.** *Pages without a single capture asked to choose one.* Analysis, Comparison, Aggregation, Report and the capture statistics of the sensors did so beside a list that said "No captures yet". They say how to make one now (`NO_CAPTURES_YET`).
`RecordLibraryStore.empty` is true only when the service has answered and holds no capture: a search or a game without a match keeps the request to choose, and a service that did not answer is no empty library.

**Not a fault of 2.0.**
- *Files looked for in the working directory* (1.9: the chart help and the bundled process list, empty or skipped after a start in System32). 2.0 has no chart help, its process list is embedded in the service, and `PresentMonLauncher` starts PresentMon by its full path.
- *Axis titles cut off in a low chart.* The axes have no titles: the unit stands above the axis or after its last value.
- *Chinese characters from two fonts.* Measured in Edge with the font lists of the Windows and the uniform look: Microsoft YaHei for all of them, in simplified and in traditional text.
- *Texts that keep the former language.* 2.0's page is English.

**Verification.** Page: lint, 438 unit tests, and the browser tests of Analysis, the library, Comparison, Aggregation, Report, Sensors and accessibility, with the new `empty-library.spec.ts`. Services: both solutions build, and all their tests pass (Windows 846, shared 2,123, Linux 610, without the skipped ones). 1.9 builds in this line; the 73 tests around its changes pass.

**Known gap.** The new texts were seen with answers made up by the tests, not in the app with a real, empty database.

## 2026-12-30 - Memory modules behind an SMBus the firmware left locked

**Scope.** One commit of `release/1.9.4` (`61b136cb`), without the ones before it. The rest follows in the next entry.

**A fault of 2.0, too.** The service reads the memory through the same code and the same PawnIO module. On ASUS boards with Arrow Lake the firmware leaves the Intel SMBus controller locked, every transfer times out, and the service finds no memory module.
`I801FirmwareLock` frees the controller with one transfer of an older, signed module (`SmbusI801Unlock.bin`). How it works is in `.claude/rules/hardware/memory-modules.md`.

**Modules touched.** The hardware copy through `sync-hardware-copy.py apply` (three files), and the service's project file by hand: it lists every PawnIO module, and one it leaves out is missing without an error. `EmbeddedModulesTests` checks that.

**Verification.** `CapFrameX.Service.Windows.sln` builds, and all its tests pass (3,022, 45 skipped). 1.9 builds in this line; its 540 sensor tests pass, among them the ones with a simulated locked bus. `sync-hardware-copy.py check` finds no difference.

**Known gap.** Not tested on an affected board.

## 2026-12-30 - What 1.9.4 changed on the 29th and 30th, in 2.0

**Scope.** `release/1.9.4` (`aceb5db2`) merged: 22 commits. The conflicts were the prebuilt designer, its README and the rule of the PawnIO modules. Controls and the design model were built anew from the 2.0 line of the OSD repository (`7334276`), the hardware code was brought over with `sync-hardware-copy.py apply` (48 files), and the service ships PresentMon 2.6.3. Then every change was held against 2.0.

**New in 2.0: the mainboard.** Temperatures, fans and voltages of the monitoring chips and the temperature of the Intel chipset, a trial as in 1.9.4, with the switch `LhmTelemetrySource.AreMainboardSensorsEnabled`. None is logged by default.
- *Read only when asked for.* `LhmTelemetrySource` has always read only the hardware somebody has a sensor of. New is `SensorDescriptor.OnlyWhenChosen`: a mainboard's embedded controller is reached by writing to it while the firmware uses it. The live view of the sensors page asks for every sensor and does not wake it; the overlay, a capture and whoever names it do (`SensorHub.Acquire`).
- *Names.* "Mainboard VRM (est.)" is an estimate that new tables may confirm. Designs and captures find the sensor without that note, as in 1.9.4 (`SensorIdentity`). A tile is labelled "VRM" (`OverlaySources.LabelOf`).
- *Volts and revolutions on a tile.* A new tile took its unit from the sensor, but no decimals, and a bar for a fan ended at 100. The model of 1.9.4 decides that now (`OsdReadingDefaults.ApplyNew`), also when a tile gets another sensor.

**Corrected in 2.0, too.** *No frames, and no word about it.* The trace session a crashed Intel service leaves behind blocks PresentMon, and the list of programs stayed empty without a reason. `PresentMonFrameSource` notices that Windows drops PresentMon's events, says what it is and which command ends it, and PresentMon needs no new start afterwards. 1.9.4 has a button for it, 2.0 has not.

**Taken over.** The setup brings the license of AMD's ADLX SDK (`licenses\ADLX.txt`).

**Not a fault of 2.0.**
- *Frame values gone while PresentMon delivers late.* `OverlayFrameMetrics` measures its windows and a pause by the frames' own time and has no limit by the clock.
- *Deselected sensors back after an update.* The settings hold what the user changed, sensor by sensor; a new sensor resets nothing.
- *0 for a sensor nobody reads.* A sensor without a value has none in the API, in the overlay and in captures.
- *A hotkey between rows and tiles.* 2.0 has no such switch: every profile is a design, and the hotkeys go through the profiles.

**Verification.** From clean copies of the commit both solutions build and all their tests pass: Windows 3,044 (45 skipped), Linux 2,746 (7 skipped), run on Windows. 1.9 builds in this line; of its 5,547 unit tests one failed once, `IqrAxis_BuildsTheFrametimeWindowOnce`, while everything ran at once. Its code is that of 1.9.4, and it passed in 11 repetitions, 6 of them under load. The cause was not found. `sync-hardware-copy.py check` finds no difference.
On a notebook (Core Ultra X7 358H) the telemetry source found the chipset sensor and read 40 to 41 °C, each read below 1 ms after the first.

**Known gaps.** No desktop board was read with 2.0. The blockade was only simulated. A value of the embedded controller shows on the sensors page only while something else has it read, and the page does not say why. A capture's sensor statistics call every chip of the mainboard by the name of the board.

## 2026-12-30 - Power measurement devices, and what else 1.x had

**Scope.** What was left of 1.x's features and could be built without a decision, and two things of 1.9.4 that 2.0 did not have.

- *Power measurement devices* (Windows plan 3a, UI plan 4). Powenetics v2 and BENCHLAB, from 1.9's code: the project `Windows.Pmd`, the shared `PowerMeasurement`, five routes, the tab "Power (PMD)", the curves of a capture (`CapturePowerCurves`), three keys of the overlay. The setup brings BENCHLAB's program, 51 MB, with its web server off, and refuses to be built with it on.
- *The comparison from display changes* instead of presents, as in 1.x. A capture has display times only if each of its runs has a valid one (`DisplayTimes`): 2.0's captures have had the column with zeros in it, and were taken for some that had them. The view of one capture has no such choice yet.
- *Errors of the window's own program* are reported like those of the service (Windows plan 2.6).
- *The setup removes `OAuthToken.dat`*, the sign-in of 1.x, which nobody reads any more.
- *Common refresh rates in the distribution*, and *resizable BAR, hardware scheduling and game mode in the status bar*, both as in 1.9.4.
- *The text of a disabled blue button* could not be read, on any page.

**Decisions.** Captures take in what is measured unless the user switches it off; 1.x did it only when told to. A Powenetics is read by a thread of ours and not by 1.9's driver, which would end the service when the device is pulled out.

**Verification.** From clean copies of the commit both solutions build. Service tests: Windows 3,109 passed (33 skipped), Linux 610 passed. The page: lint, 448 unit tests, build (387.16 KB of its 400), 448 browser tests and the 7 of the kit. One browser test failed, `every one of 5000 records is reachable, and the list scrolls at 60 fps`, with 57.8 of 58 frames a second: the state before this work reads the same on this PC, and an empty page only 55.

**Known gaps.** No real power measurement device was here: a Powenetics was played by a stream with the packets of 1.9's format, and BENCHLAB's real program was asked without a device, which it says. It showed no window and opened no port. The payload of the setup was built with it (586 files, 583 MB), the setup itself not, and nothing was installed. The service as a whole was not started, which needs administrator rights. Linux has no such device yet.

## 2026-12-30 - Power measurement has a view of its own

**Scope.** The tab "Power (PMD)" of the sensor view is a view with an entry in the rail, "PMD" below Sensors (`power-view.ts`, `rail-items.ts`, `app.routes.ts`; UI plan 4). It is the first view without a context list. Report and Settings moved on to Ctrl+8 and Ctrl+9.

**Decision.** The owner's, who looked for it where 1.x has it. What was measured with a capture stays in the sensor view, beside what the sensors said.

**Found on the way.** The service as a whole was started with administrator rights for the first time since the power measurement was built. It said that PawnIO could not be started while it ran: the path of its device had one backslash too few since 2026-12-08 (`PawnIoProbe`).

**Verification.** Lint, 448 unit tests, build (387.97 KB of its 400), 449 browser tests (7 skipped) and the 7 of the kit. One of them counts late frames and failed while two other parts of the suite ran beside it; alone it passed. The view was opened against the running service, without an error on the page.

**Known gaps.** Still no real power measurement device.

## 2026-12-30 - The sensor view stands still

**Scope.** The live tab of the sensor view, which the owner found restless and too fast. Service: `SensorHub`, `SensorHistory`. Page: `steady-range.ts` and `sparkline.ts` (new), `sensor-chart.ts`, `sensor-live.ts`, `sensor-model.ts`, `sensor-table.ts`, `sensor-store.ts`, `sensor-view.ts`.

**Found.** A minute of what the service sent was recorded on the owner's PC (Core Ultra X7 358H, 162 sensors).

- The view changed with every read, and showed the one reading that happened to be the last: the processor's power went 2.2, 2.0, 9.9, 3.6 W within two seconds.
- The interval was 250 ms, but the snapshots came 500 ms apart and now and then 260. Reading the processor takes longer than the interval, so ticks are left out. `IntelCpu.Update` sleeps a millisecond before each core's clock, which without a finer system timer is 15 of them, and with 16 cores 250 ms, whether a clock is wanted or not.
- The value axes followed the highest and lowest reading of the window. The sparklines did so as well, so one degree filled the tile's height, and a short history was pressed together a little more with every reading.

**Decision.**

- *A snapshot once a second* (`SensorHub.SnapshotSpacing`, 250 ms before), counted from when it was due, so a late one does not push back the others. The polling interval stays what the user chose: it is what a capture logs, and every reading is in minimum, average and maximum.
- *A value is the mean of two seconds* (`ValueSpan`), and half as far from the one before it as a single reading was. A state, such as whether a power limit holds, is shown as last read. `/api/sensors/history` answers the same means, so the past of a curve looks like what is added to it. Only this view uses it.
- *An axis stays while its curve fits.* It grows when a value does not fit and shrinks when half of it would do. A temperature axis spans 20 degrees at least, a power axis 5 W. This holds for the charts of the PMD view too, which use the same component.
- *Sparklines lie on the window* as the charts do. A load stands against 100 %, a power against zero, a temperature against 20 degrees around it.
- *Decimals of a tile* follow the highest reading of the window and not the value itself; the columns of the table have a least width; a new window keeps the old statistics until the new ones come.
- The curve moves on once a second and does not glide: sixty draws a second would be load on the machine that is being measured.

**Verification.** The recorded minute was played into the page before and after: changes a second 2 and 1, numbers changed a second 24 and 11, pixels changed a second 3.7 % and 0.9 % of the live tab, main thread 14.2 and 12.4 ms a second. Both solutions build. Service tests: 3,286 passed (13 skipped). The page: lint, 459 unit tests, build (387.97 KB of its 400), 449 browser tests (7 skipped) and the 7 of the kit. Left out, because the owner's service was running and tracing, were the capture tests, and those of the overlay, which open windows; neither has changed code below it.

**Known gaps.** The reading still misses every second tick on such a processor. That is so for captures as well, whose sensor log then has a value every 500 ms. The next entry deals with it.

## 2026-12-31 - Every reading of an Intel processor in time

**Scope.** `source/LibreHardwareMonitorLib/Hardware/Cpu/IntelCpu.cs` and the service's copy of it (`sync-hardware-copy.py`), `IntelCoreClockReadingTest` (new), the rule `hardware/intel-core-clocks.md` (new). The library belongs to 1.9 as well, which gets the same change with it.

**Found.** Every read of any sensor of the processor waited a millisecond before each core's clock. `Thread.Sleep(1)` took 15.62 ms on the owner's PC (median of 100) and 16 of them 249.93 ms, which is the polling interval. So a lease on nothing but a load came at 500 ms, and so did the sensors in a capture. The wait is as old as the clocks themselves (Open Hardware Monitor, 2010-02-14), and the commit does not say what it is for.

The Arc GPU, suspected the day before, is not to blame: its telemetry call takes 0.4 ms, and a lease on any of its sensors is answered every 250 ms. The service goes on reading a sensor for some seconds after its lease has ended, and in the first count the processor was still read beside the GPU.

**Decision.**

- *The cores are read only for a clock*: of a core, the maximum, that of a core type, or an effective clock, which is limited by its core's. The bus clock never needed a core.
- *One wait for all cores* instead of one for each. It stays, as the likely reason is a good one: the temperatures are read just before, and that wakes the cores.
- `Amd0FCpu` keeps its wait per core: it is for AMD processors of 2003 to 2008, which have few of them, and none was here. `Amd10Cpu` has the same loop, but nothing creates it.

**Verification.** The new tests fail against the old library (4,010 ms for 256 cores, now about 16) and pass against the new one. 1.9: 720 sensor tests. The service: solution builds, 104 telemetry, 404 platform (6 skipped) and 8 power measurement tests. The order of reads that an update makes, timed on the owner's PC without administrator rights: 250 ms with a wait per core, 18.5 with one, 4 without.

On the owner's PC with administrator rights:

| What | Before | After |
|---|---|---|
| one update of the processor for its load, temperatures or power | 251 to 266 ms | 0.2 to 2.4 ms |
| for the core clocks, or all 134 sensors | 250 and 255 ms | 18 and 20 ms |
| the service's readings a second at an interval of 250 ms | 2 | 4.0, with core clocks too |
| mean clock of the P, E and LPE cores, idle (load 5 to 6 %) | 1,853, 1,720 and 1,339 MHz (the evening before) | 1,475 to 1,664, 1,486 to 1,596 and 1,231 to 1,309 MHz |

The readings were counted through the driver calls of the service, since what it publishes is a mean per second. With one wait per core, one for all and none the clocks did not differ by more than they scatter, at 0, 2, 6 and 16 busy threads. The sensor view, watched for 24 s against this service in a hidden browser, changed 24 times, a second apart (752 to 1,246 ms), without an error on the page. That is the run the entry before was missing.

**Known gaps.** No capture was taken with it. Checked on one processor; 1.9 was not started with the change.

## 2026-12-31 - Mainboards of 1.9.4: the Z790 Apex Encore, supply voltages of ASUS

**Scope.** `release/1.9.4` up to `401d8c09` merged: `262c752a` and `6076ac06`. The clocks of Intel processors in `401d8c09` came from this line and were here already. No conflicts. The hardware code was brought over with `sync-hardware-copy.py apply` (four files).

**New in 2.0 through the copy.**
- *ROG Maximus Z790 Apex Encore*: confirmed by its owner beside HWiNFO, so its sensors lose the "(est.)", and it has its fans, ten voltages and the water sensors. What has nothing connected there stays an estimate. The voltages follow from its log and HWiNFO's values; nobody has compared them in CapFrameX.
- *No Vcore on unknown boards with a chip of Nuvoton*: 30 of 77 boards have a divider there, and the value was wrong on the first board somebody checked.
- *+5 V and +12 V on unknown boards of ASUS*, listed only if the value at the start is within 10 % of it.
- *Headers with nothing connected* read -60 or -62 on some controllers and show no value now, not only at -40.

**Held against 2.0.** Nothing of its own code had to change.
- `OverlaySources.LabelOf` shortens the new names as 1.9 does ("+12V", "Water In", but "MB Vcore"), and a flow has its unit (L/h).
- A sensor that loses the "(est.)" stays the one a design or a capture chose, since `SensorIdentity` leaves the note out.
- Who chose the Vcore of an unknown board has a tile without a value now, as in 1.9.4.

**Verification.** `CapFrameX.Service.Windows.sln` builds. Its telemetry (104), platform (404, 6 skipped), application (283) and shared (1,149, 7 skipped) tests pass, and so do the 741 sensor tests of 1.9 in this line. `sync-hardware-copy.py check` finds no difference.

**Known gaps.** 2.0 has not read a desktop board yet, these included. The capture and overlay window tests were left out, as a service was running on the PC. The ROG Strix Z790-A Gaming WiFi D4 (`ce6d0f6a`) came into 1.9.4 later the same day and is not part of this.

## 2026-12-31 - Mainboards of 1.9.4: the ROG Strix Z790-A Gaming WiFi D4

**Scope.** `release/1.9.4` up to `c5dd3520` merged, which is pull request 546 (`ce6d0f6a`). No conflicts. The hardware code was brought over with `sync-hardware-copy.py apply` (one file).

**New in 2.0 through the copy.** The board has the names of its three connected fans and the dividers of eight voltages, Vcore among them. Its contributor compared them in CapFrameX with HWiNFO. The registers of its embedded controller are not known, so it is not read.

**Held against 2.0.** Nothing of its own code had to change. "Fan #3" and "Fan #5" of this board are "Chassis Fan #2" and "Chassis Fan #4" now. 2.0 finds a sensor by its name (`SensorIdentity`), so who has chosen one of them has to choose it again, as in 1.9.4.

**Verification.** `CapFrameX.Service.Windows.sln` builds. Its telemetry (104), platform (404, 6 skipped), application (283) and shared (1,149, 7 skipped) tests pass, and so do the 745 sensor tests of 1.9 in this line. `sync-hardware-copy.py check` finds no difference.

**Known gaps.** The comparison was made with 1.9.4; 2.0 has not run on this board. The capture and overlay window tests were left out, as a service was running on the PC.

## 2026-12-31 - Updates: whether the update server can be reached, and other download pages

**Scope.** Strato filters whole networks abroad and does not lift that for the update server (issue 547). The owner stays there because of the cost and has the program name other download pages instead. The same as in 1.9.4 (`83fa6adc`), with its wording.

**Built.** `UpdatesDto.ServerReachable`, set by `AppUpdates` with every look that ends. The page Updates shows it beside the status, and while the server did not answer, one sentence and the links to the downloads on GitHub and capframex.com. The desktop program opens them: its list of links (`host/app/rules.cpp`) has five addresses now.

**Decisions.**
- *What counts as an answer.* A list that came, also one that is refused. No answer are a timeout, a refused connection, a list that breaks off and an HTTP error or redirect in its place, where the status says "could not be reached" as before.
- *While the server is asked again* the last answer stays in the DTO. The page leaves the state out until the next one is there, since the status says "Looking for updates…", and keeps the links.
- *Opening the page* asks the server unless its last look had an answer, also with "Look by itself" off. It does not while a look, a download or an installation is going on. When the service looks by itself has not changed.
- *A look that is broken off* by whoever asked says nothing about the server.
- The patience for the list runs on the service's clock now, as that for the download did, so a test does not wait 15 s for it.

**Verification.** Service: shared 1,156 passed (7 skipped), API 330, application 283, analysis 236, data 81, records 81, platform 368 (18 skipped), telemetry 104, power measurement 8, setup actions 48, Linux 610. UI: lint, 459 unit tests, 453 browser tests (7 skipped, which need a service on port 4200) and those of the kit page. The host's tests of its rules. A browser test compares the links of the page with the host's list, since a link that is not on it does nothing and says nothing. The page was looked at in light and dark, 1280 and 360 wide.

**Known gaps.** The links were not clicked in the desktop program itself: there is no CEF package in the checkout this was built in. Nobody has seen the page from a network that is filtered. The link to GitHub leads to its latest release, 1.9.3 today, and GitHub leaves pre-releases out there: as long as 2.0 is one, or has no release, whoever follows it is offered 1.9. The capture, input and overlay window tests were left out, as a service was running on the PC.

## 2027-01-01 - The first run on both Linux PCs since December 20

**Scope.** The state of `5c583e53` and CapFrameX.OSD `7334276` on the notebook (Pop!_OS, UHD 770 and RTX A2000) and the desktop (CachyOS, RX 9070 XT), and what it found. Nobody was signed in on the notebook and the desktop's display was off, so programs ran without a window there and on an invisible KWin of 60 Hz here. Neither PC has .NET: the runtime came from an earlier publish.

**What ran.** Native: both layers, daemon and helper built (64 bit, on the desktop 32 bit too), their tests, and the overlay's window cases. The service's seven test projects, on Linux for the first time. The service with a program: captures with sensors, aggregate, analysis, report, export, shared file, editor, restart; all 41 designs in the picture; daemon, program and service killed in a capture; a database cut off, read-only and locked; 12 minutes of captures and changing designs; gamescope without a window; the page in a hidden browser.

**Corrected.**
- *A column of zeros is no measurement.* The format has every column, as in 1.x, and a source writes zeros for what it does not measure. So each capture on Linux said that it had a PC latency and GPU times: "GPU busy 0.0 ms" in the analysis, a deviation of 100 % in the report. `FrameColumns.HasValues` decides for the readers, as `DisplayTimes` did for its column. Index version 4 reads the records again.
- *What drew the game.* `ApiInfo` was the name of the frame source: "CXVulkanLayer daemon 4, protocol 2", and on Windows "PresentMon 2.6.3". It is what the frames say now, "Vulkan" or "DXGI". Vulkan's present modes have no number in the format, so the record has their name ("FIFO") instead of "Unknown".
- *Two copies of a capture.* The record belongs to the first file of the folder, which was the first by name on NTFS and any on Linux. `UserFiles.List` sorts, in the order Windows has.
- *A daemon that ends in a capture* made "The game ended." of it. `LayerFrameSource.Availability` says why until the next attempt.
- *Tests.* Seven took Windows for granted (drive letters, a file held open, the order of a folder) and one waited for too little. `helper_test.py` wrote to a connection that was closed already. Two browser tests against a real service had not run for long: one looked for a component that is gone, the other measured nothing when the largest capture was open.

**Verification.** On each Linux PC 2,782 tests of the service pass (12 skipped, which need the user's captures; with nine real ones they passed before the correction). Windows: shared 1,160 (7 skipped), API 330, application 283, analysis 238, data 81, records 82, Linux 610, platform 404 (6 skipped), telemetry 104, power measurement 8, capture 102 (6 skipped). The walk through the service passes on both PCs. The seven browser tests pass against the notebook's service; a capture of 60,984 frames is drawn 45 to 71 ms after its data and is dragged at 60 frames a second.

| Measured | |
|---|---|
| RX 9070 XT, 50,000 frames a second | 0.016 ms a frame, 0.022 with the overlay |
| Memory in the program, 64 bit | 4 MB without a layer and with an idle one, 12 MB with an overlay that stands, 70 MB after 20 changes of the design, and no more after 40 |
| Package power with the helper, idle and all threads busy | 20 and 136 W (9800X3D), 4 and 70 W (12600HX) |
| The service | 1.3 to 2 % of one thread; its memory grows from 266 to 377 MB in 12 minutes, and with a small generation 0 it stays at 292 to 295 MB for eight, so that is the room the runtime takes and no leak |

**Not ours.** Spikes once a second on the invisible screen and twice a second in the test program are there without a service and without the overlay. The window case `fork` and, under X11, `exit-instance-only` fail on RADV without a layer as well, as in December. NVIDIA's driver crashes on a surface without a window, also without a layer, which the README of CapFrameX.OSD.Linux says since December.

**Known gaps.** No real window: that takes a display on the desktop and a sign-in on the notebook, and with it NVIDIA. Key presses and a game follow in the next entry. Display times came on the invisible screen only: for 340 of 343 frames of a Wayland window and, as before, none under X11. After a database was read-only once, SQLite's two files beside it stay so on Linux and captures go on becoming files until they are writable too. In a 32-bit build `core_text` fails, which compares numbers for being equal in the wider registers of the old floating-point unit, and one test of the helper, which is only used in 64 bit.

## 2027-01-01 - The service takes less memory, and a real game on Linux

**Scope.** `CapFrameX.Service.Shared/ServiceHost.props`, which both hosts import, and the benchmark of The Last Caretaker with and without CapFrameX on the desktop (RX 9070 XT).

**Found.** Of 259 MB after three captures and five designs the service's own objects were 27, 6 of them the picture data of the design on screen. The rest is the runtime: what the collector keeps, 53 MB of compiled code, 69 MB of program files the system can drop, 31 MB of native libraries. So there was nothing to tidy up in the code, and four settings of the runtime decide.

**Decisions.**
- *Workstation collector* instead of the web SDK's default of one heap for each core: about 20 threads instead of 38.
- *No profile-guided recompilation* (`TieredPGO`): 3.5 s of processor time instead of 5.0 in the first minute and a half, and 9 MB less code.
- *`System.GC.ConserveMemory` 7* and *`System.GC.Gen0MaxBudget` 4 MB.* By default the youngest generation may grow with the processor's cache, 96 MB here. The name matters: `System.GC.Gen0Size` is read from the environment only and does nothing in the configuration file.

| Measured on Linux, 9800X3D, old and new | Before | After |
|---|---|---|
| after the start | 138 MB, 62 private | 129 MB, 53 private |
| after three captures and five designs | 259 MB, 162 private | 213 MB, 116 private |
| after six minutes of constant use | 297 to 309 MB | 231 to 236 MB |
| load over these minutes, without the first | 1.5 to 2.5 % of one thread | 1.4 to 2.1 % |
| pauses of the collector | longest 1.27 ms | 12 collections a minute, longest 1.03 ms |

**The game.** 3840 x 1600, high settings with ray tracing, FSR Quality, no limit, 99 % GPU load, in gamescope without a display. The game's own numbers, after a run to warm up; runs with and without the overlay took turns in one session.

| | Average FPS | Mean | 5 % low |
|---|---|---|---|
| without CapFrameX, no layer loaded | 118.1, 117.6, 118.3 | 118.0 | 92.9 |
| service running, overlay off | 117.9, 118.0, 118.1 | 118.0 | 93.0 |
| overlay shown (REDLINE) | 117.6, 117.4, 117.7 | 117.6 | 92.9 |
| overlay, capture of 80 s and its sensors | 117.9 | 117.9 | 92.8 |

So CapFrameX costs nothing that can be measured while it only runs, and the overlay about 0.4 FPS or 0.03 ms a frame, less than the runs without it differ among themselves. The service took 0.8 to 1.3 % of one thread and 167 to 244 MB. F10 started a capture in the game, the service was started anew while the game ran, and the game went on.

**Corrected.** A Proton game's capture said "Vulkan" where the list of programs says "D3D12 (vkd3d)". `LayerFrameSource` gives the frames the name of the list.

**Verification.** Windows: Linux tests 610, shared 1,160 (7 skipped), API 330, application 283, analysis 238, data 81, records 82, platform 404 (6 skipped), telemetry 104, power measurement 8, capture 102 (6 skipped). Hotkeys with key presses in gamescope: start, stop, a held key once, Shift+F10 not at all, Alt+R.

**Known gaps.** The memory of the Windows service was not measured, which has the same settings; on December 22 its drawing thread had longer pauses with the workstation collector (61 and 65 ms against 37 and 39), then with the large youngest generation. Compiling the service ahead of time should take much of the 44 MB of compiled code away; that was not tried, as a package of the SDK is missing here. One game on one GPU; NVIDIA and a real display are still open.

## 2027-01-01 - The notebook with somebody signed in: windows, NVIDIA, a real display

**Scope.** What the two entries before left open on the notebook (Pop!_OS 24.04, COSMIC, Core i5-12600HX, UHD 770 and RTX A2000 with driver 595.104.02).

**What ran.**
- *The overlay's window cases* on both cards under Wayland and X11: 143 pass, 17 are skipped, 8 fail. Every one of the 8 fails without our layer as well: a program that forks, or ends without taking its device or instance apart.
- *All 41 designs* in the picture on the NVIDIA card (X11) and the Intel GPU (Wayland).
- *Hotkeys* with a virtual keyboard under X11 and Wayland: start, stop, a held key once, Shift+F10 not at all, Alt+R; only the window in front gets them, also with two programs.
- *The walk through the service and the failures in a capture* on the NVIDIA card, this time with a value for each of its 96 sensors. The card goes on sleeping while a page reads all sensors and no game runs.

**Corrected.** A design's P-core and E-core clock had no value on Linux, where the sensors were missing. `CpuReader` has "CPU P Max", "CPU E Max" and "CPU LPE Max" now, as the library has on Windows, and only where there are several types of core.

**Memory of the service**, the steps of the entry before: 269 MB with the old settings, 233 with the new ones, 172 and 136 of it private, 9.9 and 7.1 s of processor time.

**The game** in a window of 1920 x 1200, low settings, DLSS Performance, 59 to 60 W at the card's limit. In 3840 x 2400 the card reaches 19 FPS, and the game's own numbers end at 20 below, so they say nothing there.

| | Average FPS | Mean | 5 % low |
|---|---|---|---|
| without CapFrameX, no layer loaded | 52.5, 51.7, 52.5 | 52.2 | 36.9 |
| service running, overlay off | 52.7, 52.4, 52.3 | 52.5 | 37.9 |
| overlay shown (GREENLINE) | 52.4, 52.4, 51.8 | 52.2 | 37.2 |
| overlay, capture of 78 s and its sensors | 52.3 | 52.3 | 37.4 |

No difference beyond what single runs have among themselves. The service took 1.0 to 1.2 % of one thread with the overlay off, 1.6 to 2.2 with it and 3.4 with a capture, and 189 to 229 MB.

**Verification.** On each Linux PC 2,783 tests of the service pass (12 skipped).

**Known gaps.** Without the helper the Intel GPU tells no temperature and no power, and its clock reads 0 between two frames. HDR and a second display were not tried.

## 2027-01-01 - What 1.9.4 changed since the 31st, in 2.0

**Scope.** `release/1.9.4` up to `df44320c` merged: three commits. No conflicts. The hardware code was brought over with `sync-hardware-copy.py apply` (three files, one of them new).

**New in 2.0 through the copy.** "CPU System Agent" and "CPU VDDQ TX", two voltages of the memory controller in Intel processors of the 12th to 14th generation. They come from registers the service reads already, are what the processor and the BIOS ask for and no measurement, and are neither logged by default nor read unless somebody wants them. Linux has no such sensors: its helper does not read those registers.

**Corrected in 2.0, too.** *A download that runs into its time limit* (`2af8f755`). After 60 minutes it looked as if somebody had stopped it: the update was offered again, without a word and without a line in the log. `AppUpdates` tells the two apart now and says that the update could not be downloaded. The look for updates did that already.

**Was there already.** Whether the update server can be reached, and the other download pages (`83fa6adc`): `5c583e53` of the same day, made for both lines.

**Verification.** Both service solutions build. Shared 1,161 (7 skipped), API 330, application 283, analysis 238, data 81, records 82, Linux 611, platform 404 (6 skipped), telemetry 106, power measurement 8, capture 102 (6 skipped); 1.9 in this line: 873 tests of sensors and updates. `sync-hardware-copy.py check` finds no difference.

**Known gaps.** The voltages were not seen in 2.0 on a processor that has them. The input and overlay window tests were left out.

## 2027-01-02 - The memory of the Windows service with the new settings

**Scope.** What the entry of 2027-01-01 on the service's memory left open. Measured only, no code changed.

**How.** On the notebook (Core Ultra X7 358H, Intel Arc B390, 60 Hz, on battery), with administrator rights. Two copies of one build, which differ in `runtimeconfig.json` alone: as before `4a8b48ee` (server collector, nothing else) and as now. Old, new, new, old, 100 s each: the overlay in the window above vkcube, three captures, six designs, then 30 s in which a list of readings is open, then 20 s with the collector's events.

| Mean of two runs | Before | Now |
|---|---|---|
| after captures and designs, 30 s later: working set | 449 MB | 394 MB |
| of it private | 285 MB | 241 MB |
| committed | 374 MB | 315 MB |
| threads | 71 and 77 | 51 |
| processor time until then | 10.1 and 9.4 s | 7.6 and 8.0 s |
| collections in the 20 s, longest pause | none | 5, 3.8 and 4.7 ms |
| pauses in 10 s, together | 0 to 9 ms | 3 to 16 ms |
| longest gap of the drawing thread, at a period of 100 ms | 100 to 101 ms, 133 once after the start | 100 to 102 ms |

**So the settings stay.** The collector works more often and the drawing thread does not notice: no stall and no slow tick in either mode. The 61 and 65 ms of December 22 are most likely sums over the 23 s of a run, as the loop adds pauses up, and not single pauses as the entry of 2027-01-01 reads them; the raw numbers are gone.

**Does it grow?** No. With 252 changes of the design in 75 s the private part went up and down between 242 and 289 MB and was 263 in the end, as after the first 36. Without an overlay it falls to some 205 MB, and not to the 109 to 132 of one design alone.

**Known gaps.** Windows takes 180 MB more than Linux on the desktop PC (213 MB), and the objects of the service are only 28 MB of it. What the rest is was not looked into; the window above the game draws in the service on Windows, and on Linux nothing does. Not measured: with the overlay in the game, in a real game, on a PC with a graphics card of its own. In portable mode, too, the overlay's core writes its report on the display (`OsdDiag.txt`) into the profile.

## 2027-01-02 - Why the Windows service takes more memory than the one on Linux

**Scope.** The gap of the entry before: 394 MB against 213. Every region of the service's address space by kind, after each step, with administrator rights on the notebook (Core Ultra X7 358H, Intel Arc B390). No code of this repository changed.

**Found.** The service itself is as small as on Linux. The rest belongs to the window above the game, which the service draws itself; in the game the game draws.

| Resident, MB | Overlay in the game (Vulkan layer) | Window above the game |
|---|---|---|
| started | 104 | 109 |
| a game and a list of readings | 155 | 155 |
| the first design | 173 | 242 |
| after seven designs, the first again | 199 | 365 |
| overlay off | 195 | 323 |

- *One design in the window* costs 87 MB more than none: 26 of graphics memory, 21 of the graphics driver's program files, the rest in heaps.
- *Each design with pictures* adds to that, 97 MB of graphics memory and 62 in native heaps in the end. The renderer of the OSD core keeps the pictures of all designs until 64 MB are full, as pixels, as a bitmap and as a copy in place. That is why the memory rises with the first designs and then stays.
- *With the overlay off* the driver has given back what it counts (0 MB), but its blocks of 16 to 30 MB stay in the process.

**What can be saved.** Tried, not taken over. Dropping the pictures of designs that are gone: 365 to 319 MB in the service (branch `claude/image-cache` of CapFrameX.OSD). Asking the driver for its buffers afterwards (`IDXGIDevice3::Trim`) helps as well: in a small program that draws the pictures of six designs over and over, 214 MB as it is, 184 with the first and 159 with both; back at one design 189, 157 and 158. One run each.

**Known gaps.** One PC with Intel graphics; how NVIDIA's and AMD's drivers keep their blocks is not known. What the in-game renderer keeps in the game was not measured, which has the same cache.

## 2027-01-02 - The overlay lets go of the images of former designs

**Scope.** OSD `5092555` and its five native DLLs as prebuilt files. No C# code changed. It is the saving of the entry before.

**What it does.** The renderer (Windows) and the canvas (Linux) keep an image as long as a design has it, and no longer: each frame begins by dropping those that only they still hold. That covers the window above the game, the overlay in the game, the previews and a change to a design without images, and needs nothing from whoever changes designs. The window above the game then asks the driver for its buffers. That is done at once; emptying Direct2D's own caches as well saved nothing more.

| Six designs by turns, a program of its own, twice each | Before | Now |
|---|---|---|
| highest, resident | 191 MB | 134 MB |
| back at one design | 170 and 171 MB | 134 and 133 MB |
| window gone | 137 MB | 116 and 117 MB |

| The service, window above vkcube, one run each | Before | Now |
|---|---|---|
| the first design | 244 MB | 245 MB |
| after seven designs, the first again | 366 MB | 320 MB |
| overlay off | 324 MB | 296 MB |

In the service asking the driver gains less than in the small program: the trial without it ended at 319 MB, too.

**Found on the way.** A hidden overlay window draws nothing, so its memory says nothing. A program on a desktop of its own (`CreateDesktop`) draws and disturbs nobody; most tests that open windows run there as well. Not those that take a picture of the screen, and Direct3D 9 does not start there.

**Verification.** In the README of the prebuilt files. With them: shared tests 1,171, none left out as the renderer was there, API 330, application 283, overlay 243 of 249.

**Known gaps.** After seven designs 43 MB more of graphics memory are in use than with the first alone (77 against 34), which are not images of former designs; what they are was not looked into. Not in a game, and not on NVIDIA or AMD. The memory the in-game overlay saves inside the game was not measured.

## 2027-01-02 - The prebuilt overlay core where only prebuilt files are wanted

**Found** while the entry before was merged: the service in the main folder still had the core of December 25. The project of the Windows service took `cfx_osd_core.dll` from the build of a CapFrameX.OSD folder beside this repository, also with `CfxOsdFromSource=false`, which the hook and the Vulkan layer heed. A release built that way could have carried an old core beside new hooks, and the preview and the window above the game use that core.

**Corrected.** `CfxOsdFromSource=false` takes the prebuilt core. Without the switch nothing changes: the OSD folder goes first when it is built. A folder named by `CfxOsdPreviewDir` goes before both.

**Verification.** All five combinations of switch and folders evaluated with MSBuild, and a build with the switch beside a built OSD folder: the core is the prebuilt one, byte for byte.

## 2027-01-02 - Mainboards of 1.9.4: the MAXSUN Terminator B760M GKD5 with its VDD2

**Scope.** `release/1.9.4` up to `f2c81245` merged: `832cb2b2` and `f2c81245`, and `003e0bc1`, which 2.0 has as its own build (`6f555d3c`). The prebuilt files stay those of 2.0; the README names those of 1.9.4 under the entries of the 1.9 line. The hardware code was brought over with `sync-hardware-copy.py apply` (one file).

**New in 2.0 through the copy.** The board has "CPU VDD2", "CPU Input Auxiliary" and "PCH" and the names of its two fans. VDD2 is the voltage of the memory controller no register of the processor has. Its owner tried them in the beta of 1.9.4 and wrote that all works. The core voltage is left out, since its divider is not known.

**Held against 2.0.** Nothing of its own code had to change. `OverlaySources.LabelOf` names a tile as 1.9 does ("MB CPU VDD2", "MB PCH").

**Verification.** Both solutions build. Shared, API, application, data, records, analysis, telemetry, platform, power measurement, capture, setup and Linux tests pass, and so do the 1,042 sensor tests of 1.9 in this line. `sync-hardware-copy.py check` finds no difference.

**Known gaps.** 2.0 has still not read a desktop board under Windows. The overlay window tests were left out: they open windows, and nothing of the overlay changed.

## 2027-01-02 - Linux: the sensors of the mainboard under the names of the Windows service

**Scope.** The owner chose the small solution: the kernel's own drivers, the names of the board tables, the driver loaded by the installation, values that cannot be right left out. No drivers of others (DKMS) and no access of ours to the chip's ports. New: project `CapFrameX.Service.Linux.Mainboard`, in the Linux telemetry `SuperIoLayout`, `HwmonSuperIo` and `MainboardSensors`, and `native/packaging/mainboard-driver.sh`.

**How it works.**
- *The kernel reads, the tables name.* `nct6775`, `nct6683` and `it87` show the channels of a Super I/O chip as files for everybody. `HwmonSuperIo` hands them to `MainboardSensorCatalog`, the same code and the same tables as on Windows, so a sensor has one name on both systems and a design finds it on either. Estimates, reported boards and the rules for unknown boards come with it.
- *What differs is in `SuperIoLayout`.* A temperature is found by the kernel's label, since the kernel numbers them otherwise. The kernel doubles the supplies inside the chip, on an NCT6798D and NCT6799D also the inputs 9 to 11 since kernel 6.5; before that they are left out. `nct6799` stands for three chips, which the maker and the chipset tell apart.
- *ASUS' embedded controller* (`asusec`, loaded by itself) goes through the same names. On a board of the tables it only adds what the Super I/O chip does not have.
- *The chipset* is "Mainboard Chipset": Intel's from its thermal driver, AMD's Promontory 21 from that of its USB controller.

**Decisions.**
- *A platform project compiles in files of the other.* The tables and the catalog are linked from the hardware code of the Windows service and not copied, as 2.0 does with files of 1.9. They touch no hardware. `SuperIoLayoutParityTests` compares the one list that had to be written again, the order of the temperatures, with `Nct677X`.
- *The chips are read once when the hardware is discovered*, as on Windows: which inputs of an unknown board have a sensor shows only their value. All other hardware is still not read then.
- *Left out*: temperatures outside 1 to 110 °C at the start, a processor more than 10 K colder than the board, +12 V and +5 V off by more than a tenth, unnamed voltages, the internal supplies of an NCT668X (kernel and Windows service disagree by a factor of two, no such chip at hand). A fan at 0 stays.
- *Read while somebody asks*: a design, a capture or the open sensors page, at most every 2 s. A driver reads the whole chip at once; there is no way to ask for less.
- *The installation* (`install-helper.sh`, `--no-mainboard` leaves it out) asks each driver once, on a desktop only, and has the one that finds a chip loaded at every boot. No option is set, none is forced.

**Measured on the second Linux PC** (ASUS ROG STRIX X670E-E, NCT6799D, kernel 7.3.9).

| | |
|---|---|
| one read of the chip | 45 ms of processor time, without a sleep: the driver goes through the firmware on ASUS boards. `asusec` 10 to 12 ms |
| other programs meanwhile | on the same core they wait up to 1.65 ms (0.1 to 0.3 ms otherwise), on the others nothing |
| service, two processor sensors / and "Mainboard VRM" / all | 1.5 / 2.6 / 3.1 % of one processor |
| VRM and +5 V under 24 s of load | 29 to 38 °C, 4.96 to 4.92 V |
| input 0 without a divider beside the voltage the processor asks for (0xC0010293) | 1.14 and 1.25 V with one busy core, 1.11 and 1.15 V with eight, 1.07 and 1.11 V with all threads |

The tables double that input on three ASUS boards, with the note "This is wrong". On Linux the compared board has it without the divider, the others not at all (`MainboardSensors.Corrections`).

**Verification.** Linux tests 656, among them the second PC with its values, a board a user reported and one of Gigabyte with two chips; parity test in the Windows telemetry tests. `mainboard_driver_test.py` on both PCs (bash and dash). On the second PC the script was run for real, the probe and the whole service with it, and everything was taken back.

**Known gaps.** One chip on one board. Gigabyte, MSI and ASRock are only tested against what their drivers would show; of the boards of the tables, kernel 7.3 knows the chip of 60 of 69 from ASUS and of 425 of 1,005 from Gigabyte (about 600 with 7.5). Not measured in a game. Windows and 1.9 still show the doubled core voltage on the three boards: the tables are theirs. The names come from files under the Mozilla Public License 2.0, whose text a Linux package has to bring along.

## 2027-01-02 - Voltages of AM5 systems and the mainboard tables of 1.9.4

**Scope.** `release/1.9.4` up to `a05a3783` merged (five commits), the hardware code brought over with `sync-hardware-copy.py apply` (eight files, one of them new: `AmdCoreVid.cs`). In the Linux telemetry `MainboardSensors` lost its own list of voltages (`Corrections`).

**New in 2.0 through the copy.**
- *"Core #n VID"* of Ryzen 7000, 9000 and the notebook processors with SVI3 is read with their own formula. It showed 0.3 V under load and more at idle. Zen 6 has no source for its encoding and keeps the former one.
- *The board tables* are LibreHardwareMonitor's of 2027-01-02: 78 boards of ASUS, ASRock and MSI corrected, 19 of them had a voltage with a wrong factor, and 26 of Sapphire new. On Linux as well, since it compiles in the same tables.
- *Two faults in reading the chips of Nuvoton*: AUXTIN0 always showed 3 °C on an NCT6791D, 6792D, 6793D and 6795D, and voltages among the first channels of an NCT6683D or 6686D were taken for temperatures.

**Corrected: the core voltage of the ROG STRIX X670E-E on Linux.** The entry "Linux: the sensors of the mainboard under the names of the Windows service" of this day took input 0 without a divider, because it stays near the voltage the processor asks for. It has one of 1.11. ASUS' BIOS says so, and the currents decide it: at idle, where none flows, 0.36 V times 1.11 is the 0.40 V asked for, and under load the board is above the request by about 0.9 mV per ampere. Without the divider it would be 0.04 V below at idle and 0.11 V with one core, more than with all. So the service showed the core voltage a tenth too low. The sister boards -A and -F and the ProArt X670E-CREATOR have a core voltage now, too. Input 9 was left out as wrong; it is the 3.3 V beside it ("Voltage Termination", 3.344 V like "+3.3V" on the second Linux PC).

**Held against 2.0.** The kernel reads the chips itself, so the two faults above do not exist on Linux. It labels a voltage of an NCT6686D with its pin and not with its channel, so the three boards of ASRock whose tables count by channel go without these voltages there.

**Verification.** Both solutions build. Shared, API, application, data, records, analysis, telemetry, platform, power measurement, capture, setup and Linux tests pass (659 on Linux, with the values the second PC read that day). `sync-hardware-copy.py check` finds no difference, and the library and its sensor tests are those of 1.9.4, where all 5,695 unit tests passed.

**Known gaps.** Nothing of this was run on a real board with 2.0: the second Linux PC only gave the numbers, its driver is not loaded. Nobody has compared the core voltage with HWiNFO on an X670E board, or the voltage of the cores on a Ryzen in CapFrameX. LibreHardwareMonitor has lists of some 2,170 more boards under review. The overlay window tests were left out: they open windows, and nothing of the overlay changed.

## 2027-01-02 - Linux: the voltage each core of a Ryzen asks for

**Scope.** The first value of stage 3 of the Linux service plan (5.1): "Core #n VID" of AMD processors from Zen to Zen 5. New: `AmdRegisterReader` in the Linux telemetry, entries for AMD in the low-level helper (`registers.c`). The rest of stage 3 (core energy, the SMU's table through `ryzen_smu`) is still planned.

**How it works.**
- *The helper decodes.* It reads bits 21:14 of 0xC0010293 on the first thread of each core, at most once a second and only while somebody asks, and hands out millivolts. With SVI3 they are 245 mV and 5 mV per step, with SVI2 1550 mV less 6.25 mV per step. The protocol did not change: the value is a "core-vid" as on Intel.
- *Which processors* is `AmdCoreVid` of the Windows service, compiled in, and the blocks of models with SVI2. The helper has the same table, in C. Both tests have the same processors.
- *Names* are those of Windows, the ids begin at voltage 11, behind the two rails of zenpower.

**Decisions.**
- *No sensor without a source.* Zen 6 and family 1Bh have none. Windows keeps the former formula there, since the sensor always existed; on Linux it would be a new value that may be wrong.
- *"Off" is no voltage.* The code 0 and the last codes of SVI2 read as unavailable, no core that answers asks for them.

**Measured on the second Linux PC** (Ryzen 7 9800X3D, kernel 7.3.9). The helper ran with the settings of its units, as transient units, and the telemetry probe beside it; a program of its own read the register as root every 0.1 s.

| | helper, median | own reading, median |
|---|---|---|
| idle | 0.400 V | 0.400 V |
| one thread busy | 1.220 V | 1.220 V |
| 16 threads busy | 1.130 V | 1.130 V |

209 of 224 readings lie within what the other one saw in the quarter of a second around them. Seven are 5 to 10 mV off, and eight are one sample at idle, 0.925 V where the other read 0.400 V: the processor leaves its deepest state for a moment when something wakes it, a read of its registers included. Everything was removed again: no unit, no folder in `/run`, nothing installed, no module loaded (`msr` is built into that kernel).

**Verification.** 675 Linux tests and the 22 tests of the helper pass, three of them new, the cases of Intel unchanged.

**Known gaps.** SVI2 was not read on a real processor under Linux, only with its formula. Nothing ran with the service itself or an overlay. Processors with Zen 5 and Zen 5c cores have no core types on Linux, so their names lack the letter Windows adds.

## 2027-01-02 - An MCP server, for AI assistants

**Scope.** What 1.9 offers to MCP clients, in both services of 2.0: 53 tools over HTTP at `/mcp`. New projects `CapFrameX.Service.Mcp` (server and tools) and `CapFrameX.Service.OverlayAuthoring` (designs as
tile documents), a section `mcp` in the settings, a page "AI access" in the settings, and `McpGuard` in the core. `OverlayDesignModel.props` now says once where the designer's model comes from.

**How it works.**
- *The files of 1.9 are compiled in, not copied*, as the designer's model is: the protocol, the tools that analyse captures, the tile document with its edit operations, and the guide for designs. What they ask of 1.9's program
  (`CapFrameX1/`) is answered by 2.0's services: a record's id is its identity in the database and not a path, and its frames are read when a tool looks at them. So a client that was set up for 1.9 finds the same names and arguments.
- *Written anew* is what works on a part that is another one here: processes, captures, settings, diagnosis, power measurement. `cfx_start_capture` has a time, a delay and a comment for one capture (`CaptureOnce`); the user's own settings stay.
- *A tool is only offered where its class can be made*, so a host without an overlay has no tool for one.
- *The descriptions are 1.9's* and are put right where they speak of files, `AppSettings.json`, rows of text or the editor's window (`ToolTexts`, `GuideChanges`). A test finds what is left of them, so a new text of 1.9 cannot slip in unseen.

**Decisions.**
- *An access of its own.* The token of the session changes with every start, and a client is set up once. Off by default, the token is made at the first switch-on, and it opens nothing but `/mcp`. Every request with an `Origin` is refused. What the tools can do that the
  API can is in the route review, with a test that holds the two together.
- *Less than 1.9 in three places.* The capture folder and the server's own settings cannot be changed over MCP. The editor is a page of the window and is not opened from here. An edit of a design the user has open and has not saved is refused, where 1.9 refused every change of the library.
- *Designs stay generic.* The readings by meaning (`gpuTemp`) come first in the list and are kept as they are; a family of core readings has the key every PC knows (`role:cpu-loads`, `role:cpu-loads|P`). The model names it by device and unit, so the keys are translated on the way in and out.
- *Nothing of 1.9 for* overlay entries and rows, ETW and Frame Warp: 2.0 has none of them.

**Tried for real** on the Linux notebook: the published service with a private data folder, `vkcube` as the game. Every tool was called once over HTTP. Two captures were started, waited for and analysed, a design was written, shown in the game and changed while it was shown, and drawn
with the readings of the moment. Claude Code connects (`claude mcp add` and `claude mcp list`: "Connected"), and with a wrong token it says so. Three faults came out of it and are fixed: the families of one core type had a wrong key, the first live picture was taken
before there were readings (it waits for them now, 1.5 s there), and the empty template had no tile.

**Verification.** 20 new tests over HTTP (access, protocol, records, captures on a played source, settings, sensors, a played power meter, designs, families of cores, the review) and one browser test in three looks. All suites pass.

**Known gaps.** On Windows it ran in tests only, not in the elevated service. No assistant has worked with it yet: the client was connected, no model asked. On a PC with two graphics cards `cfx_detect_system_drift` compares the one the game ran on with the one the PC is described by, and reports a difference.
The README still describes 1.9's server.

## 2027-01-02 - Power measurement devices on Linux

**Scope.** Powenetics v2 and BENCHLAB in the Linux service (Linux plan 4.2). New: `CapFrameX.Service.Pmd` in the shared core, `CapFrameX.Service.Linux.Pmd`, a rule of udev with `pmd-access.sh`. Neither device was here; both were played.

**How it works.**
- *What a device says over a serial port is shared now.* The Powenetics meter moved to `CapFrameX.Service.Pmd` from the Windows folder, and each service hands in its ports. Windows behaves as before.
- *The BENCHLAB is asked directly on Linux*, since its maker's service is a program for Windows. The code is ported from the maker's Python library (benchlab-pycore, MIT, commit `d9a672a0`); the notice lies beside both services.
- *What of BENCHLAB may be in this repository.* The source of BENCHLAB's service is private, and nothing of it belongs here; the finished program does, as in `benchlab-service`. Its Python libraries benchlab-pycore and benchlab-pytools are public under the MIT
  license (looked up without signing in on 2027-01-02). Code for a BENCHLAB is written from those two.
- *The serial port* is a stream over the kernel's calls. The speed is set with `termios2`: glibc 2.42 changed what its own functions take.
- *Ports* are listed by their name in `/dev/serial/by-id`, and only those on USB. `power.port` may have 255 characters for that.

**Decisions.**
- *An unknown firmware is refused.* The answer of a BENCHLAB has no frame, no checksum and does not say its form, so another form would give numbers that look right. The maker describes twelve firmwares; a new one needs a line in `BenchlabLayout`.
- *A rule for the BENCHLAB only.* `pmd-access.sh` opens USB number 0483:5740 to whoever sits at the PC. It is the chip maker's number for everybody, so other devices are opened with it, and the rule is a step of its own. A Powenetics is a plain USB serial adapter, whose
  rule would open printers, controllers and modems as well: there the message names the command for the group the port has.

**Verification.** The same bytes through both ways, 1.9's protocol with the meter of Windows and the new one, give the same lines, names and sums for all twelve firmwares. On the Linux notebook the real service was asked through its API, with both devices at pseudo terminals and then as
virtual USB devices (`vhci_hcd`) with the kernel's `cdc_acm` and the rule at work: 979 packets a second, none lost. A read that collects for 10 ms wakes the service 187 instead of 894 times a second, about 1.7 instead of 4.3 % of one processor. In a real capture a step of the load is in
the record within 2 ms of when it came. Everything was taken back there.

**Known gaps.** A real device of either kind, and which USB chip a Powenetics v2 has. A connected BENCHLAB is in the list of ports for a Powenetics too.

## Documentation Rules For Future Steps

For every meaningful backend/frontend migration step, update this log with:

- Date.
- Scope.
- Files or modules touched.
- Design decision made.
- Verification command and result.
- Known gaps or follow-up work.

Keep detailed subsystem documentation in the subsystem README. Keep cross-cutting architecture decisions and chronological progress here.
