---
paths:
  - "source/LibreHardwareMonitorLib/Hardware/Cpu/IntelCpu.cs"
  - "source/CapFrameX.Test/Sensor/IntelCoreClockReadingTest.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Cpu/IntelCpu.cs"
---

# Intel core clocks

`IntelCpu.UpdateCoreClocks` moves the reading thread to every core and takes its current ratio from
IA32_PERF_STATUS (0x198). It runs only while somebody wants a clock of a core, "CPU Max", the maximum of a
core type or an effective clock (`ShouldEvaluateCoreClocks`); an effective clock is limited to 1.12 times the
clock of its core, so both have to be of the same moment. The bus clock is the frequency of the time stamp
counter divided by the base ratio. It needs no core, and neither do the ring, memory and fabric clocks.

**One wait for all cores.** Before the first core the method waits a millisecond, so that the clocks are not
those to which the reads just before woke the cores. Until 2026-12-31 the wait stood inside the loop, once per
core and whether a clock was wanted or not. Without a finer timer Windows makes 15.6 ms of a millisecond, which
is 250 ms with 16 cores for every reading of any sensor of the processor, its load and temperature included. At
the default polling interval of 250 ms every second reading was missed, in captures as well. Never put a wait
into a loop over the cores.

Measured with administrator rights on a Core Ultra X7 358H (16 cores, 134 sensors) on 2026-12-31, one update of
the processor: 250 ms before, whatever was wanted; now 0.2 to 2.4 ms without a clock and 18 to 20 ms with the
clocks or everything. With one wait per core, one for all and none, the clocks did not differ by more than they
scatter (11 rounds each with 0, 2, 6 and 16 busy threads, while other work ran on the PC), so the wait is a
precaution and not a proven need.

The wait per core came with the first clocks of Open Hardware Monitor (`f10c7cb5`, 2010-02-14), whose commit
gives no reason, and LibreHardwareMonitor still has it. `Amd0FCpu` waits per core too, but such a processor has
few of them. `Amd10Cpu` does as well; `CpuGroup` does not create it.

Tests: `IntelCoreClockReadingTest`, which puts a processor together without a driver and counts the time of 256
cores.
