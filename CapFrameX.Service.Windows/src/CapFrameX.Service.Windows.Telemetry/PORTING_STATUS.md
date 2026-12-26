# CapFrameX.Service.Monitoring - Porting Status

Last updated: 2026-12-18

## Overview

`CapFrameX.Service.Monitoring` (project `CapFrameX.Service.Windows.Telemetry`) is the service-side
port of `source/LibreHardwareMonitorLib`.

## The copy and how it is kept in step (2026-12-18)

The service does not reference the library: `Hardware`, `Interop`, `PawnIo`, `Software`, `Resources`
and `NativeMethods.txt/.json` here are a copy of it. The copy is the library with its namespaces
renamed and nothing else (`LibreHardwareMonitor` to `CapFrameX.Service.Monitoring`,
`CapFrameX.Monitoring.Contracts` and `CapFrameX.Extensions` to the stand-ins in `Contracts` and
`Extensions`, the resource names spelled out). So:

- **Hardware code is changed in the library, never in the copy.** A fix made here would be lost
  with the next sync and would be missing in the 1.x application.
- `python CapFrameX.Service.Windows/tools/sync-hardware-copy.py check` lists every file in which
  the copy is not the library (exit code 1 if any); `apply` rewrites the copy. After `apply`,
  compare the library's `PackageReference` items with this project file by hand: the service lists
  its packages with versions of its own.
- What is the service's own and the script leaves alone: the project file, `Contracts`,
  `Extensions`, `Telemetry` (the adapter to `ITelemetrySource`) and this document.

State: in step with the library of `release/1.9.4` (`d3fcaca5`). Before, the copy was the library
of `release/1.9.1` as of 2026-09-20; the script's rules reproduce that copy from that library file
for file, which is how they were found. The sync of 2026-12-18 wrote 40 files and removed
`RAMSPDToolkitDriver.cs`. What it brought, by release:

- 1.9.1 after the first sync: IGCL telemetry v1 sensors, fans and PSU rails; the AMD SmartShift
  sensor; the log lines that explain a PawnIO code integrity refusal (`PawnIoDriverStatus`).
- 1.9.2: RAM manufacturers from SPD data (`JedecManufacturerTable`); AMD CCD topology and the
  clocks per core type (`CPU P Max`, `CPU E Max`, `CPU LPE Max`; `AmdCpuTopology`,
  `CoreTypeClockSensor`); `GPU Memory Total` on Radeon cards; cheaper polls (no D3DKMT node query,
  DIMM and SATA reads throttled, `RefreshThrottle`); `GPU Memory Temperature Spread` on GeForce
  cards.
- 1.9.3: a log line per hardware detection step; the Intel performance limit reasons as eleven
  factor sensors (`IntelPerfLimitReasons`, PawnIO module `IntelMSR.bin` of release 0.2.12); the
  DIMM temperatures through BlackSharp.Hardware.Memory over PawnIO instead of RAMSPDToolkit
  (`PawnIo/Memory`, `DimmTemperatureReader`).
- 1.9.4: DDR4 modules left on SPD page 1 are found again; the temperature of integrated Intel
  graphics from the PMT telemetry (`IntelGpuTemperature`, 2026-12-25).

Packages changed with it: `BlackSharp.Hardware.Memory` 1.0.4 in place of `RAMSPDToolkit-NDD`,
`Microsoft.Windows.CsWin32` 0.3.367 (the copied code is written against its generated types, with
`NativeMethods.json`), `HidSharp` 2.6.4. Serilog and System.Reactive stay on the service's
versions; the copied code compiles against them. `CapFrameX.Service.Windows/Directory.Build.targets`
keeps BlackSharp's 46 satellite assemblies out of the service's output, as
`source/Directory.Build.targets` does for the application.

Checked: the project builds, the Windows service solution's tests pass as before (1,244 passed, 6
skipped, the 82 of `CapFrameX.Service.Windows.Telemetry.Tests` among them). On the development
laptop (Core Ultra X7 358H, Arc B390), not elevated, the catalogue has 85 sensors where it had 82:
`CPU P Max`, `CPU E Max` and `CPU LPE Max` are new, none is gone. Not checked: anything that needs
PawnIO (the limit reasons, the DIMM temperatures), a Radeon or a GeForce card, the values against
1.9.4 on one machine (W7 of the Windows service plan). None of the new sensors has a well-known
metric key; `LhmSensorMapping` describes them by type and name like any other sensor.

## Current Build Status

Build result: success

Verified commands:

```powershell
dotnet build CapFrameX.Service\src\CapFrameX.Service.Monitoring\CapFrameX.Service.Monitoring.csproj
dotnet build CapFrameX.Service\src\CapFrameX.Service.Api\CapFrameX.Service.Api.csproj
```

