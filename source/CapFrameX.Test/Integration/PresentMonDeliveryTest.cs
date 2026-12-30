using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.PMD;
using CapFrameX.Contracts.Sensor;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.OSD.Integration;
using CapFrameX.PMD.Benchlab;
using CapFrameX.PMD.Powenetics;
using CapFrameX.PresentMonInterface;
using CapFrameX.Sensor;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Test.Mocks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json.Linq;
using Prism.Events;

namespace CapFrameX.Test.Integration
{
    /// <summary>
    /// What a tile design shows while PresentMon delivers its rows late: the real services from the frame stream to the
    /// metrics JSON both CapFrameX renderers draw from (a null there is the dash in the tile), behind them
    /// <see cref="PresentMonSimulation"/>. No PresentMon, no administrator rights, no real waiting, so these tests run
    /// with the unit tests and not in the category "Integration".
    /// </summary>
    [TestClass]
    public class PresentMonDeliveryTest
    {
        private static readonly string[] FrameKeys = { "fpsCurrent", "frametimeCurrent", "displayTime", "fps", "fps1pctLow", "processName" };
        private const string HardwareKey = "cpuLoad";

        [TestMethod]
        public void TheSimulationDeliversItsRowsAsPresentMonDoes()
        {
            using var steady = new PresentMonSimulation();
            steady.Run(Seconds(20));
            Assert.IsTrue(LongestSilence(steady) <= Seconds(1.1), "Undisturbed, the waves are at most 1.1 s apart.");

            var silences = new List<TimeSpan>();
            for (int phase = 0; phase < 10; phase++)
            {
                using var simulation = new PresentMonSimulation();
                simulation.Run(Seconds(5 + phase / 10d));
                simulation.HangPresent();
                simulation.Run(Seconds(7 - phase / 10d));
                silences.Add(LongestSilence(simulation));
                Assert.AreEqual(12 * 60, simulation.Delivered.Count + simulation.HeldBack, 1, "No frame gets lost.");
                Assert.AreEqual(1000d / 60, simulation.Delivered.Max(present => present.Frametime), 0.001,
                    "The rows show the steady game that it was.");
            }
            Assert.IsTrue(silences.Min() >= Seconds(1.9) && silences.Max() <= Seconds(3.1),
                $"A hanging present holds the rows back for 2 to 3 s, not {silences.Min()} to {silences.Max()}.");
        }

        [TestMethod]
        [DataRow(500)]
        [DataRow(1000)]
        [DataRow(2000)] // the longest refresh period of the overlay
        public void RowsPresentMonHoldsBackLeaveEveryTileItsValue(int refreshPeriodMs)
        {
            using var overlay = new TileOverlay(refreshPeriodMs);
            overlay.Play(Seconds(5));
            // A hanging present every 6 s, each time at another moment between two waves and two refreshes.
            for (int hang = 0; hang < 10; hang++)
            {
                overlay.PresentMon.HangPresent();
                overlay.Play(Seconds(6.1));
            }

            overlay.AssertNoDash(FrameKeys.Append(HardwareKey));
            foreach (var shown in overlay.Shown)
                Assert.AreEqual(60, (double)shown.Metrics["fpsCurrent"], 0.1, $"The game ran at 60 fps all the time, also at {shown.Time}.");
        }

        [TestMethod]
        public void APresentMonShortOfProcessorTimeLeavesEveryTileItsValue()
        {
            // Waves of 2 s instead of one: with a hanging present the rows then stay away for 4 s, about as long as the
            // latest rows seen from the real PresentMon (4.1 s on 2026-12-27).
            using var overlay = new TileOverlay();
            overlay.PresentMon.WaveInterval = Seconds(2);
            overlay.Play(Seconds(5));
            for (int hang = 0; hang < 10; hang++)
            {
                overlay.PresentMon.HangPresent();
                overlay.Play(Seconds(8.2));
            }
            Assert.AreEqual(Seconds(4), LongestSilence(overlay.PresentMon));
            overlay.AssertNoDash(FrameKeys);
        }

