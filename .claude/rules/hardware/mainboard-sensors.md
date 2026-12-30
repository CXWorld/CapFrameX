---
paths:
  - "source/LibreHardwareMonitorLib/Hardware/Motherboard/**"
  - "source/LibreHardwareMonitorLib/KernelDriver/**"
  - "source/LibreHardwareMonitorLib/PawnIo/LpcIO.cs"
  - "source/LibreHardwareMonitorLib/PawnIo/LpcACPIEC.cs"
  - "source/LibreHardwareMonitorLib/PawnIo/LpcCrOSEC.cs"
  - "source/LibreHardwareMonitorLib/PawnIo/IntelPchThermal.cs"
  - "source/CapFrameX.Test/Sensor/Mainboard/**"
  - "scripts/Update-MainboardTables.ps1"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Motherboard/**"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Telemetry/**"
---

# Mainboard sensors

Temperatures, fan speeds and voltages of the Super I/O chips and embedded controllers, since 1.9.4 as a trial
(issue 541). `SensorService.AreMainboardSensorsEnabled` is the switch in the code: `false` looks for no chip, and
the sensors disappear everywhere. Rules of the owner (2026-12-29): nothing is a default, no overlay template
uses a mainboard sensor, nothing is read unless a sensor is chosen, no fan control.

## Read only when chosen

Except for the embedded controller (next paragraph), the mainboard follows `ISensorConfig.GetSensorEvaluate` as every
other sensor, with no rule of its own (owner, 2026-12-29). `MainboardSensorDemand` asks it for every sensor on every poll and returns before any port access when
none is evaluated. So the mainboard is read while one of its sensors is shown on the overlay, recorded by a running
capture or read by a tile design, for all its sensors while the tile designer is open or a client is connected to
`/ws/sensors` (which sends every sensor by design), and once after the start. A sensor that is not evaluated loses
its value, so no old one looks current.

The embedded controller is read only while somebody chose one of its sensors (owner, 2026-12-29;
`ISensorConfig.IsSensorChosen`): selecting its bank is a write while the firmware uses it, and HWiNFO has it switched off
on an ASUS board because of instabilities. On ChromeOS devices the start asks the controller which sensors it has. The read after the start leaves it out, and so does whoever wants all sensors:
the open tile designer, the live snapshot and the tile preview of the MCP server and `/ws/sensors` have no values of it
otherwise. `ISuperIO.Update` and `EmbeddedController` tell the demand whether the read succeeded
(`EndRead`): another program may hold the bus for a moment, which leaves the values; after 5 s without a read
(`StaleAfter`) they go. The row overlay keeps the last value of every other sensor through a gap; for the mainboard
`OverlayService` clears it, and `OverlayEntryAdapter` and `OSDController` (remote API) show "-", as an empty number becomes 0. Before, the overlay
showed the same six numbers as long as the bus was held. A controller that
does not take a byte in time ends the read at once, and the second time in a row it rests for 30 s, as all other sensors
wait for it: with the five retries of upstream one register took 19 s. A failed port is an error and not a zero (`TryReadPort`).

What must not wake it is a consumer that wants a few sensors and asks for all. The Info tab did
(`EvaluateAllSensors` had a setter for it, now gone) and thereby also read drives and performance counters while it
was visible. It leases the sensors behind its live values (`ISensorConfig.AcquireSensors`,
`InfoViewModel.GetLiveMetric`), as a tile design does. A lease keeps the poll running without an overlay
(`HasLeasedSensors`); its holder releases it while it shows nothing.

Of a chip only the groups needed are read (`SuperIoReadings`: voltages, temperatures, fans). Voltages follow the
poll (owner, 2026-12-29): a capture polls every 250 ms, and with an interval of 1 s it stored each voltage four
times and missed drops. Temperatures and fans are read at most once per second: they change slowly, and the
temperatures of an NCT6798D alone take about 50 registers of four port accesses each, while its voltages take 16.
Linux reads these chips every 1 to 1.5 s. An embedded controller is read at most every 2 s and only the registers
needed, a management controller (IPMI) every 5 s, both including voltages.

At the start `Motherboard.ReadOnce` reads each chip: which inputs of an unknown board have a sensor shows only
their value.

`WindowsEmbeddedControllerIO` spins for a short time before it sleeps: a sleep takes up to 15.6 ms, there are
several waits per register, and every other sensor waits meanwhile.

## Names, numbers, order

`MainboardSensorNames`: every name starts with "Mainboard ", because the tile designer takes "CPU…" and "GPU…" for
sensors of those devices, and is unique per sensor type on the board. Spellings are unified ("VRM MOS", "MOS" and
"VREG" are "VRM"); numbers printed on the board stay. The sort key is `kind_rank_number_chip_input` (temperatures,
fans, flow, voltages, currents, powers; in each what matters most first) and does not depend on how a name is
known: when an estimate becomes a table entry, the profile finds the sensor again by identifier and sort key.
Overlay labels drop the prefix or shorten it to "MB" (`SensorOverlayEntryFactory.GetMainboardGroupName`), since
entries with the same label share a row. `OverlayTemplateService` takes mainboard entries out before a template
searches: the templates look for parts of descriptions. In the lists the mainboard stands behind the drives
(`OverlayUtils.GetTypeSortOrder`; the sort keys of different types are independent of each other). A saved profile
gets new sensors sorted by key, a type it does not have yet behind the types that precede it
(`OverlayEntryProvider.GetSensorInsertIndex`), and keeps the user's order otherwise.

Where a sensor can be searched or chosen (`MainboardSensorListsTest` checks each of them):

- Overlay tab, "Add values": category Mainboard, by sort key, found by the words of the interface language.
- Sensor tab: last in the list, by sort key. It has no search and no column for the device, so the name says it.
- Tile designer and `cfx_list_tile_sources`: category "Mainboard" (`OverlayTelemetryService.HardwareCategory`), the
  chip as the device, by name as every source there. The designer knows the translated names and "motherboard"
  through `OverlayDesignSources`, and labels a tile as the row overlay does ("VRM").
- A tile stores the sensor by `SensorIdentifierHelper.BuildStableIdentifier`, which drops " (est.)": a tile keeps
  its sensor when a table confirms the estimate.

Code that looks for a part of a sensor name must leave out "Mainboard …": boards have a "CPU Package" and an
"iGPU" of their own. `SensorReport` sorts by "gpu" and "cpu" in the name and puts the mainboard behind all others,
`SessionSensorData2.CpuTemp` skips it.

## Which name an input gets

`MainboardSensorCatalog`, input by input:

1. The board is in the tables: its names and voltage dividers.
2. The chip tells: PECI and AMD TSI are the processor, PCH the chipset. The NCT668X report the source of every
   channel in 0x1A0 to 0x1BF (as in Linux' nct6683). The tables' default for these chips is the layout of MSI's
   firmware and is used for MSI only; ASRock has the same chips with another layout.
3. An estimate, marked "(est.)": most known boards of the maker with the same chipset (3 boards, 80 % agree), else
   with the same socket (3, 80 %), else all of the maker (10, 90 %) use the input this way. The votes come from the
   tables at run time, so an import improves them. The socket matters most: ASUS has the VRM on CPUTIN on AM5 (all
   seven named boards), ASRock on AUXTIN1 on AM4 only.
4. The name of the pin ("AUXTIN1") or a number. The pin TSENSOR is "Thermistor", as in the tables: a user took it for the
   header T_SENSOR of his ASUS board, which the embedded controller reads (issue 541).

Before the estimate comes what a user reported, see "Boards users reported".

Unknown boards only list temperatures that read 1 to 110 °C at the start, and voltages with a divider inside the
chip (3.3 V, standby, battery) plus the core voltage. "CPU Termination" is left out there: the tables have it with and
without a divider. A voltage the chip is not set up to measure is no sensor (`ISuperIO.IsVoltageMeasured`; the battery
monitor of an NCT6798D can be off). An input that only reads 0 at the start is one, as a fan or a graphics unit at rest:
a sensor that is missing once drops out of the profile of the user. The NCT6683D counts as foreign
firmware for MSI too: the tables have the NCT67xx layout for it, whose Vcore is the +12 V input of this chip. An unknown board's embedded controller is never read:
selecting its bank writes to it. So on ASUS a T_Sensor, water or VRM sensor of the controller needs an entry in the tables or
in `MainboardAdditions`.

`MainboardSensorEstimateTest` treats every known board as unknown. Share of right estimates on 2026-12-29:

| Maker, chips | Temperatures | Fans |
|---|---|---|
| Gigabyte, first chip | 98 % | 97 % |
| Gigabyte, second chip | 94 % | 96 % |
| ASUS, NCT679X | 95 % | 87 % |
| ASRock, NCT679X | 97 % (30 estimates) | 87 % |

The log has every input at the start: value, pin, name and why (`Mainboard: …`). A user's log is enough to
correct a name.

## Boards users reported

`MainboardAdditions` holds boards the tables do not have, since the import replaces the tables. An entry names a board of the
tables whose embedded controller has the same registers, which of its sensors this board has, too, and names of inputs
the other boards do not agree on. Its sensors are marked "(est.)" until the user has compared them; then the mark has to
go, for which there is no switch yet. `MainboardAdditionsTest` fails once the tables have the board.

| Board | Basis | Open |
|---|---|---|
| ROG MAXIMUS Z790 APEX ENCORE (NCT6798D, issue 541) | Screenshot beside HWiNFO, 2026-12-29: controller with VRM 42 °C and T_Sensor 29 °C, W_PUMP+ 4873 RPM | The registers 0x33 and 0x109 (as on all Z790 boards of the tables) and input 5 of the pump (as on the Dark Hero) are not confirmed. Vcore showed 1.248 V, HWiNFO 1.376 V; his log lines decide |

## Temperature of the Intel chipset

`IntelChipsetHardware` is one sensor, "Mainboard Chipset", from the chipset's own thermal sensor (owner, 2026-12-30). It
needs no monitoring chip and no table, so notebooks have it too, as their only mainboard sensor. `IntelPchThermal` reads it
through the PawnIO module IntelPCHThermal, one register without a write, and follows the same rules as the chips:
read only while evaluated, at most once per second. It is created last and takes the next free name, so a board
whose Super I/O chip or controller has a "Mainboard Chipset" keeps it and the new one is "#2".

The module knows the chipset by its PCI ID on bus 0. In 0.2.12: the 500, 600 and 700 series, several mobile ones and
many older ones. Missing: HM670 and WM690 (its pull request 184) and every chipset on another bus, seen on an
Arrow Lake-HX at 80:1f.0 (its issue 120), so probably Z890 and B860 as well. There the module does not load and no sensor is listed.
There are two routes, which `TryDecode` tells apart: the thermal device (half degrees from -50 °C) and the power
management registers (whole degrees, bit 9 is the valid bit). A register that reads all zeros or all ones at the start has no
sensor behind it.

Checked on 2026-12-30 on the development notebook (Core Ultra X7 358H, controller 8086:E402): route 2, 48 to 50 °C in the
desktop, at most 0.1 ms per read. Not compared with HWiNFO, and the older route is only tested against the documented
formula. Test: `IntelChipsetTest`.

## In the 2.0 service

The hardware code is the same (`sync-hardware-copy.py`), the switch is `LhmTelemetrySource.AreMainboardSensorsEnabled`. The
service reads a chip only while one of its sensors is asked for, so it needs no rule of its own for that. The live view of the
sensors page asks for every sensor; those with `SensorDescriptor.OnlyWhenChosen`, the embedded controller's, are left out
of that (`SensorHub.Acquire`) and show a value there only while the overlay or a capture has them read. `SensorIdentity` drops
"(est.)" from the names designs and captures find a sensor by, and `OverlaySources.LabelOf` is `GetMainboardGroupName`.

## Taking over new tables

The tables are LibreHardwareMonitor's, revision **c511dc8** (2026-12-28), with the 884 Gigabyte boards its pull
request 2718 read from their BIOSes. The author announced MSI next. `scripts/Update-MainboardTables.ps1 -Upstream
<checkout>` replaces `Identification.cs`, `Model.cs`, `Manufacturer.cs`, `MainboardSensorTables.cs` and
`Lpc/EC/EmbeddedController.Boards.cs`; never edit those. It stops when upstream changed the code around the tables.
Then run the tests in `CapFrameX.Test/Sensor/Mainboard` (`EveryBoardHasUniqueNumberedNames` prints all names) and
note the revision here.

The chip classes, `LpcIO` and `KernelDriver/` are upstream's of the same revision, changed by hand: fan control,
GPIO and the Gigabyte fan controller are gone, `Update` takes the groups to read. A new chip or a fix there is a
merge. CapFrameX writes to a chip only to reach its registers (configuration mode, bank, I/O space lock, bridge
IT8883) and to start a hardware monitor that is switched off (NCT6701D, NCT668X). Upstream also sets five
channels of the NCT668X to the chip's supplies; here such a channel is read only if the firmware set it so.

Detection needs upstream's state of 2026-12-27 or later: before its pull request 2659, probing port 0x4E could hide
the second ITE chip of Gigabyte's AM5 boards from every program until the next boot.

Compared with HWiNFO on one real board on 2026-12-29 (ASUS ROG STRIX Z790-A GAMING WIFI D4, NCT6798D, not in the
tables): System, chipset, CPU fan, 3.3 V, AVCC and standby agree. "CPU #2 (est.)" is CPUTIN; HWiNFO lists neither AUXTIN1
to 4 nor TSENSOR, probably open headers. On a second board (issue 541, see above) System
and chipset agree. Everything else has only been simulated:

- `SimulatedNct6798D`: one chip down to the port accesses (`MainboardSensorDemandTest`).
- `SimulatedSuperIoBoard`: chips by their registers behind 0x2E and 0x4E, with the bridge IT8883 and the banks of
  ITE (`MainboardChipsTest`: IT8689E, IT8792E, NCT6686D, NCT6687D, from the detection to the value).
- `EmbeddedControllerTest`: the protocol of the ACPI controller, its banks and every board of the tables.

Without a test: NCT6701D and the other register maps of `Nct677X`, Fintek, Winbond, the controller of Framework
laptops, and the driver modules in `PawnIo/`, which only real hardware can check.