Remaining warnings are inherited from the legacy-style monitoring code and include:

- Nullability warnings.
- XML documentation warnings.
- Unused interop field/event warnings.
- NuGet package pruning warnings.

There are no current compile errors.

## Completed Porting Work

### Project Structure

- SDK-style .NET 10 project.
- Unsafe code enabled for driver and hardware access.
- Platforms configured for x64, x86, and ARM64.
- `AnyCPU` maps to `x64` to keep CsWin32 generation stable for direct project builds.
- Legacy directory structure retained.

### Namespace Migration

- `LibreHardwareMonitor` namespace mapped to `CapFrameX.Service.Monitoring`.
- Legacy `CapFrameX.Monitoring.Contracts` usage mapped to local service contracts.
- Legacy `CapFrameX.Extensions` usage mapped to local service extensions.

### Internal Service Dependencies

- `Contracts/IProcessService.cs`
- `Contracts/ProcessServiceProvider.cs`
- `Contracts/ISensorConfig.cs`
- `Extensions/ArrayExtensions.cs`

### Latest Legacy Sync

The 2026-05-21 sync transferred the latest local `source/LibreHardwareMonitorLib` state, including:

- ADLX AMD GPU interop.
- Nvidia display handle mapping.
- Hardware simulation support.
- Intel IMC support.
- Intel OC mailbox support.
- Intel OOBMSM wrapper and clocks.
- New PawnIO resource binaries present in the legacy tree.
- Updated package references matching the current legacy monitoring implementation.

### Resources

PawnIO driver files and embedded module resources are copied or embedded by the project file.

`IntelOOBMSM.bin` is intentionally configured as a conditional embedded resource. It is referenced by the OOBMSM wrapper and will be embedded automatically when the binary is added later.

### CsWin32

`NativeMethods.txt` includes the SetupAPI entries required by battery/device enumeration:

- `SetupDiGetClassDevs`
- `SP_DEVICE_INTERFACE_DATA`
- `SP_DEVICE_INTERFACE_DETAIL_DATA_W`

This fixes the earlier missing CsWin32-generated type errors.

## Current Capabilities

- CPU monitoring for AMD and Intel paths inherited from LibreHardwareMonitorLib.
- GPU monitoring for NVIDIA, AMD, and Intel paths.
- Motherboard, SuperIO, embedded controller, voltage, temperature, and fan sensors.
- Memory and SPD reading through BlackSharp.Hardware.Memory over PawnIO.
- Storage and NVMe health monitoring.
- Battery and network monitoring.
- PSU and controller integrations.
- PawnIO-based privileged hardware access on Windows.

## Platform Boundary

This project is currently Windows-heavy because of PawnIO, Win32 APIs, WMI, vendor APIs, and driver integrations.

For the full service redesign, monitoring should be exposed through a provider boundary:

- The service contracts and API remain cross-platform.
- Windows providers register PawnIO/vendor-backed sensors.
- Linux providers can later register Linux-native sensor sources.
- Unsupported providers report unavailable capabilities instead of preventing service startup.

## Behind the platform port (2026-12-08)

`Telemetry/LhmTelemetrySource.cs` implements `ITelemetrySource` (`CapFrameX.Service.Core`), and the
Windows host registers it as a factory, so this assembly loads with the first question about sensors.

- Creating it touches nothing; the first catalogue request detects CPU, GPUs, memory and storage, the
  groups CapFrameX 1.x enables. A read updates only the hardware holding a requested sensor, and
  `DemandSensorConfig` makes the hardware classes evaluate their expensive readings for requested
  sensors only (first sight excepted, as in 1.x).
- `Telemetry/LhmSensorMapping.cs` maps names onto the catalogue: hardware kind, unit, the well-known
  metric (the names 1.x's `SessionSensorData2` summarises), the 1.x default selection
  (`GetIsDefaultActiveSensor`) and the core type of per-core loads and clocks.
- `telemetry.lowlevel` comes from `PawnIoProbe`, which opens the device and reads the package's version
  without touching the `PawnIo` class: its static constructor installs the driver.
- Tested against the simulated hardware (`LhmTelemetrySourceTests`) and the mapping's names
  (`LhmSensorMappingTests`). Never read from real hardware through this adapter: values against 1.9.x
  on one machine, PawnIO's start and its failure reasons (HVCI, blocklist, a pending restart), the
  ADLX shutdown order on a Radeon, and the cost of a read are open (W7).

## Known Gaps

- `IntelOOBMSM.bin` is not yet present in the legacy resource tree. The project is ready for it.
- Warnings should be reduced over time, but they are not blocking the current port.
- Runtime validation is still needed on representative Intel, AMD, NVIDIA, and mobile/battery systems.
- Linux behavior needs a provider split before this project should be loaded as-is on Linux.
