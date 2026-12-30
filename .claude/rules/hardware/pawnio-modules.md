---
paths:
  - "source/LibreHardwareMonitorLib/PawnIo/**"
  - "source/LibreHardwareMonitorLib/Resources/PawnIO/**"
  - "source/**/PawnIoDriverInstallerTest.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/PawnIo/**"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Resources/PawnIO/**"
---

# PawnIO modules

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
PIIX4, NCT6793, IntelSkylakeIMC) and, for the mainboard, LpcIO (always), LpcACPIEC (boards with a known
embedded controller), LpcCrOSEC (Framework laptops) and IntelPCHThermal (chipset temperature, `mainboard-sensors.md`);
the others are embedded but never loaded.
`SmbusI801Unlock.bin` is the exception to 0.2.12: the signed SmbusI801 of June 2026, whose source is the
same from 0.2.7 to 0.2.9. It frees an SMBus controller the firmware left locked ("DIMMs" in
`memory-modules.md`); an update of the modules leaves it alone, and
`TheUnlockModuleIsEmbeddedAndNotTheCurrentOne` checks that.

`PawnIo.Execute`, and so `IntelMsr.ReadMsr`, returns zeros and no error when the module is not loaded
(no administrator rights) or refuses a call (an MSR off its allow-list, a #GP). Where 0 is a valid
value, read through `ExecuteHr`, for MSRs `IntelMsr.TryReadMsr`.
