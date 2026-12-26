---
paths:
  - "source/LibreHardwareMonitorLib/PawnIo/IntelGpuTemperature.cs"
  - "source/LibreHardwareMonitorLib/PawnIo/IntelOobmsm.cs"
  - "source/LibreHardwareMonitorLib/Hardware/Gpu/IntelGclGpu.cs"
  - "source/CapFrameX.Test/Sensor/IntelGpuTemperatureTest.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/PawnIo/IntelGpuTemperature.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/PawnIo/IntelOobmsm.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Gpu/IntelGclGpu.cs"
---

# Temperature of integrated Intel graphics

Intel's graphics driver reports no temperature for the graphics of Core Ultra processors. On an Arc B390
(Panther Lake) with driver 32.0.101.9261 of 2026-11-27, IGCL v306 leaves `gpuCurrentTemperature`
unsupported in every structure version, `ctlEnumTemperatureSensors` and Level Zero's
`zesDeviceEnumTemperatureSensors` succeed with 0 sensors, and D3DKMT's performance data reads 0.

The Punit writes it into its PMT telemetry (Platform Monitoring Technology), which `IntelOobmsm` reads
through the PawnIO module `IntelOOBMSM.bin` (administrator rights needed; without them there is no
sensor). `IntelGpuTemperature` takes GT_MIN and GT_MAX from there, one signed byte each in whole degrees,
and `IntelGclGpu` shows GT_MAX as "GPU Core". A temperature from IGCL always wins, so the sensor switches
over by itself once a driver has one; discrete cards never use PMT.

- **Layout.** The GUID in the chip selects it (`IntelGpuTemperature.Layouts`), never the CPUID model: a
  processor with another GUID gets no sensor instead of a wrong value. The definitions are published in
  [intel/Intel-PMT](https://github.com/intel/Intel-PMT); a container's "Groupname" is its offset in BAR0,
  and container n lies 8 * n bytes behind the start of its region. Panther Lake (`0x3086000`, container
  15) was measured on the device on 2026-12-26: under load "GPU Core" matched GT_MAX of Intel's PMT
  driver in every sample, 42 to 50 °C at up to 9.4 W, with the CPU package at up to 85 °C. Wildcat Lake
  (`0x308D000`, 15) and Lunar Lake (`0x3072005`, 16) come from the definitions only. Meteor Lake and Nova
  Lake have no field of that name.
- **Sleeping graphics.** With the graphics powered down GT_MIN reads 0, and GT_MAX is then no graphics
  temperature: it follows the hottest CPU core about 20 degrees below it (26 °C while the media unit
  beside it reported 41 °C). Never show GT_MAX without checking GT_MIN.
- **Hold time.** Under light load the graphics sleeps between two frames as well: with vkcube at 60 fps
  only 4 of 120 samples were valid. The last reading therefore stays for 10 s (`HoldTime`); after that
  the sensor has no value, which a capture records as a gap.
- **Detection.** The sensor is activated in the constructor, before its first reading: the graphics may
  sleep at that moment, and the 2.0 service builds its sensor list only once.
- **Cross-check without administrator rights.** Intel's own PMT driver (`intcpmt`, device interface
  `{3dfb2563-5c44-4c59-8d80-baea7d06e6b8}`) returns the same containers to any user; the IOCTLs are in
  intel/compute-runtime, `sysman_pmt_helper.h`. CapFrameX does not use it: not every PC has that driver.

Tests: `IntelGpuTemperatureTest`.
