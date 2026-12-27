// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Linq;
using System.Runtime.InteropServices;
using CapFrameX.Service.Monitoring.Interop;

namespace CapFrameX.Service.Monitoring.Hardware.Cpu;

internal class CpuLoad
{
    // 10 ms in units of 100 ns
    private const long MinimumElapsedTime = 100_000;

    private readonly int[] _threads;
    private readonly double[] _threadLoads;
    private long[] _idleTimes;
    private long _time;
    private double _totalLoad;

    public CpuLoad(CpuId[][] cpuid)
    {
        _threads = cpuid.SelectMany(core => core).Select(thread => thread.Thread).ToArray();
        _threadLoads = new double[_threads.Length];
        IsAvailable = TryGetTimes(out _idleTimes, out _time);
    }

    public bool IsAvailable { get; }

    public double GetTotalLoad()
    {
        return _totalLoad;
    }

    public double GetThreadLoad(int thread)
    {
        return thread < _threadLoads.Length ? _threadLoads[thread] : 0;
    }

    public void Update()
    {
        if (!IsAvailable || !TryGetTimes(out long[] idleTimes, out long time) || time - _time < MinimumElapsedTime)
            return;

        double sum = 0;
        int count = 0;
        foreach (int thread in _threads)
        {
            if (thread >= idleTimes.Length || thread >= _idleTimes.Length)
                continue;

            double load = GetLoad(idleTimes[thread] - _idleTimes[thread], time - _time);
            if (thread < _threadLoads.Length)
                _threadLoads[thread] = load;

            sum += load;
            count++;
        }

        _totalLoad = count > 0 ? sum / count : 0;
        _idleTimes = idleTimes;
        _time = time;
    }

    internal static double GetLoad(long idleTime, long elapsedTime)
    {
        return Math.Clamp(1 - (double)idleTime / elapsedTime, 0, 1) * 100;
    }

    /// <summary>
    /// The idle time of every thread and the time it was read at. The idle times are up to date also for a thread
    /// that sleeps. The kernel and user times of Windows are not: divided by those, a thread was idle for more than
    /// 100 % and pulled the total down to 0. The clock does not count standby.
    /// </summary>
    private static bool TryGetTimes(out long[] idleTimes, out long time)
    {
        var information = new NtDll.SYSTEM_PROCESSOR_IDLE_INFORMATION[64];
        int size = Marshal.SizeOf<NtDll.SYSTEM_PROCESSOR_IDLE_INFORMATION>();
        int status = NtDll.NtQuerySystemInformation(NtDll.SYSTEM_INFORMATION_CLASS.SystemProcessorIdleInformation,
            information, information.Length * size, out int returnedSize);
        QueryUnbiasedInterruptTimePrecise(out time);

        idleTimes = status == 0 ? information.Take(returnedSize / size).Select(thread => thread.IdleTime).ToArray() : null;
        return idleTimes?.Length > 0;
    }

    [DllImport("api-ms-win-core-realtime-l1-1-1.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void QueryUnbiasedInterruptTimePrecise(out long time);
}