        [TestMethod]
        public void LateRowsContinueTheMetricWindow()
        {
            using var overlay = new TileOverlay();
            overlay.PresentMon.Frametime = 50;
            overlay.Play(Seconds(5));
            overlay.PresentMon.Frametime = 10;
            overlay.Play(Seconds(5));
            overlay.PresentMon.HangPresent();
            overlay.Play(Seconds(6));

            Assert.IsTrue(LongestSilence(overlay.PresentMon) > Seconds(2));
            // 16 s: every frame is inside the window of 20 s, also those before the late rows. The metric stream takes
            // the first row for the header.
            var frametimes = overlay.PresentMon.Delivered.Skip(1).Select(present => present.Frametime).ToList();
            overlay.AssertWindow(frametimes);
            Assert.IsTrue(overlay.Metrics.GetOnlineFpsMetricValue(EMetric.OnePercentLowAverage) < 21,
                "The slow frames before the late rows still count as the 1 % low.");
        }

        [TestMethod]
        public void APauseOfTheGameStartsANewMetricWindow()
        {
            using var overlay = new TileOverlay();
            overlay.PresentMon.Frametime = 50;
            overlay.Play(Seconds(5));
            overlay.PresentMon.PauseGame();
            overlay.Play(Seconds(3));
            overlay.PresentMon.ResumeGame();
            overlay.PresentMon.Frametime = 10;
            overlay.Play(Seconds(5));

            overlay.AssertNoDash(FrameKeys);
            var frametimes = overlay.PresentMon.Delivered.Select(present => present.Frametime).ToList();
            int resumed = frametimes.FindIndex(frametime => frametime > 2000);
            Assert.IsTrue(resumed > 0, "The first frame after the pause is as long as the pause.");
            overlay.AssertWindow(frametimes.Skip(resumed));
        }

        [TestMethod]
        public void AGameThatStopsPresentingLosesItsValuesAfterTheHoldTime()
        {
            using var overlay = new TileOverlay(refreshPeriodMs: 500);
            overlay.Play(Seconds(5));
            var last = overlay.PresentMon.Clock.Elapsed;
            overlay.PresentMon.PauseGame();
            overlay.Play(Seconds(10));

            var hold = OnlineFrameTelemetrySnapshot.HoldTime;
            foreach (var shown in overlay.Shown)
            {
                bool held = shown.Time - last <= hold;
                foreach (string key in FrameKeys)
                    // One refresh and one heartbeat may pass before the tiles show it.
                    if (held || shown.Time - last > hold + Seconds(1))
                        Assert.AreEqual(!held, TileOverlay.IsDash(shown.Metrics[key]), $"{key}, {shown.Time - last} after the last frame");
                Assert.IsFalse(TileOverlay.IsDash(shown.Metrics[HardwareKey]), "The hardware is still there.");
            }
            Assert.IsNull(overlay.Metrics.GetOnlinePresentMode());
        }

        [TestMethod]
        public void AnotherTargetNeverShowsTheHeldValuesOfTheOneBefore()
        {
            using var overlay = new TileOverlay();
            overlay.Play(Seconds(5));
            overlay.PresentMon.HangPresent();
            overlay.Play(Seconds(1));
            int before = overlay.Shown.Count;
            overlay.SelectTarget("other", 43);
            overlay.Play(Seconds(6)); // the held rows of the first game arrive meanwhile

            Assert.IsTrue(overlay.Shown.Count > before + 5);
            foreach (var shown in overlay.Shown.Skip(before))
            {
                foreach (string key in FrameKeys)
                    Assert.IsTrue(TileOverlay.IsDash(shown.Metrics[key]), $"{key} at {shown.Time}");
                Assert.IsFalse(TileOverlay.IsDash(shown.Metrics[HardwareKey]), "The hardware does not belong to the game.");
            }
        }

        [TestMethod]
        public void ASlowSensorPollLeavesTheFrameValuesAsLongAsLateRowsDo()
        {
            using var overlay = new TileOverlay();
            overlay.Play(Seconds(5));
            var last = overlay.Shown.Last(shown => shown.FromPoll).Time;
            overlay.SensorsPoll = false; // the poll runs at the lowest priority and takes its time beside a game
            overlay.Play(Seconds(10));

            var hold = OnlineFrameTelemetrySnapshot.HoldTime;
            foreach (var shown in overlay.Shown.Where(shown => shown.Time > last))
            {
                foreach (string key in FrameKeys)
                    Assert.AreEqual(shown.Time - last > hold, TileOverlay.IsDash(shown.Metrics[key]), $"{key}, {shown.Time - last} after the last poll");
                Assert.IsFalse(TileOverlay.IsDash(shown.Metrics[HardwareKey]), "The last completed poll stays valid until the next one.");
            }
            overlay.SensorsPoll = true;
            overlay.Play(Seconds(2));
            Assert.IsFalse(FrameKeys.Any(key => TileOverlay.IsDash(overlay.Shown.Last().Metrics[key])));
        }

