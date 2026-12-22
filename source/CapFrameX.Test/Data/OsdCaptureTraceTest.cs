using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using CapFrameX.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Data
{
    [TestClass]
    public class OsdCaptureTraceTest
    {
        private const int Capacity = 1 << 18;
        private const int EventBytes = 40;
        private const long Zero = 5000000000;
        private readonly int _pid = Random.Shared.Next(1000000000, int.MaxValue);
        private readonly string _directory = Path.Combine(Path.GetTempPath(), $"cfx-trace-test-{Guid.NewGuid():N}");

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }

        private MemoryMappedFile CreateMap()
        {
            var map = MemoryMappedFile.CreateNew($@"Local\CapFrameX.OsdTrace.v1.{_pid}", 64 + Capacity * EventBytes);
            using var view = map.CreateViewAccessor();
            view.Write(8, Stopwatch.Frequency);
            view.Write(16, _pid);
            view.Write(20, Capacity);
            view.Write(24, EventBytes);
            view.Write(28, 0x31584643);
            return map;
        }

        private static void Put(MemoryMappedViewAccessor view, long ticket, long start, long end, uint kind,
            ulong detail = 0x1234567887654321UL)
        {
            long offset = 64 + (ticket - 1) % Capacity * EventBytes;
            view.Write(offset + 8, start);
            view.Write(offset + 16, end);
            view.Write(offset + 24, detail);
            view.Write(offset + 32, kind);
            view.Write(offset + 36, 45u);
            view.Write(offset, ticket);
            view.Write(0, ticket);
        }

        [TestMethod]
        public void DisabledOrIncompatibleHookDoesNotAttach()
        {
            Assert.IsNull(OsdCaptureTrace.TryAttach(_pid, NullLogger.Instance));
            using var map = CreateMap();
            using var view = map.CreateViewAccessor();
            view.Write(24, 32);
            Assert.IsNull(OsdCaptureTrace.TryAttach(_pid, NullLogger.Instance));
        }

        [TestMethod]
        public void ExportKeepsOverlappingIntervalsAcrossWrapAndGameExit()
        {
            var map = CreateMap();
            var view = map.CreateViewAccessor();
            view.Write(0, (long)Capacity - 2);
            using var trace = OsdCaptureTrace.TryAttach(_pid, NullLogger.Instance);
            Assert.IsNotNull(trace);
            long ms = Stopwatch.Frequency / 1000;
            using (map)
            using (view)
            {
                Put(view, Capacity - 1, Zero - ms, Zero - 1, 1);
                Put(view, Capacity, Zero + ms, Zero + 2 * ms, 11);
                Put(view, Capacity + 1, Zero, Zero + 3 * ms, 1);
                Put(view, Capacity + 2, Zero + 4 * ms, Zero + 6 * ms, 17);
                Put(view, Capacity + 3, Zero + 6 * ms, Zero + 7 * ms, 2);
            }
            const string hash = "ABCDEF0123456789ABCDEF0123456789ABCDEF01";
            trace.Export((double)Zero / Stopwatch.Frequency, Zero + 5 * ms, _directory, NullLogger.Instance, hash);
            var lines = File.ReadAllLines(Path.Combine(_directory, $"cfx_trace_{_pid}_{Zero}_{hash}.csv"));
            Assert.AreEqual(4, lines.Length);
            StringAssert.StartsWith(lines[1], $"{Capacity + 1},45,Hook,{0x1234567887654321UL},");
            StringAssert.Contains(lines[1], ",0.000000,");
            StringAssert.Contains(lines[2], ",Upload11,");
            StringAssert.Contains(lines[3], ",PanelFrozen,");
            StringAssert.EndsWith(lines[3], $",{Zero},{Stopwatch.Frequency},0");
        }

        [TestMethod]
        public void ExportNamesPreBackupEventsAndKeepsBothMetricsChecks()
        {
            using var map = CreateMap();
            using var view = map.CreateViewAccessor();
            using var trace = OsdCaptureTrace.TryAttach(_pid, NullLogger.Instance);
            Assert.IsNotNull(trace);
            var phases = new (uint Kind, string Name, ulong Detail)[]
            {
                (20, "VisibilityCheck", 0), (21, "RendererSelection", 0),
                (22, "D3D11Resources", 0), (23, "ColorInfo", 0),
                (25, "MetricsCheck", 1), (24, "FrameDrain", 128),
                (25, "MetricsCheck", 2), (26, "DesignFeed", 0),
                (18, "D3D11StateBackup", 42), (19, "D3D11StateRestore", 42)
            };
            for (int i = 0; i < phases.Length; i++)
            {
                Put(view, i + 1, Zero + i * 10, Zero + i * 10 + 5, phases[i].Kind, phases[i].Detail);
            }
            trace.Export((double)Zero / Stopwatch.Frequency, Zero + 100, _directory, NullLogger.Instance);
            var lines = File.ReadAllLines(Directory.GetFiles(_directory).Single());
            Assert.AreEqual(phases.Length + 1, lines.Length);
            for (int i = 0; i < phases.Length; i++)
            {
                StringAssert.StartsWith(lines[i + 1], $"{i + 1},45,{phases[i].Name},{phases[i].Detail},");
            }
        }

        [TestMethod]
        public void ExportSeparatesD3D11StateIntervalsInsideNoDrawHook()
        {
            using var map = CreateMap();
            using var view = map.CreateViewAccessor();
            using var trace = OsdCaptureTrace.TryAttach(_pid, NullLogger.Instance);
            Assert.IsNotNull(trace);
            Put(view, 1, Zero + 10, Zero + 20, 18);
            Put(view, 2, Zero + 30, Zero + 55, 19);
            Put(view, 3, Zero, Zero + 60, 2);
            trace.Export((double)Zero / Stopwatch.Frequency, Zero + 70, _directory, NullLogger.Instance);
            var lines = File.ReadAllLines(Directory.GetFiles(_directory).Single());
            Assert.AreEqual(4, lines.Length);
            StringAssert.StartsWith(lines[1], "3,45,HookNoDraw,");
            StringAssert.StartsWith(lines[2], $"1,45,D3D11StateBackup,{0x1234567887654321UL},{Zero + 10},{Zero + 20},");
            StringAssert.StartsWith(lines[3], $"2,45,D3D11StateRestore,{0x1234567887654321UL},{Zero + 30},{Zero + 55},");
        }

        [TestMethod]
        public void OverflowExportsOnlyTheLastLapAndReportsMissingTickets()
        {
            using var map = CreateMap();
            using var view = map.CreateViewAccessor();
            using var trace = OsdCaptureTrace.TryAttach(_pid, NullLogger.Instance);
            Assert.IsNotNull(trace);
            Put(view, 1, Zero, Zero + 1, 1);
            Put(view, Capacity + 1, Zero + 1, Zero + 3, 16);
            trace.Export((double)Zero / Stopwatch.Frequency, Zero + 4, _directory, NullLogger.Instance);
            var lines = File.ReadAllLines(Directory.GetFiles(_directory).Single());
            Assert.AreEqual(2, lines.Length);
            StringAssert.Contains(lines[1], ",DesignApply,");
            StringAssert.EndsWith(lines[1], $",{Capacity}");
        }

        [TestMethod]
        public void BusyAndStaleSlotsAreNeverExportedAndLossIsVisible()
        {
            using var map = CreateMap();
            using var view = map.CreateViewAccessor();
            using var trace = OsdCaptureTrace.TryAttach(_pid, NullLogger.Instance);
            Assert.IsNotNull(trace);
            Put(view, 1, Zero, Zero + 1, 1);
            Put(view, 2, Zero, Zero + 2, 1);
            Put(view, 3, Zero, Zero + 3, 10);
            view.Write(64, -1L);
            view.Write(64 + EventBytes, 2L + Capacity);
            trace.Export((double)Zero / Stopwatch.Frequency, Zero + 4, _directory, NullLogger.Instance);
            var lines = File.ReadAllLines(Directory.GetFiles(_directory).Single());
            Assert.AreEqual(2, lines.Length);
            StringAssert.Contains(lines[1], ",PanelPublish,");
            StringAssert.EndsWith(lines[1], ",2");
            // A failed sidecar write must neither replace a trace nor fail a capture.
            trace.Export((double)Zero / Stopwatch.Frequency, Zero + 3, _directory, NullLogger.Instance);
            CollectionAssert.AreEqual(lines, File.ReadAllLines(Directory.GetFiles(_directory).Single()));
        }
    }
}
