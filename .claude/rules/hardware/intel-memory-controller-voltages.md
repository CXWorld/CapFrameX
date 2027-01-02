---
paths:
  - "source/LibreHardwareMonitorLib/PawnIo/IntelImc.cs"
  - "source/LibreHardwareMonitorLib/Hardware/Cpu/MemoryControllerVoltageSensor.cs"
  - "source/CapFrameX.Test/Sensor/IntelImcTest.cs"
  - "source/CapFrameX.Test/Sensor/IntelMemoryControllerVoltageTest.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/PawnIo/IntelImc.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Cpu/MemoryControllerVoltageSensor.cs"
---

# Voltages of the Intel memory controller

"CPU System Agent" (VCCSA) and "CPU VDDQ TX" are sensors of the processor since 1.9.4 (issue 541, asked for by a memory
overclocker). Alder and Raptor Lake only, so 12th to 14th generation. They need no table of the mainboard and no module of their
own: `IntelImc` reads the registers through IntelMCHBAR, as it does for the memory clock and the gear.

| Sensor | Register (MCHBAR) | Bits | Step |
|---|---|---|---|
| CPU System Agent | SA_PERF_STATUS 0x5918 (64 bit), upper half 0x591C | 55:40 | 1/8192 V |
| CPU VDDQ TX | MC_BIOS_DATA 0x5E04 | 26:17 | 5 mV |

Both layouts are the same in Intel's datasheets of the 12th (ID 767626) and 13th generation (ID 764981).

- **Neither is a measurement.** VDDQ TX is what the BIOS last asked for and does not move while Windows runs. Intel calls the voltage
  of the System Agent valid only if its regulator is controlled by SVID. What the board measures is a mainboard sensor ("Mainboard
  CPU System Agent" on some ASUS boards) and differs by load and tolerance.
- A voltage outside 0.2 to 2.5 V at the start is no sensor: an empty register is 0 V, one that does not answer 8 or 5.1 V.
- They are neither shown nor logged by default and are read only while wanted. Their indices follow those of the cores.
- **VDD2** has no register in these datasheets: the board supplies it. Only an input of the Super I/O chip can show it, as
  "IMC VDD" on the ROG Maximus Z790 Apex Encore and "CPU VDD2" on the MAXSUN board of the user (`mainboard-sensors.md`).
- The OC mailbox (MSR 0x150), which the user suggested, needs a write for every read and is shared with tuning tools.

Checked on 2027-01-01 with the registers of a Core i5-12600HX, which has the die of the desktop processors, read under Linux:
0.863 V and 1.100 V with memory at 1.1 V, and the clock in the same registers gives the DDR5-4000 of the firmware. The
user compared CapFrameX with HWiNFO the same day on his desktop board (Core i5-14600KF, B760, DDR5-8000, one screenshot): 1.186 V
("SA VID" there) and 1.300 V in both. Not seen in CapFrameX on a processor of the 12th or 13th generation yet. Test:
`IntelMemoryControllerVoltageTest`.
