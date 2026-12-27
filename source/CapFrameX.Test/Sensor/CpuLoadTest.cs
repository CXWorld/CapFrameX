using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Cpu;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace CapFrameX.Test.Sensor
{
    [TestClass]
    public class CpuLoadTest
    {
        [ClassInitialize]
        public static void OpenOpCode(TestContext _) => OpCode.Open();

        [ClassCleanup]
        public static void CloseOpCode() => OpCode.Close();

        // Two threads of eight at 100 % are 25 % of the processor, whatever the others do. The total read 0 %
        // now and then, because Windows counts the time of a sleeping thread late.
        [TestMethod]
        public void TotalLoad_IsNeverBelowTheBusyThreadsAndMatchesWindowsOnAverage()
        {
            int threadCount = Math.Min(Environment.ProcessorCount, 64);
            int busyCount = Math.Max(1, threadCount / 4);
            var load = new CpuLoad(Enumerable.Range(0, threadCount).Select(thread => new[] { CpuId.Get(0, thread) }).ToArray());
            var totals = new List<double>();
            var busy = new List<double>();
            double windowsLoad;

            using var stop = new CancellationTokenSource();
            Thread[] workers = Enumerable.Range(0, busyCount).Select(thread => KeepBusy(thread, stop.Token)).ToArray();
            try
            {
                Thread.Sleep(200);
                load.Update();
                GetSystemTimes(out long idleAtStart, out long kernelAtStart, out long userAtStart);
                for (int i = 0; i < 60; i++)
                {
                    Thread.Sleep(50);
                    load.Update();
                    totals.Add(load.GetTotalLoad());
                    busy.Add(Enumerable.Range(0, busyCount).Min(load.GetThreadLoad));
                }

                GetSystemTimes(out long idle, out long kernel, out long user);
                windowsLoad = 100 * (1 - (double)(idle - idleAtStart) / (kernel - kernelAtStart + user - userAtStart));
            }
            finally
            {
                stop.Cancel();
                Array.ForEach(workers, worker => worker.Join());
            }

            Assert.AreEqual(100d, busy.Min(), 2d, "busy threads");
            double share = 100d * busyCount / threadCount;
            Assert.IsGreaterThanOrEqualTo(share - 1, totals.Min(), $"{totals.Count(total => total < share - 1)} of {totals.Count} totals below {share} %");
            Assert.AreEqual(windowsLoad, totals.Average(), 5d, "mean of the totals");
        }

        [TestMethod]
        [DataRow(2_500_000, 0d)]
        [DataRow(1_250_000, 50d)]
        [DataRow(0, 100d)]
        [DataRow(2_500_100, 0d, DisplayName = "Idle for longer than the clock says")]
        public void GetLoad_IsTheTimeAThreadWasNotIdle(long idleTime, double expected)
        {
            Assert.AreEqual(expected, CpuLoad.GetLoad(idleTime, elapsedTime: 2_500_000));
        }

        private static Thread KeepBusy(int processor, CancellationToken stop)
        {
            var worker = new Thread(() =>
            {
                SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)(1UL << processor));
                while (!stop.IsCancellationRequested)
                    Thread.SpinWait(100);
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
}
