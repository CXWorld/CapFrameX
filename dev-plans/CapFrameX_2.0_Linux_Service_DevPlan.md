# CapFrameX 2.0 Linux Service - Development Plan

Last updated: 2027-01-02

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
> **Layers (requirement 2026-09-20, as it stands since 2026-12-18):** the overlay on Linux is drawn
> by the **`CapFrameX.OSD` Vulkan layer**, built for Linux from `CapFrameX.OSD.Shared` and
> `CapFrameX.OSD.Linux` of that repository (its `release/2.0.0`). The presents keep coming from the
> capture layer of this folder (requirement 2026-12-16, below): two implicit layers, measured
> together on 2026-12-18. Merging them is an option for later, not the plan. See
> `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md` (sections 1.2, 4 and 5). Where this plan says "the
> layer" it means the capture layer; the other one is "the OSD layer".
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
the daemon; the question comes back if the two layers are ever merged (OSD plan, section 5).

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
| additions without a new version | done for the hotkeys (6.1): the daemon names them in its welcome, the layer by its version, and unknown message types are skipped |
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
mandatory, and NVAPI adds what NVML lacks - 4.1), CPU package power (`powercap` RAPL) is
root-only, and mainboard sensors depend on Super-I/O drivers with unlabelled channels.

`Linux.Telemetry` therefore is planned as a set of small readers behind `ITelemetrySource`, each
reporting availability + reason: `HwmonReader`, `CpuReader` (`/proc/stat`, cpufreq, topology),
`MemoryReader`, `AmdGpuReader` (sysfs + `gpu_metrics`), `IntelGpuReader` (xe/i915 sysfs + hwmon +
fdinfo), `NvmlReader` (P/Invoke `libnvidia-ml.so.1`) with NVAPI beside it (`libnvidia-api.so.1`,
4.1), `DrmFdinfoReader` (per-process GPU time and VRAM), `RaplReader` (through the optional
helper, section 5). Implementation starts only after the
validation report is accepted (L2). (It started before: the source was written
ahead of the validation and then run on the first machine, below. The validation plan stays what
decides for the hardware that machine does not have.)

**State on 2026-12-17.** `Linux.Telemetry` exists, the host registers it, and it has run on one
real machine (section 1): `LinuxTelemetrySource` over one reader per interface - `CpuReader`
(`/proc/stat`, cpufreq, topology, hybrid core types), `CpuHwmonReader` (coretemp, k10temp,
zenpower), `RaplReader` (powercap), `GpuReader` with a driver class per kernel driver (amdgpu,
i915/xe, a generic one, and **NVML for NVIDIA's own driver**), `MemoryReader` (`/proc/meminfo`),
`BatteryReader` (`/sys/class/power_supply`) and `HwmonReader` for every other chip.
`tools/cfx-telemetry-probe` runs the source by itself: what it lists, what it reads, how long a
read takes and what the reads cost.

What the machine showed, and what was built for it:
- **Slow sensors.** A read of all 72 sensors the first version offered took 45 ms. A fan behind
  the embedded controller took 3.2 and 4.9 ms per read, the ACPI thermal zone 2.2 ms, a memory
  module's temperature on I2C 1.3 ms, an NVMe drive's 0.13 to 0.5 ms with single reads of 22 ms,
  a core's temperature 0.14 ms when the core sleeps (the read wakes it). Such sensors are now
  read at most once per interval - 1 s for the processor's temperatures and the battery, 2 s for
  board chips, 5 s for memory modules, 10 s for NVMe and 60 s for SATA drives - and say so in the
  catalogue (`MinInterval`). A read of all 92 sensors takes 2.0 ms.
- **NVML and a card that sleeps.** In this laptop the kernel suspends the NVIDIA card while
  nothing renders on it. Connecting NVML and every query wake it and block for 2 s; polling
  temperature, power, load, clocks or the clock reasons does not keep it awake (it sleeps after
  about 20 s and the next query wakes it), polling its memory does; for a second after a wake
  the power reads 749.773 W. So the reader looks at the device's `power/runtime_status` before
  every read and does not call the library while the card sleeps or changes state, asks an idle
  card's memory once a minute, and reports no power and load for 2 s after a wake - taken from the
  kernel's count of the card's time suspended, so a card that has been up for a while is read at
  once (4.1, "A capture's first seconds"). Measured: the
  card stayed asleep through discovery and through reads four times a second; after a game it
  went to sleep 13 s later and stayed asleep for the 190 s the reads went on. Closing the
  connection - the service's exit - wakes the card once.
- **The Intel GPU's load** has no file. It is taken from the engine times of the user's DRM
  clients (`/proc/<pid>/fdinfo`): 98.3 % against 98.5 % from an independent reading with the cube
  uncapped, 4.7 % against 4.7 % with vsync. What another user's processes render is not in it.
- **Against other instruments:** CPU load 100.0 / 100.0 % on a pinned core and 6.50 / 6.58 % in
  total; with the RAPL counters made readable for the run, package power 18.52 W against 18.56 W
  from the counters read by root, cores 12.90 / 12.94 W, platform 23.06 / 23.17 W; a busy
  P-core's clock 3800 MHz against 3804 MHz from its APERF/MPERF registers (a busy E-core 3100
  against 2234 MHz, where the kernel applies a factor of its own and which is right is open);
  the NVIDIA card under load 93.7 % (nvidia-smi 92 to 98 %), 26.9 W (24.8 to 27.2 W), 35 MiB of
  memory (35 MiB).

Not met and not built:
- **The cost criterion of the validation plan (T3).** With a lease on its sensors the service
  used 1.2 to 2.0 % of one processor at four reads a second, whether the lease held one sensor
  or all 92 (without a lease 0.25 %). What costs is the tick, not the sensors: the probe alone
  spends 1.6 ms of processor time per wake reading one cheap sensor, on processors that idle at
  800 MHz. Whether a game's frame times notice any of it was not measured.
- NVAPI beside NVML (4.1) is built and was run on this machine; its fans in revolutions and its
  power topology were not, the card has neither.
- The privileged helper's stages 3 and 4 (stages 1 and 2 - the RAPL counters and the Intel GPU's
  PMU through perf, Intel's registers - are built: 5.1; without the helper CPU package power is
  not offered and `telemetry.lowlevel` says why), per-process GPU time (T6),
  amdgpu's `gpu_metrics`, the Super-I/O label mapping.
- Not run on hardware: AMD processors (but for their package power, measured on a Ryzen 7 9800X3D
  on 2026-12-20: 5.1) and graphics cards, Intel Arc and the `xe` form of the
  engine times, a desktop NVIDIA card with fans, a Super-I/O chip, a battery that discharges.
  The tests hand the source file systems in memory modelled on such machines, and an NVML that
  answers from memory.

**A capture logs its sensors** (2026-12-17, later the same day; the shared core's
`CaptureSensorLog`, which both hosts get with the telemetry). On this machine, vkcube captured
for 12 s through the service:
- The record holds the sensors logged by default, read every 0.25 s from the run's first frame
  on: 48 reads, the first 0.01 to 0.04 s after the first frame, the intervals adding up to the
  last read's time. A processor kept busy from 5.0 to 9.0 s after the start request shows in the
  record's "CPU Max" from the read at 5.25 s to the one at 9.00 s: the sensor time line sits on
  the frames' to within one read.
- With the cube on the NVIDIA card the record lists that card before the integrated GPU, which
  the catalogue lists first: load 94.6 % (91 to 97), 26.7 W, 1955 MHz, 49 C, the Intel GPU 4.4 %.
  1.x and the report read a capture's GPU from the first sensor named "GPU Core".
