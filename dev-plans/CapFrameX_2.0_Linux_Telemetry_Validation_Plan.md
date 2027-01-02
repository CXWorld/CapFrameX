# CapFrameX 2.0 Linux Telemetry - Validation Plan

Last updated: 2026-12-17

> **Question:** the Linux service needs a telemetry source (CPU/GPU load, clocks, temperatures,
> power, memory, fans, throttling). Is the **Linux kernel** suitable as that source?
>
> **Short answer: yes - as the primary source, not as the only one.** The kernel's stable
> user-space interfaces cover CPU, memory, AMD and Intel GPUs and mainboard sensors without any
> extra driver of our own, without root for most values, and at negligible cost. Three gaps are
> structural and need a second mechanism each:
> 1. **NVIDIA proprietary driver** - exposes practically no telemetry through the kernel
>    (no hwmon, no DRM sysfs metrics). **NVML** (`libnvidia-ml.so.1`, user space, no root) is mandatory.
> 2. **CPU package power** - `powercap`/RAPL `energy_uj` has been readable by root only since the
>    PLATYPUS fix (CVE-2020-8694, kernel 5.10 and stable backports). Needs a narrow privileged helper
>    or an explicit opt-in permission change.
> 3. **Mainboard sensors** (fans, voltages, VRM/chipset temperatures) - depend on Super-I/O/EC
>    drivers being present (`nct6775`, `it87`, `asus-ec-sensors`, ...; newer chips often
>    out-of-tree) and come as unlabelled channels (`in0`, `fan2`).
>
> Nothing comparable to PawnIO is needed for the baseline: where Windows needs a signed kernel
> driver to read MSRs/SMU/Super-I/O, Linux already ships those drivers and publishes the results as
> files. This plan turns that assessment into measured facts before `Linux.Telemetry` is written.

## 1. Candidate sources

### 1.1 Kernel interfaces (primary)
| Interface | Delivers | Access | Notes to validate |
|---|---|---|---|
| **hwmon** `/sys/class/hwmon/hwmon*/` | temperatures, fans, voltages, power, energy; per driver: `k10temp`/`zenpower` (AMD CPU Tctl/Tccd), `coretemp` (Intel per-core), `amdgpu`, `i915`/`xe`, `nvme`, `spd5118`/`jc42` (DIMM temperature), Super-I/O, `asus-ec-sensors`, `asus_wmi_sensors`, `dell-smm-hwmon`, ... | world-readable | `hwmonN` numbering changes across boots - identify by `name` + device path; labels via `*_label` where the driver provides them |
| **cpufreq** `/sys/devices/system/cpu/cpu*/cpufreq/scaling_cur_freq` | per-core frequency | world-readable | on `amd-pstate`/`intel_pstate` this is the *requested/estimated* frequency; effective clock needs APERF/MPERF (MSR) - compare against `turbostat` |
| **`/proc/stat`**, `/proc/meminfo`, `/proc/pressure/*` | per-core load, memory, PSI stall info | world-readable | trivial, exact |
| CPU topology `/sys/devices/system/cpu/cpu*/topology/`, `cache/` | cores, SMT siblings, P/E-core type (`cpu_capacity`, `/sys/devices/cpu_core`, `cpu_atom`), CCD mapping via L3 sharing | world-readable | needed for the per-core overlay module grouping |
| **powercap / RAPL** `/sys/class/powercap/intel-rapl:*/energy_uj` | CPU package/core/uncore/DRAM energy -> power; works on Intel and on AMD Zen (same driver) | **root only** | see T5 |
| **amdgpu sysfs** `/sys/class/drm/card*/device/` | `gpu_busy_percent`, `mem_busy_percent`, `mem_info_vram_used/total`, `mem_info_gtt_*`, `pp_dpm_sclk/mclk`, `current_link_speed/width`, hwmon `power1_average`/`power1_input` (PPT), `temp1..3` (edge/junction/mem), `fan1_input`, `freq1_input`; binary **`gpu_metrics`** (one read = consistent snapshot incl. throttle status, per-rail power on some ASICs, average vs. current activity) | world-readable | `gpu_metrics` layout is versioned (v1.x dGPU, v2.x/v3.x APU) - parser per version; read cost and side effects (T3) |
| **Intel xe / i915** | hwmon `power1_*`/`energy1_input`, `temp*`, `fan*` (Arc); frequency files under `gt/gt*/` (`rps_act_freq_mhz` / xe `freq0/act_freq`); engine busyness only via fdinfo or PMU | mostly world-readable; PMU needs `perf_event_paranoid` <= 0 or `CAP_PERFMON` | xe vs. i915 differences; Arc Battlemage on xe |
| **DRM fdinfo** `/proc/<pid>/fdinfo/<fd>` (`drm-engine-*`, `drm-cycles-*`, `drm-memory-*`, `drm-total-*`) | **per-process** GPU engine time and memory - amdgpu, i915, xe, msm, panfrost, (nouveau/NVK partially) | same uid as the target process | the closest Linux equivalent to PresentMon's per-process GPU busy; key for frame-metric gap #2 (Linux plan 3.3) |
| **MSR** `/dev/cpu/*/msr` | anything the CPU has (effective clock, per-core power on AMD, throttle reasons, voltage/VID) | root + `msr` module; **blocked by kernel lockdown** (Secure Boot on many distros) | only if a must-have metric has no other source |
| DMI `/sys/class/dmi/id/*`, `/proc/cpuinfo`, PCI IDs | system info strings | world-readable (serials excluded) | for `ISystemInfoProvider` |
| Tracepoints / eBPF (`drm`, `gpu_scheduler`, `dma_fence`, `power:cpu_frequency`) | event-level GPU scheduling, frequency changes | root / `CAP_BPF` + `CAP_PERFMON` | research only - not for 2.0 |

