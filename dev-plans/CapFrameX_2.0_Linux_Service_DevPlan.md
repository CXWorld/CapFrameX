# CapFrameX 2.0 Linux Service - Development Plan

Last updated: 2026-12-16

> **Requirements:** a Linux service implemented separately from the Windows service, exposing the
> same API contract to the one Angular frontend. **Presents come from the Vulkan layer.** The
> telemetry source is validated in `CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md` before it is
> built. **The Avalonia GUI is removed.**
>
> Structure, platform ports and the shared core: `CapFrameX_2.0_Service_Architecture_DevPlan.md`.
> This plan covers the top-level folder `CapFrameX.Service.Linux/`.
>
> **Shared core:** API, contracts, capture state machine, records (incl. the importer for the old
> CSV captures), analysis, database and the demand registry live in `CapFrameX.Service.Shared/` and
> are referenced, never copied. This folder holds only the Linux host (composition root), the Linux
> implementations of the platform ports, the native parts, tools and packaging.
> `CapFrameX.Service.Linux.sln` includes the shared projects; nothing here references
> `CapFrameX.Service.Windows`.
>
> **Layer (requirement 2026-09-20):** the Linux Vulkan layer is the **`CapFrameX.OSD` Vulkan layer**,
> built for Linux, with the capture code of the old `capframex-linux` layer ported into it - one
> layer for presents *and* overlay. See `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md` (sections 4-5).
> Where this plan says "the layer", phases L1-L2 mean the old C layer (bring-up), L3 onwards the
> OSD layer.
>
> **Frame source (requirement 2026-12-16):** on Linux the frame times come from the global Vulkan
> layer and the daemon of the side project, taken into `CapFrameX.Service.Linux/native/` and
> improved there; Windows keeps PresentMon. The daemon therefore stays a process of its own.
> Section 3 describes that state. What this plan said before - the service absorbs the daemon in
> L3 - is kept in 3.1 as the question it has become, not as the direction.

## 1. Starting point - `capframex-linux/` (verified 2026-09-20)

| Part | Size / tech | State |
|---|---|---|
| Vulkan layer `VK_LAYER_capframex_capture` | C, ~1,600 lines (`layer.c`, `swapchain.c`, `timing.c`, `ipc_client.c`, `data_export.c`) | implicit `GLOBAL` layer, manifest with absolute `library_path` `/usr/lib/libcapframex_layer.so`, disable switch `DISABLE_CAPFRAMEX_LAYER=1`; hooks swap-chain creation and `vkQueuePresentKHR`; supports `VK_EXT_present_timing` |
| Daemon `capframex-daemon` | C, ~2,650 lines (`main.c`, `ipc.c`, `process_monitor.c`, `launcher_detect.c`, `ignore_list.c`, `config.c`) | process monitor + launcher detection, ignore list, IPC server, **routes** frame data from layers to the subscribed app |
| IPC | binary, `MessageHeader { type, payload_size, timestamp }`, 19 message types, packed `FrameDataPoint` | Unix socket `capframex.sock` under `~/.config/capframex/` - deliberately **not** `/tmp` or `$XDG_RUNTIME_DIR`: Proton's container (pressure-vessel) shares `/home` but not those |
| Avalonia GUI (`src/app`, .NET 8) | `CapFrameX.App` (5 views, 5 view models), `CapFrameX.Core` (analysis, capture client, data, hardware, hotkey), `CapFrameX.Shared` (IPC messages, models) | **to be removed** |
| Records | CSV (`MsBetweenPresents,MsUntilRenderComplete,MsUntilDisplayed,MsActualPresent`) + JSON sidecar | different from the Windows JSON record |
| Hotkeys | SharpHook (libuiohook) | X11 only in practice; under Wayland it sees keys only while an XWayland window has focus |
| Telemetry | `SysfsReader`: `/sys/class/hwmon`, `/sys/class/drm`, cpufreq, `/proc/stat`, `/proc/meminfo`, DMI, RAPL `intel-rapl:0/energy_uj` | prototype level; RAPL path is root-only on current kernels, so CPU power silently fails for normal users |
| Plans | `OVERLAY_DEV_PLAN.md` (ImGui overlay in the layer), `Display_Timing_Tracker_DEV_PLAN.md` (DRM vblank/page-flip events) | not implemented |