        [TestMethod]
        public void LateRowsKeepThePresentMode()
        {
            // An entry of its own that every renderer shows: "N/A" there, not a dash.
            using var overlay = new TileOverlay();
            overlay.Play(Seconds(5));
            overlay.PresentMon.HangPresent();
            overlay.Play(Seconds(5), () => Assert.AreEqual("Hardware: Independent Flip", overlay.Metrics.GetOnlinePresentMode()));
            Assert.IsTrue(LongestSilence(overlay.PresentMon) > Seconds(2));
        }

        private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

        private static TimeSpan LongestSilence(PresentMonSimulation simulation)
        {
            var arrivals = simulation.Delivered.Select(present => present.Arrival).Distinct().ToArray();
            return arrivals.Zip(arrivals.Skip(1), (first, second) => second - first).Max();
        }

        /// <summary>An active tile design on the simulated PresentMon and a sensor poll in its rhythm.</summary>
        private sealed class TileOverlay : IDisposable
        {
            private readonly string _folder = Path.Combine(Path.GetTempPath(), "CapFrameX-presentmon-delivery-tests", Guid.NewGuid().ToString("N"));
            private readonly Subject<(string key, object value)> _changes = new Subject<(string, object)>();
            private readonly Subject<(DateTime, Dictionary<ISensorEntry, float>)> _polls = new Subject<(DateTime, Dictionary<ISensorEntry, float>)>();
            private readonly Subject<int> _processIds = new Subject<int>();
            private readonly Subject<long> _heartbeat = new Subject<long>();
            private readonly EventAggregator _events = new EventAggregator();
            private readonly SemaphoreSlim _published = new SemaphoreSlim(0);
            private readonly FrametimeStatisticProvider _statistics;
            private readonly OverlayTelemetryService _telemetry;
            private readonly OverlayDesignRuntimePublisher _publisher;
            private readonly IDisposable _subscription;
            private readonly TimeSpan _refreshPeriod;
            private readonly List<(TimeSpan Time, bool FromPoll, JObject Metrics)> _shown = new List<(TimeSpan, bool, JObject)>();
            private readonly ISensorEntry _cpuLoad = new SensorEntry
            {
                Identifier = "/cpu/load/0", Name = "CPU Total", HardwareType = "Cpu", SensorType = "Load", HardwareName = "CPU"
            };
            private TimeSpan _nextRefresh;
            private TimeSpan _nextHeartbeat = TimeSpan.FromMilliseconds(500);

            public TileOverlay(int refreshPeriodMs = 1000)
            {
                _refreshPeriod = TimeSpan.FromMilliseconds(refreshPeriodMs);
                // Not at the moment of a wave: right before one, the rows are as old as they get.
                _nextRefresh = _refreshPeriod - TimeSpan.FromMilliseconds(100);

                var configuration = new Mock<IAppConfiguration>();
                configuration.SetupAllProperties();
                configuration.SetupGet(config => config.OnValueChanged).Returns(_changes);
                configuration.Object.IsOverlayActive = true;
                configuration.Object.EnableHookFreeOverlay = true;
                configuration.Object.FpsValuesRoundingDigits = 2;
                _statistics = new FrametimeStatisticProvider(Mock.Of<IFrametimeStatisticProviderOptions>(options => options.FpsValuesRoundingDigits == 2));

                var powenetics = new Mock<IPoweneticsService>();
                powenetics.SetupGet(service => service.PmdStatusStream).Returns(Observable.Never<EPmdDriverStatus>());
                var benchlab = new Mock<IBenchlabService>();
                benchlab.SetupGet(service => service.PmdServiceStatusStream).Returns(Observable.Never<EPmdServiceStatus>());
                Metrics = new OnlineMetricService(_statistics, PresentMon.CaptureService, _events, Mock.Of<IOverlayEntryCore>(),
                    powenetics.Object, benchlab.Object, configuration.Object, PresentMon.Clock, ImmediateScheduler.Instance);

                var sensors = new Mock<ISensorService>();
                sensors.Setup(service => service.GetSensorEntries()).ReturnsAsync(new[] { _cpuLoad });
                sensors.SetupGet(service => service.SensorSnapshotStream).Returns(_polls);
                _telemetry = new OverlayTelemetryService(PresentMon.Clock, sensors.Object, Mock.Of<ISensorConfig>(), Metrics);

                var store = new OverlayDesignProfileStore(_folder, OverlayRuntimeDesign.Canonicalize);
                var profile = store.Create("Tiles", Scene(FrameKeys.Append(HardwareKey)));
                Design = new OverlayDesignService(_folder, configuration.Object);
                Design.Activate(profile.Id);
                Assert.IsTrue(Design.IsEnabled, Design.Status);

                _publisher = new OverlayDesignRuntimePublisher(Design, _telemetry, configuration.Object, _processIds, null,
                    _ => true, () => throw new InvalidOperationException("The hook-free window needs no channel."), _heartbeat, PresentMon.Clock);
                // Behind the publisher: when this one gets a snapshot, the publisher has published it.
                _subscription = _telemetry.Snapshots.Subscribe(_ => _published.Release());
                SelectTarget(PresentMon.GameName, PresentMon.GameProcessId);
                // The publisher looks for its sources in the background.
                Assert.IsTrue(SpinWait.SpinUntil(() => { Poll(); return !IsDash(Current[HardwareKey]); }, TimeSpan.FromSeconds(10)),
                    "The design never got its sources.");
                Play(TimeSpan.FromSeconds(2));
                _shown.Clear();
            }