### 1.2 Vendor user-space libraries (complementary)
| Library | Role |
|---|---|
| **NVML** (`libnvidia-ml.so.1`) | the NVIDIA source: utilisation, clocks, temperature, power, VRAM, fan, PCIe, **throttle reasons**, per-process utilisation/memory. Ships with the driver; load with `dlopen`, never link. |
| **NVAPI** (`libnvidia-api.so.1`) | beside NVML, for what NVML lacks: hot spot, core voltage, voltage limit, bus load, fan RPM. Ships with the driver too, same entry point as on Windows; found and measured on the first machine (6a), planned in the Linux service plan 4.1. Its polling keeps a suspended card awake, NVML's does not. |
| Vulkan (`VK_EXT_memory_budget`, device properties) | vendor-neutral VRAM budget/usage fallback and GPU identification (the salvaged `VulkanGpuEnumerator`) |
| `libsensors` (lm-sensors) | not needed - it is a wrapper over hwmon. Its per-board **label configuration database** is worth evaluating as input for naming Super-I/O channels (licence check: LGPL library, configs are separate files) |

### 1.3 Rejected as sources
- **LibreHardwareMonitor on Linux**: its Linux support is rudimentary and its model (ring-0 port/MSR
  access) needs root for everything the kernel already exports unprivileged.
- **Parsing CLI tools** (`sensors`, `nvidia-smi`, `radeontop`, `intel_gpu_top`): process spawn per
  sample, unstable text formats. They are *reference instruments* for this validation, not sources.
- **Own kernel module**: out-of-tree module = DKMS, Secure Boot signing, distro matrix. The reason
  PawnIO exists on Windows does not exist here.

## 2. What has to be proven

