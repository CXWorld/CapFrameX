---
paths:
  - "source/LibreHardwareMonitorLib/Hardware/Cpu/AmdCoreVid.cs"
  - "source/LibreHardwareMonitorLib/Hardware/Cpu/Amd17Cpu.cs"
  - "source/CapFrameX.Test/Sensor/AmdCoreVidTest.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Cpu/AmdCoreVid.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Cpu/Amd17Cpu.cs"
  - "CapFrameX.Service.Linux/src/CapFrameX.Service.Linux.Telemetry/Readers/Cpu/AmdRegisterReader.cs"
  - "CapFrameX.Service.Linux/native/helper/registers.c"
---

# Voltage a Zen core asks for

"Core #n VID" is CurCpuVid, bits 21:14 of MSR 0xC0010293. The code is that of the interface to the voltage regulator, which
changed with Zen 4, in notebooks already with Rembrandt and Mendocino (`AmdCoreVid`):

| Interface | Voltage | Code 0 |
|---|---|---|
| SVI2 | 1.55 V - 6.25 mV × code | 1.55 V |
| SVI3 | 0.245 V + 5 mV × code | off, so no value |

Until 1.9.4 every processor was read as SVI2. One with SVI3 then shows 0.3 V under load and more at idle, as upstream
LibreHardwareMonitor still does on 2027-01-02 (its issues 1684 and 2084: Ryzen 5 7600, 9 7950X and 7 9700X).

## Which processor has SVI3

| Family, models | Processors | Source |
|---|---|---|
| 1Ah 40h-4Fh | Granite Ridge (Ryzen 9000) | measured, see below; AMD's reference 57896 |
| 19h 60h-6Fh | Raphael, Dragon Range (Ryzen 7000) | AMD's reference 56713; issue 1684; SMUDebugTool |
| 19h 10h-1Fh | Genoa, Storm Peak (Threadripper 7000) | AMD's reference 55901; coreboot; SMUDebugTool |
| 19h 40h-4Fh | Rembrandt | coreboot; Linux |
| 19h 70h-7Fh | Phoenix, Hawk Point | coreboot; Linux; SMUDebugTool |
| 19h A0h-AFh | Bergamo | SMUDebugTool |
| 17h A0h-AFh | Mendocino | coreboot (SMUDebugTool takes the whole family 17h as SVI2) |
| 1Ah 00h-2Fh | Turin, Shimada Peak (Threadripper 9000), Strix Point | AMD's reference 57238; coreboot; Linux; SMUDebugTool |
| 1Ah 60h-7Fh | Krackan Point, Strix Halo | coreboot (Strix Halo with "check if this is still correct"); SMUDebugTool |

- **AMD's references** (PPR) name no formula, but their P-state registers (0xC0010064) show the interface: eight bits of CpuVid for SVI2
  (17h 18h and 71h, 19h 01h), a ninth in bit 32 for SVI3. They do not describe 0xC0010293 at all.
- **coreboot** has the formulas (`soc/amd/common/block/cpu/svi2.c`, `svi3.c`, from AMD's specifications 48022 and 56413) and the interface
  of every processor it runs on. **Linux** has it as a comment in the SMU headers of amdgpu ("min voltage in SVI3 VID"; Van Gogh, Renoir and
  Cezanne: SVI2). **SMUDebugTool** and ZenStates-Core are the tools of ZenTimings' author.
- Zen 1 to Zen 3 except Rembrandt and Mendocino have SVI2, unchanged.

**Without a source, so left at the former formula:** Zen 6 (1Ah 50h-5Fh and from 80h on, with Olympic Ridge at E0h, which Amd17Cpu otherwise
knows) and family 1Bh. The value is most likely wrong there as well: AMD's reference 58264 for 1Ah 51h has the bits of the VID as
reserved and mentions SVI3 rails. Somebody has to compare it on a real processor first.

## Measured

Ryzen 7 9800X3D on 2027-01-02, register read under Linux:

| Load | Code | SVI2 | SVI3 | Current of the cores |
|---|---|---|---|---|
| idle | 31 | 1.356 V | 0.400 V | 0 A |
| one core | 199 | 0.306 V | 1.240 V | 14 A |
| eight cores | 180 | 0.425 V | 1.145 V | 92 A |
| all threads | 173 | 0.469 V | 1.110 V | 94 A |

Its two P-states say the same without any load: 4.7 GHz has the code 201, 3.0 GHz 121. That is 1.25 and 0.85 V, or 0.29 and 0.79 V as SVI2. All
cores ask for the same voltage at a time. The board's own "Vcore" agrees (`mainboard-sensors.md`, "Core voltage of ASUS' X670E boards").

- **The ninth bit** (above 1.52 V) is not used: the upper half of 0xC0010293 read 0x40 or 0x80, never bit 32, and nobody says where it is. A
  core asking for more would read 1.28 V too low.
- "CPU Core (SVI2 TFN)" and "CPU SoC (SVI2 TFN)" come from other registers (SMN 0x5A000) and also use the formula of SVI2. They are switched off
  for the desktop processors with SVI3 (61h, 44h, E0h) only. What the notebooks and Threadripper show there was not looked into.

Not seen in CapFrameX on a processor with SVI3 under Windows yet. Test: `AmdCoreVidTest`.

## CapFrameX 2.0 on Linux

The low-level helper reads the register and makes the voltage of it (`cfx_amd_vid_interface` in `registers.c`), the service lists "Core #n VID"
(`AmdRegisterReader`, which takes the list of SVI3 from `AmdCoreVid`). Two lists of models have to stay the same: a new processor goes into
`AmdCoreVid`, the blocks in `registers.c` and, with SVI2, `AmdRegisterReader.HasCoreVid`. The tests of both sides have the same processors.

A processor without a source has no sensor there, unlike on Windows, where it keeps the value it always had. The codes of SVI2 for "off" and a failed
read have no value either. Checked on the 9800X3D on 2027-01-02 beside a reading of the register of its own: development log.