            public PresentMonSimulation PresentMon { get; } = new PresentMonSimulation();

            public OnlineMetricService Metrics { get; }

            private OverlayDesignService Design { get; }

            /// <summary>What the tiles showed after every sensor poll and every heartbeat of the publisher.</summary>
            public IReadOnlyList<(TimeSpan Time, bool FromPoll, JObject Metrics)> Shown => _shown;

            public bool SensorsPoll { get; set; } = true;

            private JObject Current => JObject.Parse(_publisher.Current.MetricsJson);

            public void SelectTarget(string name, int processId)
            {
                _events.GetEvent<PubSubEvent<ViewMessages.CurrentProcessToCapture>>().Publish(new ViewMessages.CurrentProcessToCapture(name, processId));
                _processIds.OnNext(processId);
            }

            public void Play(TimeSpan duration, Action afterRefresh = null)
                => PresentMon.Run(duration, now =>
                {
                    if (now >= _nextRefresh)
                    {
                        _nextRefresh += _refreshPeriod;
                        if (SensorsPoll)
                        {
                            Poll();
                            _shown.Add((now, true, Current));
                            afterRefresh?.Invoke();
                        }
                    }
                    if (now >= _nextHeartbeat)
                    {
                        _nextHeartbeat += TimeSpan.FromMilliseconds(500);
                        _heartbeat.OnNext(0);
                        _shown.Add((now, false, Current));
                    }
                });

            private void Poll()
            {
                _polls.OnNext((PresentMon.Clock.UtcNow, new Dictionary<ISensorEntry, float> { [_cpuLoad] = 42 }));
                Assert.IsTrue(_published.Wait(TimeSpan.FromSeconds(10)), "The sensor poll never reached the design.");
            }

            public static bool IsDash(JToken value) => value == null || value.Type == JTokenType.Null;

            public void AssertNoDash(IEnumerable<string> keys)
            {
                var dashes = (from shown in _shown from key in keys where IsDash(shown.Metrics[key]) select $"{key} at {shown.Time}").ToArray();
                Assert.IsTrue(_shown.Count > 0);
                Assert.AreEqual(0, dashes.Length, $"{dashes.Length} dashes in {_shown.Count} updates: {string.Join(", ", dashes.Take(8))}");
            }

            /// <summary>The metric window holds exactly these frames.</summary>
            public void AssertWindow(IEnumerable<double> frametimes)
            {
                var frames = frametimes.ToList();
                foreach (var metric in new[] { EMetric.Average, EMetric.P1, EMetric.OnePercentLowAverage })
                    Assert.AreEqual(_statistics.GetFpsMetricValue(frames, metric), Metrics.GetOnlineFpsMetricValue(metric), 0.011, metric.ToString());
            }

            private static string Scene(IEnumerable<string> keys) => new JObject
            {
                ["version"] = 1, ["name"] = "Tiles", ["root"] = new JObject
                {
                    ["type"] = "panel", ["children"] = new JArray(keys.Select(key => new JObject { ["type"] = "metric", ["key"] = key }))
                }
            }.ToString();

            public void Dispose()
            {
                _subscription.Dispose();
                _publisher.Dispose();
                Design.Dispose();
                _telemetry.Dispose();
                Metrics.Dispose();
                PresentMon.Dispose();
                _published.Dispose();
                if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
            }
        }
    }
}