| # | Question | Pass criterion |
|---|---|---|
| T1 | **Coverage**: for each well-known metric (architecture plan 3.2), which source delivers it on which hardware/driver/kernel? | coverage matrix filled for the hardware matrix (section 4); every gap has a named fallback or is accepted as "unavailable + reason" |
| T2 | **Correctness**: do values match reference instruments? | load/clock/temp/VRAM within tolerance of `turbostat`, `nvidia-smi`, `amdgpu_top`, `intel_gpu_top`, MangoHud on the same run; CPU/GPU power within 5 % of the reference (and against a PMD/Benchlab measurement on the Windows side of the same dual-boot machine where available) |
| T3 | **Cost and perturbation**: what does sampling cost, and does it disturb the game? | read latency p50/p99 per source over 10k reads; service CPU < 0.5 % of one core at 4 Hz full set; **no measurable frametime impact**: A/B capture with the CapFrameX layer itself (polling off / 1 Hz / 4 Hz / 10 Hz) - 1 % low and stutter count unchanged within run-to-run noise. Specifically check `amdgpu` `gpu_metrics`/`pp_dpm_*`/power reads (SMU round trip) and NVML power queries, which are known suspects for periodic hitches at high poll rates |
| T4 | **Update rate**: how often do values really change? | measured refresh interval per source -> minimum sensible poll interval per reader (no point polling a 1 Hz sensor at 10 Hz) |
| T5 | **Privileged metrics**: which must-have metrics need root, and how do we get them safely? | decision between: (a) socket-activated root helper with a file allowlist + polkit (Linux plan section 5) - **expected outcome**; (b) packaged udev/tmpfiles rule making `energy_uj` group-readable - simpler, but re-opens the PLATYPUS side channel for that group, must be an explicit user opt-in; (c) do without. Also: is anything beyond RAPL needed (effective clock via MSR, AMD per-core power)? If `scaling_cur_freq` is within tolerance of `turbostat` Bzy_MHz under gaming load, MSR access is dropped entirely |
| T6 | **Per-process GPU time** via fdinfo (and NVML on NVIDIA): is it precise and timely enough to derive a per-frame or per-interval "GPU busy" comparable to PresentMon's? | delta of `drm-engine-gfx` over a capture vs. GPU-bound/CPU-bound reference scenes behaves like PresentMon GPUBusy on the same machine under Windows (qualitatively: ~100 % of frametime when GPU-bound, clearly lower when CPU-bound); sampling cost acceptable; works for Proton titles (the game's DRM fd lives in the wine/Proton process tree - find the right pid) |
| T7 | **Identity and stability**: stable sensor ids across reboots, suspend/resume, GPU hot-unplug, driver reload, multi-GPU (iGPU + dGPU), which GPU renders the captured game | ids based on PCI address/hwmon device path + name; GPU of the captured process resolved from the layer's `VkPhysicalDeviceProperties`/PCI bus info |
| T8 | **Throttling signals** for the overlay's throttle module | amdgpu `gpu_metrics.throttle_status`, NVML `ClocksThrottleReasons`, Intel `thermal_throttle` counters in `/sys/devices/system/cpu/cpu*/thermal_throttle/`, AMD CPU: PROCHOT only via MSR -> likely unavailable; documented per vendor |
| T9 | **Environments**: containers and immutable systems | service runs on the host, so sysfs is fully visible; verify SteamOS/gamescope session, Bazzite, and that nothing is needed from inside the Proton/Flatpak sandbox |

## 3. Method

### 3.1 Probe tool - `cfx-telemetry-probe`
Small console tool, .NET `net11.0` (same runtime and file-access pattern the service will use, so
the latency numbers are representative), located at `CapFrameX.Service.Linux/tools/cfx-telemetry-probe`.
- Enumerates every candidate source of 1.1/1.2, records presence, permissions, driver name and
  version, kernel version, lockdown state (`/sys/kernel/security/lockdown`), session type.
- Reads each value N times: latency histogram, observed change interval, value range.
- File access pattern under test: keep the fd open and `pread` at offset 0 vs. open/read/close per
  sample - sysfs attributes differ in whether they tolerate re-reads on an open fd.
- Optional `--with-reference`: runs `turbostat`, `nvidia-smi --query-gpu`, `amdgpu_top -J`,
  `intel_gpu_top -J` in parallel (when installed / root available) and logs them time-aligned.
- Output: one JSON report + a short Markdown summary per machine. Reports are collected in
  `dev-plans/validation/linux-telemetry/`.
- The salvaged `SysfsReader`/`VulkanGpuEnumerator` code is the starting point; the probe is also the
  seed of the `Linux.Telemetry` reader tests (its JSON reports become fixtures: a directory snapshot
  of the relevant sysfs files per machine lets readers be unit-tested on any OS, including the
  Windows CI runner).

### 3.2 Perturbation test (T3)
Fixed, repeatable Vulkan workload (a benchmark scene with a locked camera path; one native, one
Proton title), five runs per polling configuration, captured with the CapFrameX layer. Compare
1 % low average, 0.1 % low, stutter count and the frametime spectrum (a periodic spike at the poll
interval shows up as a peak). The test doubles as the first real end-to-end use of L1 capture.

### 3.3 Community data
The hardware matrix cannot be covered in-house. Publish the probe as a single-file download with a
"paste your report" issue template; reports contain no serial numbers or user names (strip DMI
serials, home paths, hostnames - verified by a test).

