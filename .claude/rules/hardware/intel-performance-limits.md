---
paths:
  - "source/**/IntelPerfLimitReasons*.cs"
  - "source/LibreHardwareMonitorLib/Hardware/Cpu/IntelCpu.cs"
  - "source/**/IntelMsr.cs"
  - "source/**/SensorOverlayEntryFactory.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Cpu/IntelPerfLimitReasons.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Cpu/IntelCpu.cs"
---

# Intel performance limit reasons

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