**State 2026-12-16.** Layer and daemon left `capframex-linux/`: they were rewritten for protocol
version 2 in `CapFrameX.Service.Linux/native/`, whose README says how they are built, tested and
installed. What the unchanged side project did on the test machine (Pop!_OS 24.04, kernel 7.2,
RTX A2000 with driver 595 beside UHD 770 with Mesa 26.1; vkcube at about 2,470 FPS), measured
before anything was changed:
- the layer did not build against the distribution's Vulkan headers (1.3.280), which do not know
  `VK_EXT_present_timing`;
- with the daemon paused for 5 s the game stood still for 4.89 s: the layer sent every frame with
  a blocking `send` from inside the present call;
- the daemon did not end on SIGTERM (its shutdown waited for a thread that never returned) and
  left its socket, world-writable, behind;
- 25 of 24,695 frames were lost (0.1 %), fewer than the one-message-per-read defect suggested, on
  an otherwise idle machine;
- the layer wrote 54 lines into the game's stderr in 10 s;
- the frame times themselves were right: mean 0.4049 ms against MangoHud's 0.4052 ms in the same run.

No driver of that machine offers `VK_GOOGLE_display_timing`, the only timing extension the old
layer ever queried. Both GPUs list `VK_EXT_present_timing` (revision 3) with `VK_KHR_present_id2`
and `VK_KHR_calibrated_timestamps`, which it builds on: the UHD 770 with Mesa 26.1.6 and the
RTX A2000 with driver 595.104.02; llvmpipe does not. The distribution's Vulkan headers (1.3.280)
do not know the extension, and no newer package is offered. What the drivers report for a
surface - whether timing is supported there and for which present stages - was not asked yet.

The GUI (`src/app`), its analysis code and the two plan documents are still in `capframex-linux/`.

## 2. Removing the Avalonia GUI

Remove it at the start of the Linux work, not at the end - the decision is made, and a frozen second
UI only attracts fixes that are then thrown away. Before deleting, salvage what is knowledge rather
than UI:

| Keep (port into) | From |
|---|---|
| IPC message definitions and framing -> `Linux.Capture` (superseded 2026-12-16: protocol 2 has one definition, `native/protocol/capframex_protocol.h`) | `CapFrameX.Shared/IPC/Messages.cs`, `Core/Capture/DaemonClient.cs`, `FrametimeReceiver.cs` |
| sysfs/hwmon/DRM discovery logic, Vulkan GPU enumeration -> input for the telemetry validation, later `Linux.Telemetry` / `Linux.Platform` | `Core/Hardware/*` |
| CSV + sidecar reader -> read-only importer in `CapFrameX.Service.Shared/src/CapFrameX.Service.Records` (architecture plan 3.3) | `Core/Data/Session.cs`, `SessionManager.cs` |
| settings keys and defaults -> mapping onto the shared settings model | `Core/Configuration/AppSettings.cs` |
| game/launcher heuristics (stay in C for now, see section 3; done 2026-12-16: `native/daemon/process_info.c` has the launcher chain and the Wine program, the process monitor and the daemon's own ignore list are gone - a process announces itself through the layer, and the ignore list is the shared capture's) | `daemon/launcher_detect.c`, `process_monitor.c`, `ignore_list.c` |