## 4. Matrix

| Axis | Values |
|---|---|
| CPU | AMD Zen 3 / Zen 4 / Zen 5 (incl. X3D, dual-CCD), Intel 12th-14th gen hybrid, Arrow Lake; one laptop each vendor |
| GPU | AMD RDNA2 / RDNA3 / RDNA4 (amdgpu), APU (Steam Deck or Phoenix/Strix - `gpu_metrics` v2/v3); Intel Arc Alchemist (i915) and Battlemage (xe); NVIDIA Turing-Blackwell on the proprietary driver **and** on the open kernel modules; one iGPU + dGPU system |
| Kernel | oldest supported LTS of the distro matrix, current stable |
| Distro / session | Ubuntu LTS (GNOME/Wayland), Fedora (GNOME/Wayland, Secure Boot + lockdown on), CachyOS (Arch-based, KDE Plasma/Wayland, `linux-cachyos` kernel; the KDE reference system of UI plan 6.5, in place of plain Arch), one X11 session, SteamOS or Bazzite (gamescope) |
| Board sensors | one board each with `nct6775`-family, `it87`-family (incl. a chip needing the out-of-tree driver), `asus-ec-sensors` |

## 5. Expected design outcome (to be confirmed by the results)

- Reader set as listed in the Linux service plan, section 4, in
  `CapFrameX.Service.Linux/src/CapFrameX.Service.Linux.Telemetry`, implementing `ITelemetrySource`
  from `CapFrameX.Service.Shared`; each reader self-describes availability + reason; nothing fails
  start-up. The well-known metric vocabulary it maps onto is defined in the shared contracts.
- Default install = unprivileged: everything except CPU package power (and possibly effective
  clock). Optional helper package adds those. (Decided 2026-12-17 after the first machine: a
  helper with `CAP_PERFMON` for the power counters and the Intel GPU's PMU comes with CapFrameX,
  one with raw register access is installed separately - Linux service plan 5.1.)
- Poll scheduler with per-reader minimum intervals from T4 and demand-driven activation
  (architecture plan, section 8): a reader whose metrics nobody consumes is never read.
- Sensor naming: driver labels where present, raw names otherwise. Super-I/O channels have the
  names of the Windows service since 2027-01-02, by its board tables and its code (DMI board name ->
  inputs, dividers, estimates); no mapping file of our own. The installation has the driver loaded.
- Minimum supported kernel derived from T1 (expected: 6.1 LTS or newer; older kernels lose xe,
  parts of `gpu_metrics`, fdinfo keys).

## 6. Phases

| Phase | Scope | Exit |
|---|---|---|
| **V0** | probe tool (3.1), report format, anonymisation test | runs on the three in-house machines |
| **V1** | T1, T4, T7, T9 on in-house hardware; publish probe for community reports | coverage matrix v1 |
| **V2** | T2 + T3 (needs L1 capture from the Linux service plan) | correctness and perturbation report; minimum poll intervals fixed |
| **V3** | T5, T6, T8 | helper decision; fdinfo GPU-busy decision; throttle-signal table |
| **V4** | validation report in `dev-plans/validation/linux-telemetry/REPORT.md`; update Linux service plan section 4 and the capability list | report accepted -> phase L2 of the Linux service plan starts |

V0-V1 need nothing but a Linux machine and can start immediately, in parallel with everything else.

## 6a. First machine (2026-12-17)

One of the matrix's machines has been run: a Lenovo ThinkPad P16 Gen 1 - Core i5-12600HX (4 P- and
8 E-cores), UHD 770 on `i915`, an NVIDIA RTX A2000 on NVIDIA's open kernel modules 595.104.02 with
runtime power management, Pop!_OS 24.04, kernel 7.2.15, Wayland, no lockdown,
`perf_event_paranoid` 2. Not with the probe this plan describes (3.1) but with a smaller one,
`CapFrameX.Service.Linux/tools/cfx-telemetry-probe`, which runs the telemetry source itself: its
catalogue, repeated reads with their time, the time of every sensor alone, the processor time
the reads cost. It writes text, not the JSON report, and anonymises nothing. The numbers are in
the Linux service plan, section 4, and in the development log of that day.

