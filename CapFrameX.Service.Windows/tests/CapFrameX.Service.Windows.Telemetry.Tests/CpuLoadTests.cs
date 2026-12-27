using System.Runtime.InteropServices;
using CapFrameX.Service.Monitoring.Hardware;
using CapFrameX.Service.Monitoring.Hardware.Cpu;

namespace CapFrameX.Service.Windows.Telemetry.Tests;

/// <summary>The load of the processor and its threads, as in 1.9.4 (<c>CpuLoadTest</c>).</summary>
public sealed class CpuLoadTests : IDisposable
{
    public CpuLoadTests() => OpCode.Open();

    public void Dispose() => OpCode.Close();

    /// <summary>
    /// Two threads of eight at 100 % are 25 % of the processor, whatever the others do. The total read 0 % now and then,
    /// because Windows counts the time of a sleeping thread late.
    /// </summary>
    [Fact]
    public void The_total_is_never_below_the_busy_threads_and_matches_Windows_on_average()
    {
        var threadCount = Math.Min(Environment.ProcessorCount, 64);
        var busyCount = Math.Max(1, threadCount / 4);
        var load = new CpuLoad([.. Enumerable.Range(0, threadCount).Select(thread => new[] { CpuId.Get(0, thread) })]);
        var totals = new List<double>();
        var busy = new List<double>();
        double windowsLoad;

        using var stop = new CancellationTokenSource();
        Thread[] workers = [.. Enumerable.Range(0, busyCount).Select(thread => KeepBusy(thread, stop.Token))];

        try
        {
            Thread.Sleep(200);
            load.Update();
            GetSystemTimes(out var idleAtStart, out var kernelAtStart, out var userAtStart);

            for (var i = 0; i < 60; i++)
            {
                Thread.Sleep(50);
                load.Update();
                totals.Add(load.GetTotalLoad());
                busy.Add(Enumerable.Range(0, busyCount).Min(load.GetThreadLoad));
            }

            GetSystemTimes(out var idle, out var kernel, out var user);
            windowsLoad = 100 * (1 - (double)(idle - idleAtStart) / (kernel - kernelAtStart + user - userAtStart));
        }
        finally
        {
            stop.Cancel();
            Array.ForEach(workers, worker => worker.Join());
        }

        var share = 100d * busyCount / threadCount;
        Assert.InRange(busy.Min(), 98, 100);
        Assert.True(totals.Min() >= share - 1, $"{totals.Count(total => total < share - 1)} of {totals.Count} totals below {share} %");
        Assert.InRange(totals.Average(), windowsLoad - 5, windowsLoad + 5);
    }

    [Theory]
    [InlineData(2_500_000, 0d)]
    [InlineData(1_250_000, 50d)]
    [InlineData(0, 100d)]
    [InlineData(2_500_100, 0d)] // idle for longer than the clock says
    public void The_load_is_the_time_a_thread_was_not_idle(long idleTime, double expected) =>
        Assert.Equal(expected, CpuLoad.GetLoad(idleTime, elapsedTime: 2_500_000));

    private static Thread KeepBusy(int processor, CancellationToken stop)
    {
        var worker = new Thread(() =>
        {
            SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)(1UL << processor));

            while (!stop.IsCancellationRequested)
            {
                Thread.SpinWait(100);
            }
        })
        { IsBackground = true };

        worker.Start();

        return worker;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);
}
