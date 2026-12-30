---
paths:
  - "source/LibreHardwareMonitorLib/Hardware/Memory/**"
  - "source/LibreHardwareMonitorLib/PawnIo/Memory/**"
  - "source/**/PawnIoMemorySMBusTransportTest.cs"
  - "source/**/Dimm*Test.cs"
  - "source/**/JedecManufacturerTableTest.cs"
  - "source/**/ManufacturerBrandResolver*.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Memory/**"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/PawnIo/Memory/**"
---

# DIMMs: BlackSharp.Hardware.Memory over PawnIO

The DIMMs (`MemoryGroup`, `DimmMemory`) come from `BlackSharp.Hardware.Memory` (1.0.4, 2026-12-10), the
successor of RAMSPDToolkit, whose author stopped it with 1.6.4 (README of 2026-12-10). The library
depends on `BlackSharp.Driver`, which carries a kernel driver of its own (HAWK, attestation-signed,
embedded in `BlackSharp.Driver.dll`) and installs it in `DriverDevice.TryOpen`. CapFrameX never calls
that: it hands the library an `IMemorySMBusTransport` over the PawnIO SMBus modules (`PawnIo/Memory`,
adapted from LibreHardwareMonitor's `KernelDriver/PawnIo/Memory` of its pull request 2666). The modules
load in the order I801, PIIX4 port 0, PIIX4 port 1, NCT6793, Skylake IMC; that is the order of the
controllers and so of the slot numbers (controller position × 8 + SPD address − 0x50). Every transfer
holds the system-wide SMBus mutex (`Access_SMBUS.HTP.Method`, `DriverHardwareAccessMutexes`).

Discovery reads the SPD of every module once (`MemoryHardwareProvider.DiscoverMemoryHardware`), without
PMIC telemetry, which needs writes to select the ADC channels, and without a first temperature. After
that only the temperatures are read, by `DimmTemperatureReader`: one word per module and
`TemperatureRefreshInterval` (2 s, the phases spread over the modules), MR49/MR50 of the SPD5118 hub on
DDR5, register 5 of the JC-42.4 sensor on DDR3 and DDR4. The library's own refresh writes the page
register MR11 before every DDR5 temperature, a second transfer, although the hub registers do not depend
on the page. The identifiers are those of the RAMSPDToolkit versions: `/memory/dimm/<slot>`, the
temperature's index is the slot, the capacity's 15 on DDR5 and 18 otherwise, the name
"<vendor> - <part number> (#<slot>)". The library would write its errors to
`%LOCALAPPDATA%\BlackSharp\Logs`; `MemoryGroup` switches its log off and writes the controllers and
modules to CapFrameX.log (`Memory: …`).

DDR4 modules share one SPD page (EE1004): a write to SPA0 (0x36) or SPA1 (0x37) switches every module on the
bus. The library selects the page for every SPD read and never selects page 0 again, and the part number lies
on page 1, so every discovery leaves page 1 selected. Its memory type detection reads byte 2 without selecting
a page; on page 1 that is byte 258, and nothing was found. The library recovers (it recognizes upper-page data,
reads the page from the Read Page Address 0x36, which does not acknowledge on page 1, and selects page 0) only
through `IMemorySMBusReceiveByteTransport`, which the PawnIO transport lacked until 2026-12-17: only the first
start after a power cycle found DDR4 modules, every later one logged "no DIMM found on the SMBus
controllers". `TryReceiveByte` is an `ioctl_smbus_xfer` with protocol 1 (`I2C_SMBUS_BYTE`, read, no command
byte), which the i801 and PIIX4 modules support and NCT6793 refuses. The page stays selected until the next
power cycle, and another program that reads the SPD without selecting a page would read the upper half, so
`MemoryGroup.Discover` selects page 0 again after the discovery on every controller with DDR4 modules
(`PawnIoMemorySMBusTransport.SelectFirstSpdPage`, a write to SPA0). DDR5 selects its page through the hub
register MR11 and was never affected. Tests: `PawnIoMemorySMBusTransportTest`
(simulated i801 and AMD PIIX4 buses with two DDR4 modules, the NCT6798 beside the i801; PIIX4 reads the SPD
without block reads; `IPawnIoModuleDevice` is the seam, and
`MemoryGroup.CreateProvider` the discovery options the group uses).

Some boards (reported for ASUS with Arrow Lake, controller 8086:7F23; PawnIO.Modules issue 187 and pull
request 137) start with the semaphore of the i801 controller, INUSE_STS, set by the firmware and never
cleared. Every transfer then ends in STATUS_IO_TIMEOUT after about 93 ms, also to an address without a
device, and no DIMM is found. SmbusI801 up to 0.2.9 cleared the semaphore after such a timeout; since
0.2.10 (`78dac3e`) it does so only when it took the semaphore itself. `I801FirmwareLock`, called by
`PawnIoMemoryModuleSet` right after loading the i801 module, reads a byte at 0x50. Only when three reads
time out, 100 ms apart, does it load the older signed module (`SmbusI801Unlock.bin`) for one transfer,
which frees the controller until the next start of the PC. A free bus costs that one read. CapFrameX.log
has a line for a freed bus and a warning when it did not help. Not covered: a firmware that sets the lock
again while CapFrameX runs, after standby for example. Checked on real hardware (2026-12-30, controller
8086:E422, not locked): the check takes 0.6 ms, and driver 2.2.0 loads the older module. The release
itself is only tested on a simulated bus, not on such a board. When a module release goes on after the
timeout itself (pull request 137), the class and the older module can go.

Checked on the development PC (9800X3D, 2 × G.Skill DDR5 in slots 1 and 3, 2026-12-12): the same names
and identifiers as with RAMSPDToolkit, 39 °C, a temperature read 0.6 to 0.7 ms (at most 1.2 ms), no
HAWK service and no BlackSharp log folder. The discovery takes 634 ms instead of about 0.4 s: the library
reads the whole SPD at discovery, and PIIX4 transfers at most a word, so a DDR5 module costs 512 reads.

Vendor names come from the library's JEP106 table, generated from JEP106BP and kept internal:
`JedecManufacturerTable` binds it by name and adds the seven entries the table lacks against
RAMSPDToolkit's (JEP106BN), Silicon Power among them; all have long names. `ManufacturerBrandResolver`
resolves SMBIOS module IDs through the same table. A library update that renames the table or adds one
of the seven fails `JedecManufacturerTableTest`. Tests: `DimmMemoryTest`, `DimmTemperatureConversionTest`,
`JedecManufacturerTableTest`, `ManufacturerBrandResolverTest`.