| # | On this machine |
|---|---|
| T1 coverage | CPU load, clocks, temperatures (coretemp); Intel GPU clock, throttle reasons and - from the clients' fdinfo - load; NVIDIA everything NVML has for this card (no fan, no hot spot, no memory temperature); memory; battery; NVMe, DIMM, EC fans, ACPI zone through hwmon. No file for: CPU package power without root, Intel GPU power (the RAPL "uncore" domain, root too), GPU memory of the Intel GPU |
| T2 correctness | within 1 % for CPU load, RAPL power (counters made readable for the run), the P-core clock, NVIDIA load, power and memory against `nvidia-smi`, Intel GPU load against the driver's counters read independently. **Open:** a busy E-core reads 3100 MHz in cpufreq and 2234 MHz from APERF/MPERF times the TSC frequency. `turbostat` and `intel_gpu_top` were not installed; the references were scripts over the same registers and files |
| T3 cost | per read: see the Linux plan. Slow sources are now read at intervals. **Not met:** the service used 1.2 to 2.0 % of one processor with a lease at 4 Hz, whatever the lease held - the tick costs, not the sensors. During a capture that logs its 12 default sensors the service used 1.9 to 2.1 % against 1.0 % without sensor logging (warm, cube at 60 FPS). **Not done:** the A/B capture for frame-time impact |
| T4 update rate | not measured as such; the intervals chosen are 1 s (CPU temperatures, battery), 2 s (board chips), 5 s (DIMMs), 10 s (NVMe), 60 s (SATA), and the Intel GPU load is taken twice a second |
| T5 privileged | RAPL `energy_uj` is `0400 root` here: CPU package power needs the helper or an opt-in permission. With the counters readable the reader's power was right. MSR access was only used for the reference. **A narrower way than root (measured later that day):** the same counters are events of perf's `power` PMU (`energy-pkg`, `energy-cores`, `energy-gpu`, `energy-psys`). `perf_event_open` on them is refused for the user (EACCES, `perf_event_paranoid` 2) and allowed for the user's process with `CAP_PERFMON` and nothing else; read as root beside powercap over the same 5 s both gave 0.800 W. So a helper for these counters needs that one capability, not root and no file allowlist. **Raw MSRs (same day):** every register the Windows CPU reader takes on Intel (0xCE, 0x198, 0x19C, 0x1A2, 0x1B1, 0xE7/0xE8, the RAPL group, 0x621, 0x64F, 0x6B1) reads through `/dev/cpu/N/msr` as root - core VID 1.024 V, ring ratio 34, the performance limit reasons. The user is refused, and so is the user with `CAP_SYS_RAWIO` alone (the device file is `0600 root`); with `CAP_SYS_RAWIO` and `CAP_DAC_READ_SEARCH` the registers read. The kernel has files of its own for the ring clock (`intel_uncore_frequency/*/current_freq_khz`, `0400 root`, 3400000 beside the register's 34), for throttle counts (`thermal_throttle/*`) and for Intel's PMT telemetry (`/sys/class/intel_pmt/telem*`); none for the core voltage, the performance limit reasons or the memory controller's clocks. The kernel's `msr_read` has no lockdown check (writes have), so reading should survive Secure Boot's lockdown; not measured, lockdown is off here. **The Intel GPU through perf (same day, `CAP_PERFMON` only):** the `i915` PMU's engine counters are refused for the user and allowed with the capability; under the cube uncapped `rcs0-busy` read 99.92 %, `actual-frequency` 1349.5 MHz, RC6 residency 0.02 % (desktop only: 0.30 %, 99.54 % in RC6), and RAPL's graphics domain (`energy-gpu`) 4.49 W (0.009 W idle) beside 19.7 W for the package. That is the integrated GPU's power, which the source has no reading for, and a load that covers every user's processes without looking through `/proc` |
| T6 per-process GPU time | not started; the fdinfo reading it needs exists now (for the card's load) |
| T7 identity | ids from PCI addresses and device paths held; an iGPU and a dGPU are two devices, the card listed first. Reboot, suspend and driver reload were not exercised |
| T8 throttling | i915 `throttle_reason_*` and NVML's clock reasons are read as "GPU Power Limit" and "GPU Thermal Limit"; none was seen at 1. Nothing for the CPU |
| T9 environments | the service on the host only |

What this machine added to the plan's list of things to prove: **a telemetry source must not wake
a graphics card the kernel has suspended, nor keep it awake.** NVML does both unless the reader
looks at the device's `power/runtime_status` first and asks for the card's memory sparingly. An
AMD card in a hybrid laptop has to be looked at for the same thing; the amdgpu reader does not
look at that file, and no such machine was at hand.

**NVAPI exists on Linux** (measured 2026-12-17, driver 595.104.02; used by the source since that
evening, the Linux service plan's 4.1).
NVIDIA's driver installs `libnvidia-api.so.1` - its README: "NVAPI provides an interface for
managing properties of GPUs" - with the one export NVAPI has on Windows, `nvapi_QueryInterface`.
Asked for the interface ids the Windows reader uses, it answers 22 of 28, as the ordinary user:

| Function | On this card (RTX A2000 Laptop) |
|---|---|
| `GetThermalSensors` (0x65FE3AAD, where Windows takes the hot spot from) | 9 values; index 0 the core (41 C under the cube, as `nvidia-smi`), index 1 50 to 51 C - the hot spot, 9 to 10 K above the core |
| `GetCurrentVoltage` | 0.85 V idle, 1.081 V under the cube |
| `PerfGetStatus` (the limits) | 0x4 under the cube uncapped - the voltage limit by the Windows reader's bits -, 0x10 idle |
| `GetUsages` | 92 to 95 % core (`nvidia-smi` 97 %), 4 % memory controller (4 %), bus 40 to 42 % |
| `GetAllClockFrequencies` | 1972 MHz core (1972), 7001 MHz memory (7001) |
| `ClientFanCoolersGetStatus`, `GetTachReading` | answered "not supported": the laptop's card has no fan of its own |
| `ClientPowerTopologyGetStatus` | answers with no entry |
| not in the library | `GetMemoryInfo`, the display functions, the version strings |

What it does to the card's sleep: connecting wakes it and takes 2.0 s, as NVML's; connected and
not asked, the card went to sleep after 25 s; one read of the sleeping card took 2.06 s and woke
it; **reading four times a second kept the card awake for the whole 50 s** (NVML's temperature,
power and load do not). A reader over it has to look at `runtime_status` first, as the NVML reader
does, and has to stop asking while the card is idle.

**Each call alone** (later that evening, `~/cfx/track-a/cfx-nvapi-alone.py`; each run waits until
the card sleeps, connects, and makes one call four times a second for 60 s, only while
`runtime_status` says `active`, as a reader that looks first would; nothing else ran on the card):

| Call, four times a second for 60 s | The card |
|---|---|
| none: connected, not asked | asleep 21.1 s after the connection, in both runs |
| `GetBusId` | awake for the whole minute (240 calls) |
| `GetThermalSensors`, mask 0x1FF | awake for the whole minute |
| `GetCurrentVoltage` | awake for the whole minute; 0.85 V for 20 s, then 0.631 V |
| `PerfGetStatus` | awake for the whole minute; 0x10 throughout |
| `GetUsages` | awake for the whole minute; every domain 0 % |
| `ClientPowerTopologyGetStatus` | awake for the whole minute; no entry |
| `ClientFanCoolersGetStatus` | awake for the whole minute, although every call answered -104, "not supported" |

So it is not one call: every NVAPI function the reader uses keeps an idle card awake, even one
that fails, where NVML's readings do not. No call took longer than 50 ms on the awake card.
Around the connection:

| What | The card |
|---|---|
| loading the library and asking `nvapi_QueryInterface` for every interface, not connecting; then the process ends | asleep throughout and after the end |
| `NvAPI_Initialize` of the sleeping card | woke it; 2.04 to 2.29 s (eleven runs) |
| `NvAPI_Unload`, then `NvAPI_Initialize`, then `EnumPhysicalGPUs` and `GetBusId`, on the awake card | 1 ms, 2 ms, at most 0.2 ms; three times |
| `NvAPI_Unload` of the sleeping card | woke it; 2083 ms. Asleep again 21 s later; the end of the process after it did not wake it |
| the end of a connected process, the card asleep | woke it, in all three runs |

A reader therefore asks NVAPI only while the card works, connects only an awake card, and leaves
the unload of a sleeping card to the process's end, which wakes it as the end of a process
connected to NVML does (development log, 2026-12-17). The reader built on this, run on the same
machine: Linux service plan 4.1. Not looked at here: a desktop card (fan speeds, the power
topology). The memory junction (sensor 2, 7 or 9 by generation on Windows) could not be told:
the card has nine thermal sensors - 0 the core, 1 the hot spot 9 to 10 K above it, 2 to 5 within
0.2 K of the core, 6 about 7 K above it, 7 0.3 to 0.9 K above it, 8 in whole degrees within 1 K
of it, idle and under the cube - and `nvidia-smi` reports its memory temperature as "N/A".

**When a card woke** (the same evening): the kernel's `power/runtime_suspended_time` of the card's
PCI device counts its time suspended in milliseconds, live (1009 ms more after 1.01 s asleep), and
reading it leaves a sleeping card asleep. Around a wake by `nvidia-smi -L` the count stood still
from the first look that read `resuming` on; `resuming` to `active` took 1.74 s (1.70 to 1.76 s in
seven more wakes that evening). The kernel counts the time resuming as active (and, by its source,
the time suspending). The count tells how long ago a single wake began; it cannot tell two wakes
from one. Nor can the device's wakeup statistics: disabled for the card, and the root port's stay
at 0 through a runtime wake. NVML can (`nvmlDeviceGetSamples` of the load, asked 6 s after the
second of two wakes 26 s apart): one sample every 200 ms while the card is up, the first 0.06 s
after `active`, none while it sleeps, the earlier wake's ending 6.6 s before the card went to
sleep, and those kept beside the new ones - 71 in all, the oldest from the first wake, a gap of
11.75 s between them. Power and clock samples answered "not found". So how long a card has been up
can be read without waking it - which a reader needs that does not read the card continuously
(Linux service plan 4.1).

## 6b. The first AMD processor (2026-12-20)

The second test PC: a Ryzen 7 9800X3D (Zen 5, one CCD with 3D V-Cache, 8 cores) on an ASUS ROG
STRIX X670E-E, an RX 9070 XT on amdgpu, CachyOS, kernel 7.3.9-2-cachyos, KDE Plasma on Wayland,
no lockdown, `perf_event_paranoid` 2. Only the processor's power was looked at here; the rest of its
telemetry and the card were shown in the overlay but not compared with other instruments. The
numbers are in the Linux service plan, 5.1 ("Stage 1 on the first AMD machine").

| # | On this machine |
|---|---|
| T1 coverage | package power: powercap `package-0` (root only) and perf's `power/energy-pkg`, which is all perf's `power` PMU has on AMD. The powercap `core` zone and perf's `power_core` PMU (`energy-core` per core, kernel 6.14) are AMD's per-core register; the zone reads it on one CPU only. No processor power in hwmon (`k10temp`: Tctl and Tccd1; the board's EC: none); no zenpower, no `ryzen_smu` |
| T2 correctness | the helper's package power against powercap read by root at the same grid points: +0.001 to +0.005 % idle, with one thread, with one core's two threads and with all 16; the service's sensor history in the API +0.06 % (within 0.25 % over each stretch of load), a capture's record +0.05 %, the probe reading once a second -0.77 to +0.17 %. The `core` zone is the first core alone (0.08 W while another core drew 6.4 W), so the service does not offer it on AMD. **Not done:** a reference independent of the RAPL register (the SMU's PPT, a meter); the Windows source reads the same register |
| T5 privileged | as on the first machine: `energy_uj` is `0400 root`; `power/energy-pkg` and `power_core/energy-core` are refused for the user (`EACCES`) and open for the user's process with `CAP_PERFMON` alone (capsh); the helper as its units run it reads the package so. The cores' powers would need no register access on this kernel |

## 7. Risks

| Risk | Mitigation |
|---|---|
| `amdgpu` power/`gpu_metrics` polling causes periodic hitches on some ASIC/firmware combinations | T3 decides interval and which file to prefer; demand-driven polling means the cost exists only while the value is shown or logged |
| RAPL unavailable without root -> "CPU power" missing in the default install, users compare with Windows | helper package; clear reason text; do not estimate power from load |
| NVML changes behaviour across driver branches; open kernel modules differ | `dlopen` + per-function availability checks; matrix covers both module flavours |
| Super-I/O coverage is a moving target | treated as best-effort with community mapping file; not a release criterion |
| Kernel lockdown blocks MSR on Secure Boot systems | T5 aims to eliminate MSR needs altogether |
| Community reports leak identifying data | anonymisation is a tested feature of the probe, not a convention |