- With the cube on the Intel GPU and the NVIDIA card asleep at the start of the capture, the card
  stayed asleep through the capture and the record has no sensor of it. (Starting a Vulkan
  program wakes the card for about 20 s whichever GPU it renders on, and so does its end; neither
  is the service's doing.)
- Before a capture nothing is read, however long the game presents; the readings stop 5 s after
  the capture's processing, with the registry's grace period.
- The record's sensor statistics name the hardware from the sensors ("12th Gen Intel Core
  i5-12600HX", "NVIDIA RTX A2000 8GB Laptop GPU"): a capture of 2.0 has no system information yet.
- Cost, in a service that is warm, with the cube at 60 FPS: armed 1.0 % of one processor,
  capturing without sensors 1.0 %, capturing with the logged sensors 1.9 to 2.1 %. The sensors of
  a capture cost about 1 % of a processor - the hub's tick again (T3 above).

Sensors that have a counterpart on Windows carry LibreHardwareMonitor's name, type and unit
("CPU Total", "CPU Package", "GPU Core", "GPU Memory Dedicated", ...), ids are paths of the shape
`/{hardware}/{device}/{type}/{n}` with the device named by where it sits (a PCI address, a package
number) and never by a number the kernel hands out at boot: the shared report and sensor
statistics find a capture's sensors by exactly those names and that shape, so a capture taken on
Linux reads there as one from Windows does.

### 4.1 NVAPI beside NVML (the owner's decision of 2026-12-17; built and run on the test machine the same day)

NVML does not report what the Windows reader takes from NVAPI: the hot spot, the core voltage,
the voltage limit, the bus load, a fan's speed in RPM. NVIDIA's driver for Linux installs
`libnvidia-api.so.1` ("NVAPI provides an interface for managing properties of GPUs", its README)
with the export NVAPI has on Windows, `nvapi_QueryInterface`, and on the test machine 22 of the 28
interface ids of the Windows reader answered for the ordinary user (validation plan 6a). So the
NVIDIA driver class has a second library. No helper is involved.

**What it adds**, under the Windows reader's names and indices, so a capture and an overlay
profile read alike on both systems. None is logged by default, as none is on Windows.

| Sensor | Id | From | On the test machine (RTX A2000 Laptop, driver 595.104.02) |
|---|---|---|---|
| GPU Hot Spot (well-known metric `gpu.temp.hotspot`) | `temperature/1` | `GetThermalSensors`, sensor 1 | 57.8 to 61.9 C under the cube beside a core of 48 to 52 C; the reference script 60.1 to 61.1 C in the same seconds |
| GPU Bus | `load/4` | `GetUsages`, domain 3 | 40 to 42 % under the cube (reference 40 to 41 %), 0 idle |
| GPU Power, GPU Board Power (% of the design power; the watts stay NVML's `power/0`) | `load/5`, `load/6` | `ClientPowerTopologyGetStatus`, by domain | no entry on this card: not listed |
| GPU Voltage | `voltage/0` | `GetCurrentVoltage` | 1.081 V under the cube (reference 1.0813 V), 0.625 to 0.631 V idle |
| GPU Fan; GPU Fan 1, GPU Fan 2, ... for several (RPM; NVML's duty stays `control/n`) | `fan/n` | `ClientFanCoolersGetStatus`, else `GetTachReading` | both "not supported": not listed |
| GPU Voltage Limit | `factor/2` | `PerfGetStatus`, the bit of value 4 | 1 under the cube uncapped (status 0x4), 0 idle (0x10, a bit the Windows reader does not name) |
| GPU Memory Junction | - | - | not offered: its sensor could not be told (below) |

**NVML stays the source for everything both have** - core temperature, the three loads, the
clocks, power in watts, memory, the power and the thermal limit - because polling those through
NVML lets a card sleep and polling NVAPI does not (below), and because NVML is the documented
library. NVAPI's own copies of them are not offered a second time.

**How a card is asked**, from what the machine showed (validation plan 6a):
- **Every NVAPI call keeps an idle card awake.** Asked alone four times a second for a minute,
  each function the reader uses kept the card awake - the thermal sensors, the voltage, the
  performance status, the usages, the power topology, the bus number, and the coolers while
  answering "not supported" -, where the card slept 21 s after the connection without them. So
  there is no rule per call: on a card the kernel may suspend (`power/control` is `auto`) NVAPI is
  asked only while NVML's core load is above zero, which costs the card no sleep, and for 5 s
  after; its sensors have no value otherwise, as a sleeping card's have none. Since NVML reports
  no load for 2 s after a wake, NVAPI is not asked then either. A card that never sleeps is asked
  whenever its sensors are.
- **Loading touches nothing.** The library is loaded with the dynamic loader when the hardware is
  discovered, as NVML is, and only `nvapi_QueryInterface` is looked up. The interfaces are asked
  for, each once, by the first connection; NVAPI is connected (`NvAPI_Initialize`, 2 ms on an
  awake card, 2 s and a wake on a sleeping one) by the first read that may ask it or by a
  discovery that finds the card awake - never while `runtime_status` says the card sleeps,
  suspends or resumes. A failed connection is left alone for 10 s, as NVML's.
- **What a card has is asked once.** At the first connection each interface is tried with the
  Windows reader's structure versions, the thermal sensors bit after bit as on Windows. One that
  answers anything but success costs its sensors and nothing else, and the reader's statuses say
  which and why (`gpu.nvapi`, apart from the card's own `gpu` status, so a card whose NVML sensors
  work is never described as one without sensors). A card that has slept since the service
  started is listed with the usual readings - hot spot, voltage, bus load, voltage limit; no fan
  and no power topology, which a card that sleeps, a laptop's, does not have - until a discovery
  finds it awake.
- A card is matched to its NVAPI handle by its PCI bus (`GetBusId`, asked once per connection:
  polled, even it kept the card awake). Two GPUs that report one bus - cards in two PCI domains -
  are not told apart and get no NVAPI sensor.
- "Not initialized", "no NVIDIA device", an invalid or an invalidated handle give the connection
  up (`NvAPI_Unload`), during the first questions too; the next read connects anew and finds the
  card's handle again. Any other failure costs that read.
- `NvAPI_Unload` of a sleeping card took 2.08 s and woke it, and the end of a process connected to
  NVAPI woke a sleeping card - as the end of one connected to NVML does. So the source's end
  unloads only while a card is awake and otherwise leaves it to the process's end, which wakes the
  card once.
- Only functions that read are bound. The Windows reader also sets fan levels through NVAPI; that
  is not taken over.
- The GeForce RTX 50 series reports no hot spot: its sensor 1 is the core, which is how the Windows
  reader takes it. Such a card, told by its name as on Windows, gets no hot spot sensor, and the
  status says why.

**Settled on the test machine:** which call keeps a card awake - every one; whether
`NvAPI_Unload` wakes a sleeping card - yes; a 32-bit service would not need the library - there is
none. **The memory junction could not be settled:** the card has nine thermal sensors - 0 the core,
1 the hot spot, 2 to 5 within 0.2 K of the core, 6 about 7 K above it, 7 0.3 to 0.9 K above it, 8
in whole degrees within 1 K of it - and `nvidia-smi` reports no memory temperature for it ("N/A"),
so nothing shows which is the memory. The Windows rule for its generation (sensor 9) names a sensor
the card does not have, so Windows shows none for it either.

**Not settled:** a desktop card with fans and a power topology - there is none with Linux at hand,
so the fans in revolutions and the power shares are tested only against an NVAPI that answers from
memory; two NVIDIA cards in one machine (whether connecting, which lists both, wakes the other);
the memory junction on current cards; since which driver version the library is installed (the
README of 550.54.14 lists it). The per-module memory temperatures of the RTX 50 cards come from the
PawnIO module on Windows and have no counterpart.

**Implementation.** In `CapFrameX.Service.Linux.Telemetry/Readers/Gpu/Nvidia`, beside the NVML
files and shaped like them:
- `INvapiLibrary` / `INvapiLoader` (what the reader asks, so tests can answer from memory),
  `NativeNvapiLoader` / `NativeNvapi` (`NativeLibrary.TryLoad("libnvidia-api.so.1")`, the
  functions called through their addresses, cdecl, the structures with fixed buffers; a test
  checks their versions against the Windows reader's sizes 168, 76, 1360, 136, 1704 and 72 bytes),
  `AbsentNvapiLoader` for a source that was handed a file system of its own, `NvapiStatus` (the
  texts of `nvapi.h` in managed code: `NvAPI_GetErrorMessage` would be one more call into the
  driver).
- `NvidiaRuntime` holds the second library and its connection and lists the GPUs by bus;
  `NvidiaCard` holds the handle, what NVAPI can read (`NvapiCapabilities`) and the rule for a card
  that may sleep; `NvidiaGpuDriver` adds the sensors and the statuses. Outside `Readers/Gpu`: the
  source's internal constructor takes the loader (an optional argument, so the existing tests run
  unchanged with no NVAPI), and `TelemetryReaders.GpuNvapi` names the new status.
- The interfaces, with the structure versions the Windows reader uses (`Interop/NvApi.cs` of the
  Windows telemetry project; version = size of the structure | version << 16):

  | Interface | Id | Structure |
  |---|---|---|
  | `NvAPI_Initialize` / `NvAPI_Unload` | 0x0150E828 / 0xD22BDD7E | - |
  | `NvAPI_EnumPhysicalGPUs`, `NvAPI_GPU_GetBusId` | 0xE5AC921F, 0x1BE0B8E5 | 64 handles; the bus number |
  | `NvAPI_GPU_GetThermalSensors` | 0x65FE3AAD | v2, 168 bytes: mask, 8 reserved, 32 temperatures in 1/256 C; the mask is found by asking bit after bit, as on Windows |
  | `NvAPI_GPU_GetCurrentVoltage` | 0x465F9BCF | v1, 76 bytes; microvolts |
  | `NvAPI_GPU_PerfGetStatus` | 0x3D358A0C | v1, 1360 bytes; limit bits 1 power, 2 temperature, 4 voltage |
  | `NvAPI_GPU_GetUsages` | 0x189A1FDF | v1, 136 bytes; entry 3 is the bus |
  | `NvAPI_GPU_ClientFanCoolersGetStatus`, `NvAPI_GPU_GetTachReading` | 0x35AED5E8, 0x5F608315 | v1, 1704 bytes; RPM per cooler |
  | `NvAPI_GPU_ClientPowerTopologyGetStatus` | 0xEDCF624E | v1, 72 bytes; thousandths of a percent per domain |

**Tests:** `NvidiaNvapiTests` (43) with `FakeNvapi`, an NVAPI that answers from memory, counts its
calls and hands out new handles with every connection: the sleeping card is not asked at all; the
idle card is not asked after the discovery; a working card is asked from its settled wake until
5 s after its load; a missing library costs exactly the NVAPI sensors (the listing equals NVML's
alone); each interface that answers "not supported", "no implementation", "incompatible structure
version" or is not in the library costs its sensors and nothing else; the four statuses of a lost
connection give it up and the next read makes it anew, also during the first questions; a failed
connection is tried again after 10 s; two GPUs on one bus; the RTX 50 rule; the end of the source.
21 changes to the rules, one at a time: 19 failed a test - two of them only after this list gained
the test of a connection lost during the first questions and the fake its new handles -, and the
two that did not are equivalent: asking a card while it settles (the rule already needs NVML's
load, which a settling card does not report) and offering coolers that answered "not supported"
(their count is then 0).

**Done when**, checked on the test laptop on 2026-12-17 (`~/cfx/track-a/cfx-nvapi-verify.sh`; a
uprobe on `nvapi_QueryInterface` in a tracing instance of its own, removed after each run, records
every call with the card's state at that moment):
- [x] **The values.** Under the cube on the NVIDIA card, the probe and `cfx-nvapi-watch.py` at the
  same time: hot spot 60.3 and 60.7 C against 60.1 to 61.1 C, voltage 1.081 against 1.0813 V, bus
  40 to 42 against 40 to 41 %, voltage limit 1 against status 0x4, beside NVML's core at 48 to
  52 C, 91 to 98 % and 26.5 to 27.1 W. In the service with a lease on the card's 17 sensors: the
  same four in the history, 54 values each, from the settled wake to 5 s after the load. In a capture with the
  four selected for logging (`PATCH /api/sensors`): the record carries "GPU Hot Spot" 70.5 C
  (69.8 to 71.2; reference 71.1 to 71.4), "GPU Voltage" 1.081 V, "GPU Bus" 40.8 % (40 to 42),
  "GPU Voltage Limit" 1, beside NVML's "GPU Core" 60.8 C, 93.0 % and 29.1 W.
- [x] **The card's sleep.** The service with a lease on every NVIDIA sensor, renewed every 10 s:
  the cube for 12 s, then nothing; the card slept 16 s after the cube had ended and stayed asleep
  for the 194 s until the service was stopped, whose end woke it. NVAPI's values ended 5 s after
  the load, NVML's when the card slept. The probe reading every NVIDIA sensor four times a second:
  with the card asleep throughout, 240 reads and no value; with the card awake and idle at the
  discovery, asleep 21 s later and until the probe ended, no NVAPI value.
- [x] **`nvapi_QueryInterface` is not reached while the card sleeps.** Four runs with a
  connection: 11 calls each from the service or the probe (one per interface), every one with the
  card `active`, at the first working read or at a discovery that found the card awake; the
  reference script's 9 likewise. The run with the card asleep throughout: none.
- [x] **Without the library the card is listed as today.** The probe with `libnvidia-api.so.1`
  hidden (a private mount namespace with `/dev/null` over it): 92 sensors, the source line and
  every sensor line equal to the probe built from the commit before this change; one status line
  more, "gpu.nvapi ... cannot be used here: libnvidia-api.so.1 was not found". With the library
  the card has four sensors more: GPU Hot Spot, GPU Bus, GPU Voltage, GPU Voltage Limit.

**A capture's first seconds** (closed the same evening). At first a capture's NVIDIA readings
began 2.25 s late - 9 of the 40 reads of the capture above had no load, no power and no NVAPI
value: nothing reads the card before a capture, so its first read took a card that had been
rendering for 7 s for one that had just woken, and NVAPI waits for NVML's load. When a card woke
is now taken from the kernel. `power/runtime_suspended_time` counts a device's time suspended in
milliseconds and stops when a resume begins (measured: the count stood still from "resuming" on,
"resuming" to "active" took 1.70 to 1.76 s in eight wakes, and reading the count leaves a
sleeping card asleep). Each look at the card keeps the count; at the first look that finds it
awake, the time since the previous look less the time suspended in between and 2 s for the resume
is how long the card has been up, and the 2 s of settling count from then. A card the count shows
to have slept and woken between two looks that both found it awake settles again, which it did not
before. Without the count, or at the very first look, a card settles from the read that finds it
awake, as before.

Where the card woke more than once since the previous look the count takes it to have been up
longer than it was: on the test laptop a read 1 s after a second wake took the card for up 20 s
and reported 12.2 W (4.2 W idle). **NVML's load samples close that** (`nvmlDeviceGetSamples`,
measured with two wakes 26 s apart): the driver samples the load every 200 ms while the card is up,
the first sample 0.06 s after "active", none while it sleeps - the samples of the earlier wake ended
6.6 s before the card went to sleep -, and it keeps the samples of the earlier wake beside the new
ones (71 in all, times in microseconds since the Unix epoch). The last run of samples without a gap
of more than a second therefore began when the card came up last, however often it woke before.
They are asked once per wake, at the first look that finds the card awake; samples that stopped
more than a second ago may be an earlier wake's and tell nothing. Of what the samples and the
count tell, the shorter time counts - the run cannot be longer than the truth, the count cannot be
shorter -, and without either the card settles from the read, as before.
- Checked on the test laptop: the capture as above, the card awake for 7 s when it started - all
  40 reads of every NVIDIA sensor in the record, NVML's and NVAPI's, with the count alone and again
  with the samples; the probe reading four times a second through a wake - load, power and the
  NVAPI values first 2.25 s after the first read that found the card awake, as before; the probe
  reading once while the card slept and once 40 s later, the card having woken twice in between and
  been "active" for about 1 s: no power and no load (settling), where the build before the samples
  reported 12.2 W and 0 %.
- Tests: eight in `NvidiaNvmlTests`, one in `NvidiaNvapiTests`. Eleven changes to the rule each
  failed a test: the count unused, no allowance for the resume, the time suspended not subtracted,
  a sleep between two awake looks not seen, every look taken for a wake, the samples not asked, no
  gap seen in them, stale samples trusted, the longer of the two times taken, the samples taken
  over the count, the samples asked with every read.

### 4.2 Power measurement devices (built 2027-01-02)

Powenetics v2 and BENCHLAB, as on Windows (Windows service plan, 3a). **Neither has been tried: no device is here.** They were played, by pseudo terminals and by virtual
USB devices of the kernel (`vhci_hcd`), to the real service on the test laptop.

- *What a device says* is in `CapFrameX.Service.Shared/src/CapFrameX.Service.Pmd` and the same for both platforms. *The ports* are in `CapFrameX.Service.Linux.Pmd`: a stream
  over the kernel's calls (`SerialPort`), without a package, and the list of ports (`LinuxSerialPorts`).
- *Powenetics v2* is the meter of Windows with another port. It sends a thousand packets a second. A read collects them for 10 ms, which took the test laptop from 894 to
  187 wake-ups a second and from about 4.3 to 1.7 % of one processor.
- *BENCHLAB* is asked directly (`BenchlabSerialMeter`): its maker's service is a program for Windows, under the GPL. The protocol is ported from his library for Python
  (benchlab-pycore, MIT), whose notice travels with the assembly. The answer has no frame, no checksum and says nothing about its form, which differs between the two models
  and with the firmware. The maker describes each firmware in a file; the forms here are checked against all twelve (`benchlab-contracts.json`). Any other firmware is refused
  with a sentence, and so is an answer that has not exactly the length its firmware should have. **So a new firmware needs a line in `BenchlabLayout`.** Only three questions
  are ever asked, none of which changes anything in the device.
- *Lines, sums and names* are those Windows shows; a test puts the same bytes through both ways.
- *Only ports on USB are listed*, by the name udev gives them in `/dev/serial/by-id`, which says what is connected and stays the same at another socket. The dozens
  of `ttyS` a kernel has without anything behind them are not, nor is a port of the mainboard.
- *Permission.* Linux keeps serial ports for a group (`dialout`, on Arch `uucp`) that a new user is not in, so "not allowed" is the usual first answer. It names the command
  for the group this port really has. For the BENCHLAB there is a rule of udev as well, `packaging/pmd-access.sh install`: whoever sits at the PC may use it, without a group
  and without signing in again. Its number on USB is ST's for everybody, so the rule covers other devices with such a chip too.
- *No rule for a Powenetics.* It is a plain USB serial adapter. Its numbers are those of the adapter's chip, which 3D printers, controllers and modems have as well: a rule
  would open all of them to every program of the user. Which chip it has nobody here has seen.

## 5. Process model and privileges

- `CapFrameX.Service.Linux` runs as the **logged-in user**, no root. Started by the desktop host on
  demand or by a `systemd --user` unit (`capframex.service`, `WantedBy=default.target`) when
  autostart is enabled; XDG autostart as fallback for non-systemd sessions.
- Single instance: lock file in `$XDG_RUNTIME_DIR/capframex/` (`ServiceInstance`, shared with Windows, since 2026-12-23;
  not yet run on a Linux PC). Its log stays on the console, which systemd keeps in the journal.
- Start model, as on Windows: the **frontend starts first** and starts the service; started on its
  own the service is an ordinary console application with its logs on the console. A frontend that
  finds a running service through `GET /api/health` attaches to it instead of starting a second one.
- Token hand-over: the frontend passes `CAPFRAMEX_SERVICE_TOKEN` when it starts the service;
  either way the service writes the token to `$XDG_RUNTIME_DIR/capframex/service.token`, mode
  `0600`, rewritten per start and deleted on shutdown, for a frontend that did not start it.
- Tray: StatusNotifierItem over D-Bus, owned by the service (architecture plan section 3);
  optional - no feature depends on it.
- **Privileged helper** `capframex-telemetry-helper` (T5 of the validation plan; decided on
  2026-12-17 that CapFrameX has it): a small socket-activated systemd *system* service that reads
  a fixed list of values and returns numbers over a Unix socket only the owning user can open.
  No generic file, register or command access. It is the structural counterpart of PawnIO on
  Windows: the one narrow, audited, privileged component. Without it the service runs as it does
  today and says for each missing sensor why. In detail: 5.1.
- Paths: `$XDG_CONFIG_HOME/capframex` (settings, overlay profiles), `$XDG_DATA_HOME/capframex`
  (database, captures by default), `$XDG_STATE_HOME/capframex` (logs).

### 5.1 The telemetry helper in detail (2026-12-17)

**Why the first plan changed.** The plan was a root process reading an allowlist of files with a
polkit rule. What the test machine showed (validation plan 6a): the RAPL counters are events of
perf's `power` PMU and the Intel GPU's engine times of the `i915` PMU, and both open for an
ordinary user's process that has `CAP_PERFMON` and nothing else (refused without it; as root,
perf and powercap read 0.800 W over the same 5 s). So the helper everyone gets is no root
process. Raw registers need more - `CAP_SYS_RAWIO` and `CAP_DAC_READ_SEARCH`, measured - and
get a unit of their own that is installed separately. There is no polkit rule: the socket's
owner decides who may ask, which the kernel checks, and a rule that authorises callers is where
LACT's daemon was bypassed in 2026.

**Stages.**

| Stage | Unit | Capabilities | Values | State |
|---|---|---|---|---|
| 1 | `capframex-telemetry-helper@<uid>` | `CAP_PERFMON` | CPU Package, CPU Cores, CPU Graphics, CPU Platform power (perf `power`: `energy-pkg`, `-cores`, `-gpu`, `-psys`; on AMD `energy-pkg` alone); the integrated Intel GPU's power (`energy-gpu`), engine busy time, actual frequency and RC6 residency (perf `i915`; `xe` where its PMU exists) | built and run on the test laptop, 2026-12-17; the package power of a Ryzen 7 9800X3D, 2026-12-20 (below) |
| 2 | `capframex-telemetry-helper-lowlevel@<uid>` | `CAP_SYS_RAWIO`, `CAP_DAC_READ_SEARCH` | Intel: CPU Core voltage and each core's VID (0x198), Bus Speed (0xCE), the eleven performance limit reasons (0x64F, on the models the Windows reader lists), Uncore Ring Clock (the kernel's `intel_uncore_frequency/*/current_freq_khz`, root's file) | built and run on the test laptop, 2026-12-17 (below) |
| 3 | the same unit | the same | AMD: each core's VID (0xC0010293; its P-state is not read), core energy (0xC001029A; kernel 6.14 and later also have it as perf's `power_core` PMU, which `CAP_PERFMON` opens, so it can move to stage 1), the SMU table through `ryzen_smu` (section 8), SVI2 rails through zenpower where it is loaded | the VID built and run on the first AMD machine, a Ryzen 7 9800X3D, 2027-01-02 (development log); the rest planned |
| 4 | the same unit, off under lockdown | the same | Intel's memory controller clocks (IMC Clock, Memory Data Rate, DRAM Frequency, Memory Gear) through `/dev/mem`; the NGU and D2D clocks from `/sys/class/intel_pmt` | planned |

**The process.** One program in C11, `CapFrameX.Service.Linux/native/helper` (CMake option
`CFX_BUILD_HELPER`, on), started by systemd through socket activation and gone 10 s after its
last client: with no privileged sensor in use there is no helper process. It links nothing but
libc. It opens nothing it is not asked for: a perf event or a register is opened when a client
subscribes to its value and closed with the subscription.

**The units** (`native/packaging/capframex-telemetry-helper@.socket` and `@.service`, the
instance is the user's numeric id):
- socket `/run/capframex-telemetry-helper/<uid>/helper.sock`, `SOCK_SEQPACKET`, `SocketUser=<uid>`,
  `SocketMode=0600`: only that user's processes can connect, and the helper checks the peer's uid
  (`SO_PEERCRED`) once more;
- service: `DynamicUser=yes`, `AmbientCapabilities=` and `CapabilityBoundingSet=` set to the
  stage's capabilities, `NoNewPrivileges=yes`, `ProtectSystem=strict`, `ProtectHome=yes`,
  `PrivateNetwork=yes`, `PrivateTmp=yes`, `RestrictAddressFamilies=AF_UNIX`, a system call filter
  that has `perf_event_open` and no write to a device; the low-level unit additionally
  `DeviceAllow=char-cpu/msr r` and the `msr` module loaded by `modules-load.d`.
- `native/packaging/mainboard-driver.sh install|remove|status` (root, called by the two scripts
  below): has the kernel's driver for the Super-I/O chip of a desktop loaded at boot.
- `native/packaging/install-helper.sh [--lowlevel] [--no-mainboard]` and `uninstall-helper.sh` (root): copy the
  program to `/usr/local/libexec`, install the units, enable the socket for the calling user.
  The packages of section 8 do the same.

**The protocol** (`native/protocol/capframex_helper_protocol.h`, version 1, fixed little-endian
structures as the layer's protocol, a layout test beside the existing one):
- `HELLO` (magic, version) -> `CATALOG`: the values this machine has, each with an id, a kind
  (power, share of time, frequency, voltage, flag), the package or core it belongs to and a name.
- `SUBSCRIBE` (interval in ms, ids) -> one `VALUES` message per interval: the time on
  `CLOCK_MONOTONIC` and a number per id, or "no value". `UNSUBSCRIBE`, or closing, ends it.
- Unknown messages and wrong sizes end the connection. At most four connections.

**Slowly, and no raw counters.** The kernel closed the energy counters because reading them fast
leaks what other programs compute (PLATYPUS). The helper therefore samples on its own timer, at
the interval asked for but never under 100 ms, and hands out the average over the interval:
power rounded to 0.01 W, shares to 0.1 %, frequencies to 1 MHz, voltages to 1 mV. A client that
asks more often gets the same message again; no client chooses the moment of a sample or sees a
counter. This lowers what can be learned from the values by orders of magnitude; it is not a
proof that nothing can.

**Registers** (stage 2): a table in the program, by vendor, family and model, of the registers it
may read and what it returns from each (bits 47:32 of 0x198 as volts, not the register). The
device is opened read-only; the program has no code path that writes a register and its system
call filter refuses one. Under Secure Boot's lockdown the kernel refuses writes to registers and
not reads (`msr_read` has no lockdown check); to be verified on such a machine.

**The service's side** (`CapFrameX.Service.Linux.Telemetry/Helper`): `ILinuxTelemetryHelper`
(catalogue, subscribe, latest values; a fake for tests) and `HelperClient` over the socket,
connected with the first read of a sensor that needs it and closed when no such sensor has been
read for the grace period. What uses it:
- `RaplReader`: the power sensors keep their names and ids; the values come from the powercap
  files where the service may read them (root, an opt-in permission) and from the helper
  otherwise. Without either the reader says "CPU package power needs the telemetry helper
  (capframex-telemetry-helper), which is not installed", or what the connection said.
- `IntelGpuDriver`: with the helper, "GPU Core", "GPU Computing" and "GPU Media Engine" come from
  the PMU's engine times - every user's processes, no walk through `/proc` - and the integrated
  GPU has "GPU Power" (the graphics domain, as the Windows reader for integrated graphics takes
  it from the processor's PP1 counter). Without the helper the DRM clients' times stay the source.
- stage 2: the processor's "CPU Core" voltage, each core's VID, "Bus Speed", "Uncore Ring Clock"
  and the limit reasons, named and indexed as `IntelCpu` and `IntelPerfLimitReasons` of the
  Windows source name them. A register read wakes its core, so these are read at most once a
  second however often they are asked.
- `ITelemetrySource.LowLevelAvailability` says whether the helper answers, and which stage.

**Done when**, on the test laptop:
- without the helper everything is as today, with the reasons above;
- with stage 1: CPU package power within 1 % of the counters read by root over the same time;
  the integrated GPU's power present; the Intel GPU's load within 2 points of the DRM clients'
  reading under the cube capped and uncapped, and counting a second user's process;
- no helper process while no privileged sensor is leased, and none 15 s after the last one was;
  another user cannot connect; a subscription at 10 ms is answered at 100 ms;
- with stage 2: core voltage, ring clock and limit reasons equal what the registers and the
  kernel's file say when read by root at the same time; `strace` of the helper shows no write
  to a device;
- the helper's own processor time and the service's with it, armed and capturing, as measured
  for the sensor log (section 4);
- the NVIDIA card's sleep is untouched by the helper.

**Stage 1 as built (2026-12-17).** `native/helper` (C11, libc alone, 124 KB), the protocol in
`native/protocol/capframex_helper_protocol.h` with `tests/helper-protocol-layout.txt`, the units
and `install-helper.sh` / `uninstall-helper.sh` in `native/packaging`, `tools/cfx-helper.py` (a
client as the service is one), and on the service's side `Telemetry/Helper` (`ILinuxTelemetryHelper`,
`HelperClient`, `HelperProtocol`, `PerfEventSources`), `RaplReader` with the helper as its second
source and `IntelGpuDriver` with the PMU's loads (`HelperEngineLoads`) and "GPU Power". Where it
differs from the text above:
- **Units on systemd 255.** `SocketUser=%i` takes the numeric id: the socket is the user's, 0600
  (the group is the user's own, which 0600 leaves without rights). `perf_event_open` is in no
  group a service gets but `@debug`, so the filter names it: `SystemCallFilter=@system-service
  perf_event_open` and `~@privileged @resources pwrite64 pwritev pwritev2 ioctl`. `PrivateUsers=`
  has to stay off: in a user namespace the capability would not count where perf checks it. The
  helper runs as a dynamic user (`User=capframex-helper`, uid 63769 here) with `CapEff`
  0x4000000000 - `CAP_PERFMON` alone - `NoNewPrivs` 1 and seccomp mode 2.
- **No write to a device, by argument.** A unit's filter cannot tell an open for reading from one
  for writing, so the helper installs a seccomp filter of its own before it serves anyone:
  `open`/`openat` pass only without `O_WRONLY`, `O_RDWR`, `O_CREAT`, `O_TRUNC`; `openat2`, `creat`,
  `pwrite*`, `ioctl`, `truncate`, `mknod*`, `open_by_handle_at` fail with `EPERM` (`helper/filter.c`).
- **Protocol.** The hello is answered with the catalogue in parts of at most 64 values; its header
  carries the version, whether it was accepted and what the helper reads (`access`: perf 1,
  registers 2). A reading is an integer in its kind's unit (0.01 W, 0.1 %, MHz, mV, 0/1) with a
  status (ok, pending, unavailable); a values message also carries its sequence number and the
  interval it covers. The first message of a subscription is all pending: a value is the average
  between two grid points, never from a moment a client chose. `energy-ram` is offered too
  (servers); `energy-psys` once, with the first package. Duplicate ids, an id beyond the
  catalogue or a subscription before the hello end the connection.
- **xe** is written from the kernel's documentation (engine ticks with the GT, class and instance
  as format terms; `gt-c6-residency` in ms) and offered for GT 0 and the first engine of each
  class; it ran on no machine.
- **The service's side.** Discovery reads only sysfs - the `power` PMU's events, the GPU PMUs'
  `-busy` events - and whether the socket exists; it never connects, nor does
  `LowLevelAvailability`. A read connects (systemd starts the helper; the read waits up to 2 s for
  the catalogue), subscribes the values asked for, and takes the mean of what arrived since the
  previous read, weighted by the time each message covers. The subscription's interval follows the
  time between reads (100 to 2000 ms); a value not read for the grace period - 1 s or twice the
  time between reads - leaves the subscription, and the connection closes when none is read. A
  failure (not installed, refused, no catalogue in 2 s, nonsense) is not retried for 10 s; a
  helper that closed the connection is asked again at once, the second time within 10 s counts as
  a failure. The powers keep their names and ids from either source; powercap wins where the
  service may read it. The Intel GPU's loads come from the PMU while the helper answers or was not
  asked yet, from the DRM clients where it is not installed or stopped answering. "GPU Power" of
  the integrated GPU (index 0) is `energy-gpu`, the counter that is also "CPU Graphics".
- **`LowLevelAvailability`** is available while the powers come from powercap, or from a helper
  that answers or was not asked yet, and otherwise the reason: "CPU package power needs the
  telemetry helper (capframex-telemetry-helper), which is not installed: the kernel lets only root
  read ..." or "..., which did not answer: <what the connection said>". The stage is in the
  catalogue's `access` (`ILinuxTelemetryHelper.Access`), the description ends in ", telemetry
  helper"; neither is in the capability yet, whose availability has no text for "available".

**Stage 1 measured on the test laptop (2026-12-17)**, item by item:

| Done when | Result |
|---|---|
| without the helper as today | socket unit stopped: no "CPU Package" power, the reason above in `telemetry.lowlevel` and the reader's status, the GPU's loads from the DRM clients |
| package power within 1 % of root's counters | over the same 33 s at 1 s intervals, root reading powercap at every message: idle 4.023 / 4.023 W (+0.01 %), four processors busy 30.014 / 30.014 W; cores 22.066 / 22.065 W, platform 51.263 / 51.264 W |
| the integrated GPU's power | 4.68 W under the cube uncapped (the same as "CPU Graphics"), 0.30 W with vsync |
| the GPU's load within 2 points of the DRM clients | uncapped: 99.94 % against 98.94 % (1.0 point). **With vsync not met:** 9.72 % against 5.01 % (helper and raw PMU over the same 8 s: 9.30 / 9.31 %). The DRM clients of every user, read by root, give the same 5.09 % as the user's: no other process renders. The PMU counts the time the engine is busy, the clients the time their contexts run; at 60 FPS the first is about twice the second. Which one Windows' GPU load corresponds to was not settled; the helper's is kept |
| counting a second user's process | a cube of root's alone (Intel ICD only): the user's DRM clients 1.51 %, every user's 98.52 %, the helper 99.76 % |
| no helper without a lease | none after the service's start, the sensor view's discovery or while a capture was armed; it started 0.04 s after a capture's start request, 0.09 s after a lease |
| none 15 s after the last lease | **15.9 s after the lease was released.** The sensor hub reads on for 5 s after the release (the registry's grace), the service closes 1 s after the last read, the helper leaves 10 s after: about 11 s after the last read, never 15 s after the release with these three numbers |
| another user cannot connect | `sudo -u nobody`: `connect` fails with `EACCES` |
| 10 ms answered at 100 ms | 12 messages in 1.05 s, the first pending, then 100.0 ms apart, on grid points |
| processor time | the helper 6.4 to 8.7 ms of processor time in 28 to 32 s of life, 0.022 to 0.027 % of one processor; the service (warm, cube at 60 FPS on the Intel GPU, 10 s windows) armed 1.1 to 1.5 %, capturing with sensors 2.2 % (3.5 % in the first round), without 1.1 to 1.3 % - as before the helper (section 4) |
| a capture's record has "CPU Package" power | 12 s capture: "CPU Package" power in 46 of 48 reads (the first two wait for the helper's first average), mean 12.7 W (6.8 to 21.5); "GPU Core" load from the PMU 10.5 % |
| the NVIDIA card's sleep | the helper reading all eleven values every 250 ms for 30 s: the card suspended in all 140 samples; a capture's helper never touched it (it opens nothing outside `power`, `i915*` and `xe_*`) |

Also measured: the helper killed under reads four times a second cost the service two reads;
the next connection started a new one. Stopped by nobody, a helper leaves 10.0 s after its last
client (journal). Every rule of the helper (18) and of the service's side (22) was changed once
and a test failed each time.

**Stage 2 as built (2026-12-17).** The same program with `--lowlevel` (`helper/registers.c`), the
units `capframex-telemetry-helper-lowlevel@.socket` / `.service` (socket `lowlevel.sock` beside
the other; `CAP_SYS_RAWIO` and `CAP_DAC_READ_SEARCH` as ambient and bounding set,
`DeviceAllow=char-cpu/msr r`, `DevicePolicy=closed`, otherwise the hardening of stage 1 without
`PrivateDevices`), `install-helper.sh --lowlevel` (also `/etc/modules-load.d/capframex-msr.conf`),
and `IntelRegisterReader` with a second `HelperClient` on the service's side. Where it differs:
- **The table** is by vendor, family and model from CPUID (the unit hides `/proc/cpuinfo`):
  Intel family 6 and 18. Per package, read on its first CPU: `core-voltage` (0x198 bits 47:32 /
  8192), `bus-clock` (the time stamp counter's rate over the sample, `rdtsc`, divided by 0xCE bits
  15:8 - what the Windows reader computes from its measured TSC frequency), `uncore-clock`
  (`intel_uncore_frequency/package_NN_die_00/current_freq_khz`) and the eleven `limit-*` status
  bits of 0x64F on the models `IntelPerfLimitReasons.IsSupported` lists; per core, read on its
  first thread, `core-vid`. A VID of 0 reads unavailable; the Windows reader's fallback to the low
  bits of 0x198 was not taken. AMD has no entries (stage 3).
- **Once a second.** Register values carry 1000 ms in the catalogue and the helper grants a
  subscription the longest interval of its values, so a client asking every 250 ms is answered
  every second; within a sample a register several values decode is read once. Register values
  are what the register says at the sample (a flag: whether the reason held then), not averages;
  the bus clock is pending in the first message.
- **Ids.** "CPU Core" voltage 0 and the cores' VIDs under the cores' names (voltage 1 to n) and the
  limit reasons (factor 0 to 10) carry the Windows indices. The clocks cannot: this source's "CPU
  Max" clock is clock 0, where Windows has "Bus Speed". "Bus Speed" is clock n + 1 (Windows' "CPU
  Max"), "Uncore Ring Clock" n + 2 (Windows' index without effective clocks); all with
  `MinInterval` 1 s. The reader's status `cpu.registers` says whether the low-level helper is
  installed and answers; the description ends in ", telemetry helper with registers".

**Stage 2 measured on the test laptop (2026-12-17).** The process: uid 63769, `CapEff`
0x20004 (`CAP_SYS_RAWIO`, `CAP_DAC_READ_SEARCH`), `NoNewPrivs` 1, seccomp 2; 26 values (12 cores:
4 P with two threads, 8 E). Root read the registers and the file 3 ms before each of the
helper's samples and again right after its message (`cfx-helper-regs-bracket.py`):

| Value | Result |
|---|---|
| limit reasons | equal to root's reading in all 2310 (11 x 210 samples: idle, 4 and 16 busy threads); every status bit read 0 under every load tried (1, 2, 6, 16 threads, 120 s at 16), so a set bit was decoded only in the tests; the log bits showed thermal and max turbo had been set since boot |
| ring clock | 180 of 180 equal under load; idle 20 of 30 equal, 3 between root's two reads, 7 up to 100 MHz outside them (it moves between 800 and 3400 MHz) |
| core voltage and VIDs | **not equal in the strict sense, and cannot be:** a VID moves within the milliseconds between two reads, and reading it is an interrupt that wakes its core. Under load (4 and 16 busy threads) the helper's value equalled one of root's two reads or lay between them in 50 to 78 % of the samples and was at most 11 mV outside them, where root's own two reads differed by 2.9 to 9.9 mV on average and up to 31 mV; idle 49 % with up to 39 mV outside, against root's 17 to 23 mV on average and 59 mV at most |
| bus clock | 100 MHz: TSC 2803.2 MHz (the kernel's) over ratio 28 |
| no write to a device | `strace -f -y` while all 26 values were read: every open `O_RDONLY` (25 msr devices, the ring clock's file once a second), written only `sendmsg` to the client's socket and one `write` to the journal; no `pwrite`, no `ioctl`. Per second one read each of 0x64F and 0xCE on cpu0 and one of 0x198 per core |
| through the service | the probe lists the 26 sensors with `MinInterval` 1 s and reads them (CPU Core 0.70 to 1.01 V, bus 100 MHz, ring 800 to 3400 MHz over 30 s) |
| cost | the low-level helper 10.1 ms of processor time in 25 s, 0.04 % of one processor |
| the NVIDIA card | suspended in all 140 samples while the registers were read |

Each rule of the table and of the reader (7 and 9) was changed once and a test failed each time.

**Stage 1 on the first AMD machine (2026-12-20).** The second test PC, `linuxpc-2`: Ryzen 7
9800X3D (family 26, model 68, 8 cores with 2 threads), RX 9070 XT, CachyOS, kernel
7.3.9-2-cachyos, systemd 262, `perf_event_paranoid` 2, no lockdown. What the kernel offers for
the processor's power: the powercap zones `intel-rapl:0` (`package-0`) and `intel-rapl:0:0`
(`core`), `energy_uj` `0400 root`, range 65,532,610,987 uJ; perf's `power` PMU (cpumask 0) with
`energy-pkg` alone; beside it a `power_core` PMU (cpumask 0-7, the first thread of each core) with
`energy-core`, AMD's per-core register (kernel 6.14). No power in hwmon (`k10temp` has Tctl and
Tccd1, the board's `asusec` none), no `zenpower`, no `ryzen_smu`, the `msr` module not loaded.
The helper ran as its units run it, from a test folder: `systemd-run` with exactly the `[Socket]`
and `[Service]` lines of the packaging's `.in` files as transient units, the program copied to
`/run` because `ProtectHome=yes` hides `/home`; nothing was installed, and everything was removed
afterwards. Its process: a dynamic user (uid 63769), `CapEff` 0x4000000000, `NoNewPrivs` 1,
seccomp 2, a catalogue of one value, `energy-pkg` of package 0.

| Done when | Result |
|---|---|
| without the helper as today | no CPU power listed; `telemetry.lowlevel` and the reader say "CPU package power needs the telemetry helper (capframex-telemetry-helper), which is not installed: the kernel lets only root read the RAPL energy counters (/sys/class/powercap/intel-rapl:0/energy_uj), and the service runs as an ordinary user. Every other sensor works without it." - right for this processor; REDLINE's Ryzen tile shows a dash for its power, the overlay state lists `cpuPower` as unbound, a capture's record has no CPU power |
| with the helper the package power is listed | `/amdcpu/0/power/0` "CPU Package", `cpu.power`, logged by default - Windows' id and name for the same register; nothing else from the helper |
| within 1 % of root's counters | root read powercap (and the same register through perf) 2 ms before and after each of the helper's grid points, a client of its own subscribed at 1 s: idle desktop (30 s) 20.012 / 20.011 W, 16 threads busy (20 s) 99.347 / 99.342 W, one thread on core 3 39.415 / 39.415 W, one on core 1 29.747 / 29.746 W, both threads of core 3 31.982 / 31.981 W: **+0.001 to +0.005 %**; per second at most 0.01 % under load and 1.4 % idle (0.26 W, power moving within root's 4 ms). perf read 0.005 % above powercap in every run: powercap keeps the register's unit as 15.258 uJ instead of 2^-16 J = 15.2588 uJ, so the helper's value is the closer one |
| the service's reads | the probe (the telemetry source) reading every second beside it: means -0.77 to +0.17 %. Single reads differ by up to 16 %: a read just before a message repeats the last value and the next one gets two, and the first change of the read spacing after a start (250 ms default, then 1 s) starts a new grid in the helper, whose first interval is lost (by design, "another interval is another grid"). The sensor hub reads at 250 ms, so there it does not happen |
| the overlay | vkcube (Wayland, 1280x720, FIFO at 144 Hz) with REDLINE through the service, the capture layer and the overlay layer built there from OSD `b7e8dee`: the state `drawing` with no unbound key, the Ryzen tile's power 35 W idle (the service's reads of the 2.5 s before: 32.6 to 35.1 W; the kernel over the second before 33.4 W) and 111 W with 16 threads busy (111.0 W) |
| the API | `/api/sensors/history` of the sensor: 134 reads in 33 s, the first 2 empty (the helper's first average), mean +0.06 % against the kernel over the 250 ms before each; idle +0.16 % and +0.24 %, 16 threads +0.03 % and -0.03 % |
| a capture's record | 12 s capture with 4 s of 16 busy threads in it: "CPU Package" in 48 of 48 reads, mean 57.71 W against the kernel's 57.68 W over the capture (+0.05 %), the load in the reads from 4.50 to 8.25 s (it ran from 4.02 to 8.02 s); `/api/records/{id}/sensors` 30.9 / 57.7 / 112.5 W. The overlay is hidden while a capture runs (the service's setting), so the tile was not looked at then |
| no helper without a lease, gone after the last | started 0.03 s after the design's first read of the sensor, 13.3 ms of processor time in 51 s of life, left 10 s after its last client |
| the `core` zone | **not the cores' power.** The driver reads AMD's per-core register (0xC001029A) on the package's first CPU: the zone equalled `power_core` of core 1 (cpu0) to the milliwatt in every run - 0.08 W while core 3 drew 6.39 W, 4.50 W with core 1 busy, 8.28 W of the 65.9 W of all eight cores with 16 threads. It was offered as "CPU Cores" where the service may read powercap (root, a relaxed permission); since 2026-12-20 an AMD processor's core zone is not offered (`RaplReader`, the probe as root: before CPU Package and CPU Cores, after CPU Package alone) |

A first run of the overlay fell into a shader compilation of Steam (another session was starting a
game): the package drew 132 W on average without our load, and the service read it +0.02 % from the
kernel; the clean run is the one in the table.

Open on AMD: the cores' own power (Windows' "Core #1 (SMU)" and on, from the same register) through
`power_core` - with `CAP_PERFMON` alone and no register access, so it belongs to stage 1 - is not
built, and a "CPU Cores" sum of it, which the Windows source does not have for AMD, is not decided.
No instrument beside the RAPL register was at hand: no SMU table, no zenpower, no meter, and the
board's controller reports no processor power; the Windows reader reads the same register. The
register wraps at 65.5 kJ, 11 minutes at 100 W; perf extends it in the kernel and the powercap path
carries it over its range (tested in memory), but no run was long enough to see a wrap. The helper
stays a test on that PC: the owner decided on 2026-12-20 not to install it there for good
("Nein, nur Test"); `helper-up.sh` in the test folder starts it for a run. How a package installs it
is open (section 8).

### 5.2 Handed over on 2026-12-17: two tracks

| Track | Scope | Owns | Does not touch |
|---|---|---|---|
| **A - NVAPI** | section 4.1 | `Readers/Gpu/Nvidia/*`, `Readers/Gpu/NvidiaGpuDriver.cs`, their tests | the helper, `RaplReader`, `IntelGpuDriver`, `native/` |
| **B - helper** | section 5.1, stages 1 and 2 | `native/helper`, `native/protocol/capframex_helper_protocol.h`, `native/packaging/*helper*`, `Telemetry/Helper/*`, `RaplReader`, `IntelGpuDriver`, the processor's new sensors, their tests | `Readers/Gpu/Nvidia/*`, `NvidiaGpuDriver` |

Both add to `LinuxTelemetrySource`, `DiscoveryContext`, the test machine helper
(`LinuxMachine.cs`) and this plan; they keep those changes small and additive, each on a branch
of its own, and the joining is done afterwards. Stages 3 and 4 of the helper, `ryzen_smu`
(section 8) and everything AMD are not handed over: there is no machine to run them on.

**Joined on 2026-12-17.** Both tracks are merged into `release/2.0.0` and ran together on the
test laptop: 127 sensors, one capture with all of them, the helpers gone and the NVIDIA card
asleep afterwards (development log of that day). Open from the joining: the Intel GPU's load is
the PMU's engine time with the helper and the DRM clients' run time without it, which differ.

## 6. Hotkeys

Global hotkeys are the weak spot of Linux desktops and need an honest capability model. The first
step, the in-layer hotkey, is built (2026-12-20, below); the portal and `XGrabKey` are not.

**Order, the owner's decision on 2026-12-20:** the in-layer hotkey first, the portal second,
`XGrabKey` last. Before, the two global ways came first and the in-layer hotkey "later", with the
overlay work. The session's window system decides what each global way can
do, and the in-layer hotkey does not depend on it: a game on a Wayland desktop is an X11 window in
most cases (the Proton game of our runs stayed one even with `PROTON_ENABLE_WAYLAND=1`, 3.3), GNOME
50 removed its X11 session, Plasma 6.7 is the last Plasma with one, and the portal is missing on
some desktops. So the one way that works in all of them comes before the two that each cover a
part.

1. **In-layer hotkey** (built). The layer reads the keys in the game's own window system. Works on
   every session type while the game has focus, which is exactly when it is needed. It cannot serve a
   hotkey while no program with the layer has the focus; a capture and the overlay need such a program
   anyway.
2. **Wayland session:** the `org.freedesktop.portal.GlobalShortcuts` portal (KDE, GNOME 48+, others
   as they adopt it); the user confirms the binding in a system dialog. It adds what the layer
   cannot: a hotkey while another window has the focus. Where the portal is missing the capability
   says so, and the UI offers the alternatives: the in-layer hotkey, or a compositor shortcut bound
   to the CLI (`capframex-ctl capture toggle`, a thin client of the API).
3. **X11 session:** `XGrabKey` through a small native shim or a managed X11 binding - reliable. Last,
   because it serves only the desktops that still start an X11 session, where the in-layer hotkey
   works too.

No evdev/`/dev/input` reading - it needs the `input` group or root and is a keylogger by design.

### 6.1 The in-layer hotkey as built (2026-12-20)

```
CaptureHotkeys -- LayerHotkeyBackend -- DaemonLayerLink --> daemon --> capture layer, in the game
 (shared code)     gesture -> keysym,     the one connection   to the layers of    X11: XInput 2 raw events
                   place on the keyboard  that has the frames  subscribed          Wayland: a keyboard object
               <------------------ a press, with its process ------ processes      on a queue of its own
```

**The five questions that were open, and the answers.**

1. **The capture layer reads the keys**, not the overlay's. It has the link to the daemon and is
   loaded whether or not an overlay is shown, the capture hotkey is its business, and it is the layer
   the public repository builds. The overlay layer connects only for what it draws.
2. **Protocol version 2 stays; the hotkeys are additions that are announced.** The client names up to
   eight hotkeys (`CFX_MSG_CLIENT_HOTKEYS`), the daemon gives them to the layers of the processes
   this client subscribed to (`CFX_MSG_LAYER_HOTKEYS`), the layer says whether it can read the keys
   and which window system that is (`CFX_MSG_LAYER_HOTKEY_STATE`, passed on as bits of
   `cfx_process_info.flags`) and reports a press (`CFX_MSG_LAYER_HOTKEY_PRESSED` ->
   `CFX_MSG_HOTKEY_PRESSED`, with the process and the time). Two clients that want the same
   combination each get it under their own number. The daemon's welcome names the feature
   (`CFX_FEATURE_HOTKEYS` in a field that was reserved), a layer has version 3 or later. Every side
   skipped unknown message types already, so a new version would have turned away pairs that can
   still measure: an older daemon, layer or service beside newer ones captures as before and has no
   hotkeys, and the service says which of them is the old one.
3. **Idle rules.** The hotkeys are given only to processes that somebody subscribed to. Before that a
   layer remembers the window of each surface and does nothing else: no connection, no thread, no
   question to anybody. Measured below.
4. **Focus.** The layer asks the X server for keys only while a window of its program has the focus,
   and takes the request back when it goes; so it never even receives what is typed elsewhere. "Its
   window" is the one it draws to, every window around it up to the window manager's frame, and any
   window in the same frame. The statement this plan made about XWayland was too short: under
   XWayland the keys arrive while *any* X11 window has the focus, so the check is needed there too,
   and COSMIC has a setting that passes keys on to X11 programs in the background
   (`xwayland_eavesdropping`; KDE documents one as well). On a
   Wayland connection the compositor sends keys to the client with the focus and to no other.
5. **gamescope** was run on the second test PC (2026-12-20, below). It gives a game an XWayland
   server of its own, and its Vulkan layer (`VK_LAYER_FROG_gamescope_wsi`) turns the game's X11
   surface into a Wayland surface on a connection of its own, which gets no keys. Where the loader
   puts the capture layer below that one, the layer sees only that surface; it then looks for the
   X11 window of its own process on `$DISPLAY` and reads the keys there (6.2).

**How the keys are read** (`native/layer`: `keys.c` when and for which window, `keys_x11.c`,
`keys_wayland.c`, `hotkeys.c` which press completes which combination):
- **Nothing is taken from the game and nothing is grabbed.** The game gets every key as before. On
  Windows `RegisterHotKey` keeps the combination from the game; here both get it, so F11 in a game
  that uses F11 itself does both - which is why the default on Linux is F10 (6.2).
- **X11:** a connection of the layer's own (`libxcb`, loaded with the first hotkey), because the
  game's is not to be used from another thread. Events and not a key state that is polled, as
  MangoHud polls it: a press between two frames, or while the game loads, is not missed but read with
  the next present. Every question is sent in one step and its answer taken in a later one, so no
  present waits for the server; the connect alone does.
- **Wayland:** keys reach only the connection whose surface has the focus, so it has to be the
  game's. The layer creates a seat and a keyboard there on an event queue of its own and reads only
  what the game's and the driver's reading left in that queue. It ends with the surface, before the
  program can close the connection.
- **The layout decides, as on Windows:** Alt+Z is the key that says Z. Digits that need shift
  (French) and the keypad are found as well; a layout without Latin letters falls back to the place
  of the key on a US keyboard. Exactly the modifiers named: Shift+F11 is not F11. AltGr is no Alt
  where the layout makes it one of its own.
- **Holding a key is one press**; presses closer than 250 ms count once, as on Windows, which also
  covers a helper process that draws into the game's window and reports the same press.
- **The service registers whether or not anything serves it** (`IHotkeyBackend.AcceptsRegistrations`),
  because the daemon and the games come and go. The capability (`hotkeys`, named "Hotkeys while the
  game has the focus") says how it stands: available, or the daemon is not running, is too old, the
  layer in the game is too old, or its window is neither X11 nor Wayland.

**Which hotkeys make sense in a game.** The service registers the first two today; the others exist
in 1.x only.

| Hotkey of 1.x | In the layer |
|---|---|
| capture (F11; F10 on Linux, 6.2) | yes, built: the press needs the game anyway |
| reset the run history (Alt+R) | yes, built: pressed between two runs, in the game |
| overlay on and off (Alt+O) | yes: what it changes is seen in the game |
| next overlay design, overlay position | yes, for the same reason |
| reset the online metrics (Alt+M) | yes: pressed at the start of a scene |
| thread affinity | no: 2.0 does not have it |

**Measured on the test laptop** (COSMIC on Wayland; UHD 770 and RTX A2000; real key presses through
a virtual keyboard):

| | Result |
|---|---|
| vkcube as X11 and as Wayland window, on both GPUs, with the service | F11 starts a capture and F11 stops it, in all four; one press each |
| The Last Caretaker through Proton (vkd3d-proton, X11, in Steam's container, at 3840x2400) | the same; Alt+R too; a hotkey changed in the settings works in the running game at once and the old one no more |
| Another window in front: X11 or Wayland without the layer | no press |
| The same with COSMIC's `xwayland_eavesdropping` on | a listener without a focus check heard the key, the layer reported nothing |
| Two programs with the layer: X11 and X11, X11 and Wayland | one press, from the one in front; the other layer read nothing |
| A plain X server without a window manager (Xwayland with a window of its own), two programs on it | one press from the program with the focus; none while a third window has it; with the focus following the pointer, the program under it |
| German layout | Alt+Z is the key at the place of Y, as X11 and as Wayland window |
| The same on the second PC (RX 9070 XT, KWin), and in gamescope in every order of the layers | 6.2 |
| A process nobody subscribed to, against the layer before | the same sockets (2), threads and system calls per frame, with hotkeys named by a client as well |
| A process with hotkeys | X11: one socket more and one read per frame; Wayland: no system call. No thread |
| One look for keys | X11 2.6 us (worst 11), Wayland 0.2 us (worst 25), at most 250 per second |
| Once, when the hotkeys arrive | X11: 0.55 ms for the connect. Wayland: 4.0 ms for the keymap, in one frame of the game |
| From the key read in the game to the daemon's client | 0.3 to 0.5 ms |
| The service | it keeps watching the processes while the capture hotkey is registered, as on Windows: 0.8 % of one processor without a game (0.4 % before), 1.8 % beside a game at 60 FPS (0.2 %) |
| Daemon stopped and started again while the game runs | the hotkeys are back with it |

Open:
- A session on a real X11 desktop with its window manager. AMD and gamescope ran on the second PC (6.2).
- Which game a capture records: with two games running the target rules of the capture decide, as for
  a press on Windows today, and not the game the key was pressed in. The message names the process,
  and `CaptureTargetResolver` has the rule of 1.x for it ("in the foreground at the capture
  request"), but nothing feeds it on either platform.
- The settings page shows the hotkeys as before and not the reason of the capability.
- X11 programs with more than two keyboard layouts: the third and fourth count by the key's place.

### 6.2 The second test PC (2026-12-20)

A third session built `23c649d2` and the overlay of `b7e8dee` unchanged on `linuxpc-2` and ran them:
CachyOS, KDE Plasma 6.8.4 with KWin on Wayland (144 Hz), gcc 16.2.1, Ryzen 7 9800X3D, RX 9070 XT
with RADV (Mesa 26.3.2), gamescope 3.17.1, The Last Caretaker through Proton. What passed there:
both trees build with gcc 16, the native tests, both layers as 32-bit libraries in a 32-bit
program, capture and every hotkey case on X11 and Wayland under KWin, the overlay on both and beside
MangoHud, and the Proton game with capture, hotkeys and overlay. KWin passes F11 on to X11 programs
in the background by default; the layer reported nothing. Four findings, and what became of them:

1. **No overlay when a compute-only queue presents into `A2R10G10B10` (58)**, the first format RADV
   offers on a Wayland surface - the overlay's finding, in the OSD plan. Fixed.
2. **In gamescope the hotkeys depended on the order of the layers.** With the capture layer below
   gamescope's (a later data folder, where a distribution's package may end up) no press arrived,
   and the capability still said available. **Fixed:** the layer recognises a Wayland surface on
   gamescope's connection (its peer is `$GAMESCOPE_WAYLAND_DISPLAY`), looks for the windows of its
   own process on `$DISPLAY` - by the X server's X-Resource extension, which names the process that
   made a window, or by `_NET_WM_PID`, which Wine sets with the PID it has inside Steam's container -
   and reads the keys there as for any X11 window. A Wayland program inside gamescope has no such
   window and keeps the Wayland way. What stays: an X11 program whose window the X server names with
   another process and that has no `_NET_WM_PID` would get the Wayland way too, which gets no keys,
   and the capability would say available. It cannot be told from a Wayland program by whether the
   process talks to an X server: in gamescope a Wayland vkcube does as well (tried and taken back).

   | gamescope, vkcube, after the fix | Order of the layers | F11 twice |
   |---|---|---|
   | capture layer above gamescope's (user data folder, as `install-user.sh`) | capture first | two presses, a capture of 4.8 s |
   | below it (`/usr/share` first) | device_select, gamescope's, capture | the same, through the X11 window found by X-Resource (before: none) |
   | gamescope's layer off; vkcube as Wayland client (`--expose-wayland`); our layers in gamescope's own process too | | the same each |

   **Packaging (section 8):** below gamescope's layer the capture layer measures what that layer asks
   of the driver, not what the game asked: MAILBOX where the game asked for FIFO. The loader takes
   implicit layers in the order of its search, and its configuration folders come before its data
   folders: a manifest in `$XDG_CONFIG_HOME/vulkan/implicit_layer.d` put the capture layer before all
   the others (measured), and `/etc/vulkan/implicit_layer.d` is the system's one. So a package installs
   the two CapFrameX manifests there and not beside gamescope's in `/usr/share`; the user install keeps
   `~/.local/share`, which comes before `/usr/share` anyway.
3. **F11 reaches the game too, and changed a measurement.** The Last Caretaker switches between
   fullscreen and a 2560x1440 window on F11 (Unreal's default) and saves it; the first capture by
   hotkey ran in the window, at 603 instead of 480 FPS. On Windows `RegisterHotKey` keeps the key
   from the game; under Wayland it cannot be kept from it at all, under X11 only by grabbing it,
   which takes the focus events away from the game. **The owner's decision (2026-12-20): another
   default on Linux, and a note.** In the game on the RX 9070 XT each candidate was set as the
   capture hotkey and pressed: F11, Ctrl+F11, Alt+F11 and Ctrl+Shift+F11 each started the capture
   and switched the game to a window (Unreal ignores the modifiers); F10, Scroll Lock and Pause
   started it and the game did nothing (no new swap chain). Two captures with F10 pressed in their
   middle had no frame longer than 7 ms (median 1.6 ms, the game in a window then). Scroll Lock and
   Pause are missing on many notebooks, so the default on Linux is **F10**
   (`IHotkeyBackend.DefaultCaptureGesture`, which `SettingsStore` takes for a fresh installation and
   for a settings file without the hotkey; a chosen hotkey stays). The capability
   `hotkeys.reachTheGame` says that the game gets the key too, and the settings page shows its text
   at the hotkey (the capture view as the field's tool tip). Windows keeps F11 and lists no such
   capability. Not known: which other games use F10; a game that does would do so on every press.
4. **The process list named FIFO for vkd3d-proton at 480 FPS.** vkd3d creates its swap chains with
   FIFO and chooses the mode with every present (`VkSwapchainPresentModeInfoKHR`, swapchain
   maintenance), which the layer did not read. **Fixed:** the layer takes the mode of each present
   and tells the daemon of a change at most four times a second. `modes-live` (FIFO, MAILBOX,
   IMMEDIATE in turn on one swap chain) on the RX 9070 XT: before, the daemon announced FIFO
   throughout; after, every change within 0.4 s. In the game (the owner's yes, 2026-12-20): the
   process list reads IMMEDIATE at 484 FPS (FIFO before); the layer logged `swap chain 1 presents in
   mode 0 now` right after the creation with mode 2.

Smaller things: the gcc 16 warning in `daemon/process_info.c` is gone; the overlay's link test
expects the pointer size of its build, so it passes in 32 bit. Left as they are: three gcc 16
warnings in the shared `hook_free_pacing_test`, `core_text`'s exact comparison under x87, the
helper's system call filter, which has no i386 table, and CTest's 60 layer tests, which need a
software driver (lavapipe) the PC does not have. One overlay picture after a scene change showed
117 FPS beside a frame time of 1.6 ms (the menu's); the next ones agreed. And for the plan: an X11
window inside gamescope gets a display time for every frame (3.3).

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

State 2026-12-20: the hotkeys keep to it (6.1). Only a process somebody subscribed to opens a
connection to the X server or creates a keyboard object, and both go with the subscription. What
changed is the service: a registered capture hotkey is a consumer and keeps the process list watched
while the service runs, as on Windows, so every game with the layer sends its frames then.

## 8. Packaging

- State 2026-12-16: `native/` has a CMake build with an install step - the manifest names the
  library by its file name alone, so one manifest serves both bitnesses - and
  `packaging/install-user.sh`, which installs layer and daemon below `~/.local` with an absolute
  `library_path` and enables the daemon as the systemd user service `capframex-daemon`. Steam's
  container picked the user-level layer up. No package exists; the 32-bit layer builds and is
  installed by nothing. Since 2026-12-18 both ways install the overlay layer too, where
  `CFX_OVERLAY_LAYER_DIR` names its build, through one manifest for both layers (OSD plan 5.2).
- The service needs `libcfx_osd_core.so` beside it for previews of overlay designs (OSD plan, section 6): its
  project takes it from the build of the OSD checkout, or from the folder `CfxOsdPreviewDir` names,
  with its `THIRD-PARTY-NOTICES.txt`. A package built without it has a service without previews.
- Native: the OSD layer built from the `CapFrameX.OSD` checkout (`CapFrameX.OSD.Linux/native`) or
  staged from the prebuilt folder, beside the capture layer of `CapFrameX.Service.Linux/native/layer`; manifest installed to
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
- Power measurement devices (4.2): a package installs `70-capframex-pmd.rules` into `/usr/lib/udev/rules.d` (CMake component `pmd`). The notice of benchlab-pycore lies beside the
  service as `CapFrameX.Service.Pmd.THIRD-PARTY-NOTICES.txt` and has to stay with it.
- Helper (5.1): the stage 1 units come with CapFrameX's package - a system unit without root
  and without a polkit rule; the low-level unit is a separate package the user chooses
  (`capframex-telemetry-helper-lowlevel`), because it reads registers.
- **`ryzen_smu` is installed with CapFrameX where it is missing** (the owner's decision,
  2026-12-17). AMD's SMU table - PPT, TDC, EDC, power per core, the SoC rails, about 45 readings
  of the Windows source - has no interface in the kernel, only this out-of-tree module
  (`/sys/kernel/ryzen_smu_drv/pm_table`). What that takes, as far as looked up; none of it is
  built or was run, and there is no AMD machine with Linux at hand:
  - No distribution carries the module in its own repositories (AUR `ryzen_smu-dkms-git`, Fedora
    COPRs, an openSUSE home project, a Gentoo ebuild; nothing found for Debian and Ubuntu). The
    CapFrameX packages therefore bring a DKMS package of their own, which needs the kernel headers
    and a compiler on the machine and is rebuilt with every kernel update.
  - The original (leogx9r) is abandoned. RyzenAdj names amkillam's fork as the active one, ZenSMU
    uses another (brauliobo). Which is shipped, its licence and the processors it knows have to be
    settled first; a table version it does not know leaves the readings out.
  - With Secure Boot a DKMS module is signed with a machine owner key that the user enrols at the
    next boot (MokManager, a password set at installation). Until then the module does not load;
    this cannot be done without the user.
  - Image-based systems (SteamOS, Bazzite, Fedora Atomic) take no DKMS package: there the module
    is used where the image has it.
  - A module the user installed is left alone - "where it is missing". Its files are expected to
    be root's, so the table is read through the helper.
- **Flatpak Steam**: the game runs in Steam's sandbox; an implicit layer on the host is invisible
  there and the socket path is not shared. Needs a Vulkan-layer Flatpak extension
  (`org.freedesktop.Platform.VulkanLayer.*`, as MangoHud ships) plus a filesystem override for the
  socket directory. Planned after the first release; documented as a known limitation until then.
- **Where the manifests go** (2026-12-20, 6.2): a package installs them to `/etc/vulkan/implicit_layer.d`, which
  the loader searches before `/usr/share/vulkan/implicit_layer.d`, so the capture layer comes before gamescope's,
  MangoHud's and the others and measures what the game presents. The hotkeys work in either order since 6.2.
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
| **L2** | Telemetry per accepted validation report; optional helper; NVAPI beside NVML (4.1) | sensors + well-known metrics live in UI and in records; unavailable metrics carry reasons; an NVIDIA card shows its hot spot and voltage and still goes to sleep when idle |
| **L3** | Protocol hardening and idle-cost rules for the layer (done 2026-12-16 with protocol 2, section 3); whether the service takes the daemon's place is open (3.1) | layer idle cost verified (section 7); reconnect after a daemon and a service restart |
| **L4** | Frame-metric gap work (3.3 #1-#4), hotkeys in the order of section 6 (the in-layer hotkey first, **built 2026-12-20**, 6.1; then the portal; `XGrabKey` last), `capframex-ctl` | capability matrix documented per GPU vendor/driver |
| **L5** | `Linux.Overlay`: profile + metrics feed to the OSD layer (OSD plan X3-X6). **Begun 2026-12-18**: the shipped designs of 1.9 with live values, in vkcube and a Proton title (OSD plan 4.3); profiles and the five presets are open. The in-layer hotkey is in L4 | the five presets of the overlay plan render in a native and a Proton title |
| **L6** | Packaging (section 8), Flatpak extension | install/upgrade/remove on the distro matrix of the UI plan |

L0 and L1 do not depend on the telemetry validation; the validation runs in parallel from day one.

## 10. Risks

| Risk | Mitigation |
|---|---|
| `VK_EXT_present_timing` coverage too thin -> no display-side metrics on most systems | measure coverage in L1 on the test matrix; UI shows CPU-side frametime with a clear label; do not block the release on it |
| Implicit layer in every Vulkan process causes crashes/anti-cheat issues attributed to CapFrameX | idle-cost and passivity rules (section 7); disable env var documented; layer version handshake. An ignore list inside the layer was planned and not built: an unsubscribed process costs two clock readings per present |
| Proton container / Flatpak cannot reach the socket | socket under `$HOME` (already), Flatpak extension in L6, clear diagnostics in the UI ("layer loaded but cannot reach service") via a layer-written breadcrumb file |
| Hotkeys unusable on some Wayland compositors | the in-layer hotkey, built, which needs nothing from the compositor (6.1); then portal + CLI; capability reasons |
| A game or its anti-cheat objects to the layer reading keys | nothing is hooked or grabbed: an X11 connection of its own, or a second keyboard object on Wayland, only while hotkeys are registered; `DISABLE_CAPFRAMEX_LAYER=1` keeps the layer out. No game with anti-cheat was run |
| NVIDIA users get less telemetry than on Windows | NVML covers load/clock/power/temp/VRAM/throttle reasons; NVAPI adds hot spot, voltage, the voltage limit, the bus load and fan speeds (4.1); board sensors via hwmon as for everyone. The per-module memory temperatures stay Windows-only |
| NVAPI's undocumented interfaces change with a driver, or its polling keeps a notebook's card awake | each interface is probed at discovery and only costs its own sensor; NVAPI is asked only while the card works (4.1); NVML alone remains a complete reader |
