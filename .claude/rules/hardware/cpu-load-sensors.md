---
paths:
  - "source/LibreHardwareMonitorLib/Hardware/Cpu/CpuLoad.cs"
  - "source/LibreHardwareMonitorLib/Hardware/Cpu/GenericCpu.cs"
  - "source/CapFrameX.Test/Sensor/CpuLoadTest.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Cpu/CpuLoad.cs"
---

# CPU load sensors

`CpuLoad` feeds "CPU Total", "CPU Max" and the load of every core and thread, for all processor brands. The
load of a thread is the share of the elapsed time it was not idle, and the total is the mean of the threads:
idle time from `SystemProcessorIdleInformation`, elapsed time from `QueryUnbiasedInterruptTimePrecise`. The
frequency of the processor plays no part.

Do not divide by the kernel and user times of `SystemProcessorPerformanceInformation`. Windows brings them up
to date late for a processor that sleeps, while the idle times are current. From 1.9.2 until 2026-12-26 the
two were mixed: the idle time of a sleeping thread came to as much as eight times its total time, and "CPU
Total" read too low or 0 %. In 37 records 249 samples were exactly 0. The false zeros stay in old records, so their
minimum "CPU Total" does not compare with new ones; the averages differ by less than about one point.
Taking idle, kernel and user times all from the second source is right over seconds, but it moves in steps of
15.6 ms and was off by up to 25 points for one thread in a sample of 250 ms.

Measured on one processor, an i3-13100F with Windows 11: against the cycle counters of the idle threads, the
total was 0.06 to 0.3 points high. Not tested: Windows 10, hybrid and AMD processors, the first sample after a
standby.

The query covers only the processor group of the calling thread, at most 64 threads. More need
`NtQuerySystemInformationEx`.

Tests: `CpuLoadTest`, which keeps a quarter of the threads busy and compares the mean with `GetSystemTimes`.