Discard: all views/view models, `Core/Analysis/StatisticsCalculator.cs` and `FrametimeAnalyzer.cs`
(replaced by `CapFrameX.Statistics.NetStandard` via `Service.Analysis`; run both once over the same
capture and note the differences in the dev log so users' old numbers can be explained),
`Core/Hotkey` (SharpHook - replaced, section 6), `FrameReceptionTest` (its purpose moves into the
`Linux.Capture` tests).

Also: `capframex.desktop` targets the new host; `scripts/build.sh`, `README.md`, `CLAUDE.md` are
rewritten; the `.sln` under `src/app` disappears. The C layer and the daemon moved on 2026-12-16 -
to `CapFrameX.Service.Linux/native/` and not to a `legacy` folder, because they are the frame
source and no stopgap (requirement above) - and their CMake build, install scripts and service
unit went with them. Still to do: the rest of the salvage, then the two plan documents move to
`dev-plans/archive/`, `src/app` is deleted and the `capframex-linux/` folder disappears.

## 3. Capture: presents from the Vulkan layer

### 3.1 Topology
```
game process                       user session
+--------------------------+       +------------------+       +-------------------------------+
| VK_LAYER_capframex_      | ----> | capframex-daemon | ----> | CapFrameX.Service.Linux       |
| capture                  | <---- | (systemd user    | <---- |  Linux.Capture: DaemonLayer-  |
|  two clock readings per  |       |  service)        |       |  Link -> LayerFrameSource     |
|  present, frames in      |       |                  |       |  (IFrameSource)               |
|  batches while asked     |       |                  |       |  shared core: capture, API    |
+--------------------------+       +------------------+       +-------------------------------+
   capframex-layer.sock (SOCK_SEQPACKET)     capframex-client.sock (SOCK_STREAM)
   both in ~/.config/capframex
```
The layer measures, the daemon passes on, the service captures. All three are in the tree:
`CapFrameX.Service.Linux/native/layer`, `native/daemon` and `src/CapFrameX.Service.Linux.Capture`.

**What the daemon is for.** Frame times are taken inside the layer, so nothing on the way to the
reader can distort them; the question is only what may hold up the game and what it costs.
- A layer never waits. It sends datagrams without blocking: one is queued whole or not at all, and
  what could not be queued is thrown away and counted, so the reader knows what is missing. With
  the daemon paused for 5 s a game kept its frame rate (longest frame 24 ms, as in every run) and
  the layer reported the 10,810 frames it had dropped - the count the gap in the frame numbers
  gives. The same pause froze the game for 4.89 s with the old layer.
- The daemon reads a layer at once whatever its clients do. What a client does not read is kept
  for it up to 8 MB; beyond that the client is disconnected and comes back. A game is never behind
  a client, also not behind a service in a garbage collection.
- A layer sends frames only while a client subscribed to its process. Without that it takes two
  clock readings per present and tells nobody.
- Processes are named by the kernel (`SO_PEERCRED`), not by what the layer says, and described from
  `/proc`: the executable, under Wine the Windows program from the command line and its real path
  through the prefix's drive links, and what launched it.

**The earlier plan, now an open question.** This plan had the service absorb the daemon in L3:
its jobs - socket server, process registry - are what `IFrameSource` does anyway, and a process
between layer and service is one more hop and one more lifecycle. Both are still true. Against it
stand the second point above (a managed process pauses, a 100 kB C program in an epoll loop does
not) and a service that is not always running while games are. The requirement of 2026-12-16 keeps
the daemon; the question comes back when the OSD layer replaces this one (OSD plan X4).

**State on 2026-12-16.** Layer and daemon were built and run on the test machine (section 1).
Each line was measured there:
- vkcube on the RTX A2000 at 2,450 FPS: 24,528 frames received of 24,528 presented, none missing,
  none out of order; mean frame time 0.4081 ms against MangoHud's 0.4074 ms. On the UHD 770 at
  7,500 FPS 60,121 of 60,121; with vsync 59.7 FPS on either GPU (MangoHud, over a longer stretch
  of the same runs: 59.7 and 59.2); the X11 build of vkcube as well; vkmark through four scenes
  at up to 37,000 FPS 191,669 of 191,669.
- A Proton game from Steam (The Last Caretaker, vkd3d, inside Steam's container, with the layer
  installed for the user): 732 of 732 frames, announced as `VoyageSteam-Win64-Shipping.exe` with
  its path below `steamapps/common`, engine `vkd3d`, launcher `Steam`. The kernel's `comm` of that
  process reads `GameThread`.
- Cost: no difference in frame rate between no layer, the idle layer and the streaming layer
  (2,449, 2,453 and 2,449 FPS as means of three runs each, run-to-run spread 0.5 %). While
  streaming 2,500 FPS the game made 95 `sendto` and 18 `recvfrom` calls per second, and the daemon
  used 0.2 % of one core.
- A daemon started after the game is found within a second; a restarted daemon is found again; a
  daemon of another protocol version is asked once and then left alone; nothing the layer does
  reaches the game's stdout or stderr.
- Under AddressSanitizer and UndefinedBehaviorSanitizer the daemon passes its 18 protocol tests
  and the layer runs vkcube on the UHD 770 through stream, daemon restart, daemon stall and swap
  chain replacement without a report, with the display time switch on and off. (The first such
  runs proved nothing: the layer was installed for the user by then, and an installed layer is
  loaded instead of the one in the build tree whatever `VK_LAYER_PATH` says. They were repeated
  with the installed manifest put aside and the loaded library read from `/proc/<pid>/maps`.)
  The protocol's layout is the same compiled for 32 bit.

The service end, `DaemonLayerLink`, speaks protocol 2 over one connection and was run on the same
machine as a self-contained `linux-x64` publish, driven through its API:
- vkcube on the RTX A2000: listed as `vkcube-wayland`, Vulkan, MAILBOX and taken as the capture
  target; a capture of 8 s wrote a record of 19,751 frames over 8.024 s, mean 0.4063 ms (MangoHud
  in the same run 0.4050 ms). With vsync on the UHD 770: 471 frames in 7.986 s, 16.82 ms of each
  16.99 ms spent in the present call, sync interval 1.
- The Proton game: listed as `VoyageSteam-Win64-Shipping.exe` with `D3D12 (vkd3d)` and FIFO, and
  captured: 461 frames in 11.973 s, 38.4 FPS.
- Without the daemon the capture is unavailable and says how to start it; started under the
  running service, two games on the two GPUs (one Wayland, one X11) were listed within 2 s; after
  a restart of the daemon the list was back within 2 s; a game that ends leaves the list.

The capture ran through the API, not from the Angular UI, and no record of it was opened on
Windows: L1's acceptance is not met in those two points.

Not shown by any of this: a 32-bit game (the layer builds for 32 bit and was not loaded into
one), AMD hardware, any distribution but Pop!_OS, Flatpak, gamescope, a second overlay layer other
than MangoHud, and a game with an anti-cheat.

What a record from Linux lacks today: GPU, processor, operating system and resolution (there is no
system information provider on Linux yet; the layer knows the GPU the game renders on and the swap
chain's size, and the shared contracts have no place for either), and every display column, which
the record format fills with zeros. The frame's present mode is Vulkan's (`FIFO`, `MAILBOX`) and
shows in the process list; the record's own present mode column knows PresentMon's modes only
and reads `Unknown`.

A frame's time is the end of the previous present of its swap chain on `CLOCK_MONOTONIC`: the
moment the CPU started on it, as `FrameSample.TimeInSeconds` defines it and PresentMon reports it
(its CPU start is the previous present's end too). The layer also delivers the time spent in the
present call and the CPU time between two presents, which PresentMon calls CPU wait and CPU busy.

### 3.2 Protocol version 2
`native/protocol/capframex_protocol.h` is the one definition. What this plan asked of the
protocol, and where version 2 stands:

| Requirement | State |
|---|---|
| versioned hello, unknown versions turned away with a logged reason | done, on both sockets; a layer that was turned away stays away |
| strict length validation, bounded message size | done; a peer that breaks the protocol is disconnected |
| per-connection rate limit | not done; a layer can send as fast as it presents, which is the point |
| `SO_PEERCRED`: only connections of the same uid | done, and the process id comes from there too |
| socket directory `0700`, socket `0600` | sockets `0600`; the directory is `~/.config/capframex`, which the service's settings share, and is created `0700` only where it does not exist |
| location under `$HOME` for Proton, decided once | `~/.config/capframex`, `CAPFRAMEX_SOCKET_DIR` for tests |
| frames in batches | done: up to 63 frames or 10 ms per datagram |
| the C structs are the single definition, the C# side tested against them | done: `cfx-protocol-layout` prints every size and offset, `tests/protocol-layout.txt` keeps the output, a build test here and a unit test of the service compare with it |
| frame ring over memfd (OSD plan 4.2) | not needed for frame times: the daemon passed 189,000 frames in 0.12 s in its test; it stays a topic of the overlay's metrics feed |

### 3.3 Frame metrics - closing the gap to PresentMon
Today's `FrameDataPoint`: frame number, `timestamp_ns`, CPU-side frametime, and - only with
`VK_EXT_present_timing` - actual present time, ms until render complete, ms until displayed. The gap
table is in the architecture plan (3.1). Work, in priority order:

| # | Metric | Approach | Note |
|---|---|---|---|
| 1 | display-side frametime without `VK_EXT_present_timing` | evaluate what is available per driver: the extension (coverage must be measured - it is recent), `VK_GOOGLE_display_timing` where still exposed, otherwise none | the DRM vblank approach of `Display_Timing_Tracker_DEV_PLAN.md` measures the *display*, not the *game's* flips, and cannot attribute flips to a swap chain under a compositor - keep it as a research item, not a plan item |
| 2 | GPU time / GPU busy per frame | Vulkan timestamp queries injected by the layer around the present-side submission are intrusive; preferred: per-process GPU engine time from DRM **fdinfo** sampled by the service and aligned to frames (amdgpu, i915/xe), NVML process utilisation on NVIDIA | validated in the telemetry plan (T6) |
| 3 | present mode, swap-chain format/extent, HDR | from `VkSwapchainCreateInfoKHR` - sent since protocol 2 (`cfx_layer_swapchain`: extent, format, colour space, present mode) and passed on per process; nothing reads the colour space as HDR yet | cheap |
| 4 | animation error | computed in the shared core once display times exist | no layer work |
| 5 | frame generation | examine how FSR-FG/DLSS-FG under Proton present; mark generated frames if distinguishable | research |
| 6 | PC latency | no equivalent source on Linux today | capability stays `unavailable` |

For #1 the old paths are gone since 2026-12-16: the old layer queried
`VK_GOOGLE_display_timing` without the application having enabled it, which no driver of the test
machine offers, and never queried `VK_EXT_present_timing` although it reported it as supported.

In their place is an experiment behind a switch, `CAPFRAMEX_LAYER_PRESENT_TIMING=1` per program
(`native/layer/present_timing.c`, results in `native/README.md`): the layer enables
`VK_EXT_present_timing` for the application, creates the swap chain for it, adds a request and a
present id to every present and holds a frame back until the driver said when it left for the
display. It is the first thing here that changes what an application asked for, and it needs
newer Vulkan headers than the distributions ship (1.4.335; the repository's build has none, so
there the switch compiles to nothing). On the test machine:
- **Wayland surfaces, both drivers:** it works. With vsync every frame has a display time and the
  intervals between display changes are 16.699 to 16.714 ms on the 60 Hz panel; the service
  reports `frames.untilDisplayed`, `frames.displayChange` and `frames.renderComplete` as available
  and a capture's record holds them for every frame. Without vsync only the frames that reached
  the display have a time. Frame rates with the switch on are the ones without it.
- **X11 surfaces (XWayland):** nothing. Mesa reports present timing as unsupported there, NVIDIA
  offers only the stage "queue operations end".
- **Proton:** the game ran through XWayland (Wine's X11 driver stayed loaded with
  `PROTON_ENABLE_WAYLAND=1`), so it gets no display times - which is where most games are.
  vkd3d-proton enables the extension on its own device, uses present ids and present wait, and
  did not create its swap chain for timing.
- The stage is "first pixel out" - when the image left for the display - on both drivers; "first
  pixel visible" is offered by neither. No independent measurement of display times exists on the
  machine: plausibility and the refresh grid are what was checked.
- One run of eleven on the RTX A2000 without vsync delivered next to no frames. The layer had
  asked the driver for more results than it had slots for, the driver refused two presents and
  the layer repeated them, which a driver need not allow. The layer no longer asks without a
  free slot; the failure did not come back in ten runs, six before and four after that change,
  so the cause is likely but not shown.

Open before this can be more than a switch: where the headers come from, what an application sees
of the extra extensions (an anti-cheat, a game that inspects its own swap chain), display times
for X11 windows (nothing in the extension helps there), and the frames it holds back - up to a
second - which the overlay would show late.

OpenGL-native titles are out of scope for 2.0 (Proton/DXVK/VKD3D and native Vulkan cover the
audience); note it in the capability reason.

## 4. Telemetry

Depends on the outcome of `CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md`. Short version of its
answer to "is the Linux kernel suitable?": **yes, as the primary source** (hwmon, DRM/amdgpu/xe/
i915 sysfs, cpufreq, `/proc`, powercap, DRM fdinfo) - with three structural gaps that the design
must cover: the NVIDIA proprietary driver exposes almost nothing through the kernel (NVML is
mandatory), CPU package power (`powercap` RAPL) is root-only, and mainboard sensors depend on
Super-I/O drivers with unlabelled channels.

`Linux.Telemetry` therefore is planned as a set of small readers behind `ITelemetrySource`, each
reporting availability + reason: `HwmonReader`, `CpuReader` (`/proc/stat`, cpufreq, topology),
`MemoryReader`, `AmdGpuReader` (sysfs + `gpu_metrics`), `IntelGpuReader` (xe/i915 sysfs + hwmon +
fdinfo), `NvmlReader` (P/Invoke `libnvidia-ml.so.1`), `DrmFdinfoReader` (per-process GPU time and
VRAM), `RaplReader` (through the optional helper, section 5). Implementation starts only after the
validation report is accepted (L2).

**State on 2026-12-16.** `Linux.Telemetry` exists and the host registers it: `LinuxTelemetrySource`
over one reader per interface - `CpuReader` (`/proc/stat`, cpufreq, topology, hybrid core types),
`CpuHwmonReader` (coretemp, k10temp, zenpower), `RaplReader` (powercap), `GpuReader` with a driver
class per kernel driver (amdgpu, i915/xe, a generic one, and NVIDIA's own driver as a card without
sensors and the reason), `MemoryReader` (`/proc/meminfo`) and `HwmonReader` for every other chip.
**It was written ahead of the validation this section makes the condition, and has not run on a
Linux kernel**: every file access goes through `ILinuxFileSystem`, and the tests hand it file
systems in memory modelled on an AMD desktop, an Intel hybrid laptop and a desktop with an NVIDIA
card. The validation plan stays what decides whether its readings are right, cheap enough and
harmless to the game; nothing in it is ticked off by this code. Not built: NVML, the privileged
helper (without it and without root the RAPL counters cannot be read, CPU package power is not
offered and `telemetry.lowlevel` says why), DRM fdinfo, `gpu_metrics`, a poll scheduler with
per-reader minimum intervals, the Super-I/O label mapping.

Sensors that have a counterpart on Windows carry LibreHardwareMonitor's name, type and unit
("CPU Total", "CPU Package", "GPU Core", "GPU Memory Dedicated", ...), ids are paths of the shape
`/{hardware}/{device}/{type}/{n}` with the device named by where it sits (a PCI address, a package
number) and never by a number the kernel hands out at boot: the shared report and sensor
statistics find a capture's sensors by exactly those names and that shape, so a capture taken on
Linux reads there as one from Windows does.

## 5. Process model and privileges

- `CapFrameX.Service.Linux` runs as the **logged-in user**, no root. Started by the desktop host on
  demand or by a `systemd --user` unit (`capframex.service`, `WantedBy=default.target`) when
  autostart is enabled; XDG autostart as fallback for non-systemd sessions.
- Single instance: lock file in `$XDG_RUNTIME_DIR/capframex/`.
- Start model, as on Windows: the **frontend starts first** and starts the service; started on its
  own the service is an ordinary console application with its logs on the console. A frontend that
  finds a running service through `GET /api/health` attaches to it instead of starting a second one.
- Token hand-over: the frontend passes `CAPFRAMEX_SERVICE_TOKEN` when it starts the service;
  either way the service writes the token to `$XDG_RUNTIME_DIR/capframex/service.token`, mode
  `0600`, rewritten per start and deleted on shutdown, for a frontend that did not start it.
- Tray: StatusNotifierItem over D-Bus, owned by the service (architecture plan section 3);
  optional - no feature depends on it.
- **Optional privileged helper** `capframex-telemetry-helper` (decided by the validation plan, T5):
  tiny root process, socket-activated systemd *system* unit, reads an **allowlist of files**
  (`/sys/class/powercap/*/energy_uj`, selected MSRs if validated as necessary) and returns numbers
  over a Unix socket restricted to the requesting uid via `SO_PEERCRED` + polkit rule. No generic
  file or MSR read. It is the structural counterpart of PawnIO on Windows: the one narrow,
  audited, privileged component. Without it the service runs fine and reports `cpu.power` as
  unavailable with the reason.
- Paths: `$XDG_CONFIG_HOME/capframex` (settings, overlay profiles), `$XDG_DATA_HOME/capframex`
  (database, captures by default), `$XDG_STATE_HOME/capframex` (logs).

## 6. Hotkeys

Global hotkeys are the weak spot of Linux desktops and need an honest capability model:
- **X11 session:** `XGrabKey` through a small native shim or a managed X11 binding - reliable.
- **Wayland session:** the `org.freedesktop.portal.GlobalShortcuts` portal (KDE, GNOME 48+, others
  as they adopt it); the user confirms the binding in a system dialog. Where the portal is missing:
  no global hotkeys - the capability says so, and the UI offers the alternatives: bind a compositor
  shortcut to the CLI (`capframex-ctl capture toggle`, a thin client of the API), or use the
  in-layer hotkey below.
- **In-layer hotkey (later):** the layer can observe key state in the game's own window system
  connection; MangoHud does this. Works on every session type while the game has focus, which is
  exactly when it is needed. Planned with the overlay work, since it shares the input path.
- No evdev/`/dev/input` reading - it needs the `input` group or root and is a keylogger by design.

## 7. On-demand operation

The service follows the on-demand policy of the architecture plan (section 8): no socket server
work, no sensor polling, no fdinfo sampling without a consumer. Specific to Linux:
- The layer is loaded into **every** Vulkan process (implicit layer). It must cost nothing when
  idle: no thread, no allocation in the present hook, a single atomic check, until the service asks
  this pid for frames or overlay.
- Telemetry readers are instantiated per demanded metric; NVML is `dlopen`ed on first NVIDIA
  demand; the helper is contacted only when a privileged metric is demanded.

State 2026-12-16 for the layer: no thread, no allocation and no output per frame; per present two
clock readings, one lock and a few stores. It connects when a swap chain is created, not when the
library is loaded, so a Vulkan process that never presents never connects; it asks for a missing
daemon once per second and reads the daemon's word every 50 ms, both only while it presents. It
does not apply an ignore list: the shared capture owns that, and a process nobody subscribes to
sends nothing. During the start of Steam and a game only the game connected.

## 8. Packaging

- State 2026-12-16: `native/` has a CMake build with an install step - the manifest names the
  library by its file name alone, so one manifest serves both bitnesses - and
  `packaging/install-user.sh`, which installs layer and daemon below `~/.local` with an absolute
  `library_path` and enables the daemon as the systemd user service `capframex-daemon`. Steam's
  container picked the user-level layer up. No package exists; the 32-bit layer builds and is
  installed by nothing.
- Native: layer built from the `CapFrameX.OSD` submodule (`linux/vk_layer`) or staged from the
  prebuilt folder, through `CapFrameX.Service.Linux/native/layer`; manifest installed to
  `/usr/share/vulkan/implicit_layer.d/` (package) or `~/.local/share/vulkan/implicit_layer.d/`
  (user install/AppImage helper), with a **relative or install-prefix-correct** `library_path`
  instead of today's hard-coded `/usr/lib/...`; 32-bit layer build for 32-bit Proton titles
  (`lib32`/`i386` multiarch) - same shadowing concern as on Windows: both manifests share the layer
  name, so each must only be reachable by loaders of its bitness (distribution lib dirs handle it).
- Service: self-contained .NET publish (`linux-x64`), installed with the host (UI plan 6.5);
  AppImage, an Arch package and `.deb` first. The AppImage cannot install a system-wide layer - it
  offers a user-level layer install on first start. The Arch package is a PKGBUILD with a `lib32-`
  companion for the 32-bit layer; it is what CachyOS, the KDE reference system of the UI plan, and
  Arch install through pacman.
- Helper: separate optional package (`capframex-telemetry-helper`) because it installs a root unit
  and a polkit rule.
- **Flatpak Steam**: the game runs in Steam's sandbox; an implicit layer on the host is invisible
  there and the socket path is not shared. Needs a Vulkan-layer Flatpak extension
  (`org.freedesktop.Platform.VulkanLayer.*`, as MangoHud ships) plus a filesystem override for the
  socket directory. Planned after the first release; documented as a known limitation until then.
- Steam Deck / SteamOS (read-only root, gamescope session): user-level install only; gamescope
  affects hotkeys and overlay composition - part of the test matrix, not a separate code path. The
  CachyOS Handheld Edition starts into a gamescope session of the same kind (forked from Valve's)
  and belongs to this case: no desktop, so no window of ours - capture and overlay run through the
  service and the layer alone (the UI plan's "No UI" mode).
- CachyOS (reference system for KDE Plasma, UI plan 6.5): its gaming packages bring MangoHud,
  Gamescope and GOverlay (`cachyos-gaming-applications`) and Proton-CachyOS as the default Proton.
  A second implicit overlay layer and a Proton that is not Valve's are the normal case there, so
  the coexistence tests of the OSD plan (X5) and the Proton title of L1 run on it.

## 9. Phases

| Phase | Scope | Acceptance |
|---|---|---|
| **L0** | Salvage (section 2), delete `src/app`, move old layer + daemon to `native/legacy/`, `CapFrameX.Service.Linux` host + `Linux.Platform` ports (paths, trash, lifecycle, system info) | host starts as user on Ubuntu LTS, Fedora and CachyOS; conformance suite green; M1 of the UI plan (records + analysis) works, including import of old CSV captures |
| **L1** | `Linux.Capture` as daemon client; `IFrameSource`; capture through the shared orchestrator; records in the shared JSON format | capture of a native Vulkan title and a Proton title from the Angular UI; record opens on Windows |
| **L2** | Telemetry per accepted validation report; optional helper | sensors + well-known metrics live in UI and in records; unavailable metrics carry reasons |
| **L3** | Protocol hardening and idle-cost rules for the layer (done 2026-12-16 with protocol 2, section 3); whether the service takes the daemon's place is open (3.1) | layer idle cost verified (section 7); reconnect after a daemon and a service restart |
| **L4** | Frame-metric gap work (3.3 #1-#4), hotkeys (section 6), `capframex-ctl` | capability matrix documented per GPU vendor/driver |
| **L5** | `Linux.Overlay`: profile + metrics feed to the OSD layer (OSD plan X3-X6); in-layer hotkey | the five presets of the overlay plan render in a native and a Proton title |
| **L6** | Packaging (section 8), Flatpak extension | install/upgrade/remove on the distro matrix of the UI plan |

L0 and L1 do not depend on the telemetry validation; the validation runs in parallel from day one.

## 10. Risks

| Risk | Mitigation |
|---|---|
| `VK_EXT_present_timing` coverage too thin -> no display-side metrics on most systems | measure coverage in L1 on the test matrix; UI shows CPU-side frametime with a clear label; do not block the release on it |
| Implicit layer in every Vulkan process causes crashes/anti-cheat issues attributed to CapFrameX | idle-cost and passivity rules (section 7); disable env var documented; layer version handshake. An ignore list inside the layer was planned and not built: an unsubscribed process costs two clock readings per present |
| Proton container / Flatpak cannot reach the socket | socket under `$HOME` (already), Flatpak extension in L6, clear diagnostics in the UI ("layer loaded but cannot reach service") via a layer-written breadcrumb file |
| Hotkeys unusable on some Wayland compositors | portal + CLI + in-layer hotkey; capability reasons |
| NVIDIA users get less telemetry than on Windows | NVML covers load/clock/power/temp/VRAM/throttle reasons; board sensors via hwmon as for everyone |
