using CapFrameX.Capture.Contracts;
using CapFrameX.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Test.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using System;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;

namespace CapFrameX.Test.Data
{
    /// <summary>
    /// "Cut record" (<see cref="RecordManager.DuplicateSession"/>) saves the part of a record inside or
    /// outside a time range as a new record, sensor data included.
    /// </summary>
    [TestClass]
    public class RecordManagerCutTest
    {
        private const double SensorInterval = 0.25;
        private const double Tolerance = 1e-9;
        private const string CpuPackageIdentifier = "cpu/0/power/package";

        private string _folder;

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "CapFrameX.RecordManagerCutTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        [TestMethod]
        public async Task Cut_KeepsTheSensorSamplesInsideTheRange()
        {
            var session = SessionWithSensors(seconds: 10, sensorSamples: 40);

            var cut = await Cut(session, inverse: false, startTime: 2, endTime: 4);

            // Measure times 2.0 to 4.0 s are samples 8 to 16.
            CollectionAssert.AreEqual(Enumerable.Range(8, 9).Select(i => (double)i).ToArray(), SensorValues(cut, "CPU Package"));
            // The first kept sample sits at the first kept frame, 2.0 s, which becomes 0 like the frames.
            Assert.AreEqual(0, cut.Runs[0].CaptureData.TimeInSeconds[0], Tolerance);
            AssertTimes(Enumerable.Range(0, 9).Select(i => i * SensorInterval).ToArray(), MeasureTimes(cut));
        }

        [TestMethod]
        public async Task InverseCut_KeepsTheSensorSamplesOutsideTheRange()
        {
            var session = SessionWithSensors(seconds: 10, sensorSamples: 40);

            var cut = await Cut(session, inverse: true, startTime: 2, endTime: 4);

            var expected = Enumerable.Range(0, 40).Where(i => i < 8 || i > 16).Select(i => (double)i).ToArray();
            CollectionAssert.AreEqual(expected, SensorValues(cut, "CPU Package"));
            // The removed range is closed up: the samples keep their spacing across it.
            AssertTimes(Enumerable.Range(0, 31).Select(i => i * SensorInterval).ToArray(), MeasureTimes(cut));
        }

        [TestMethod]
        public async Task Cut_KeepsTheStableSensorIdentifier()
        {
            var cut = await Cut(SessionWithSensors(seconds: 10, sensorSamples: 40), inverse: false, startTime: 2, endTime: 4);

            Assert.AreEqual(CpuPackageIdentifier, cut.Runs[0].SensorData2["CPU Package"].StableIdentifier);
        }

        [TestMethod]
        public async Task ShortBetweenMeasureTimes_KeepTheTimeAxis()
        {
            var session = SessionWithSensors(seconds: 10, sensorSamples: 40);
            var intervals = session.Runs[0].SensorData2.BetweenMeasureTime.Values;
            while (intervals.Count > 10)
                intervals.RemoveLast();

            var cut = await Cut(session, inverse: false, startTime: 2, endTime: 4);

            CollectionAssert.AreEqual(Enumerable.Range(8, 9).Select(i => (double)i).ToArray(), SensorValues(cut, "CPU Package"));
            AssertTimes(Enumerable.Range(0, 9).Select(i => i * SensorInterval).ToArray(), MeasureTimes(cut));
        }

        [TestMethod]
        public async Task SensorMissingItsLastSlot_KeepsItsValuesAndPadsWithNaN()
        {
            var session = SessionWithSensors(seconds: 10, sensorSamples: 40);
            // A capture that stopped between AddMeasureTime and CompleteMeasure: the sensor misses the
            // last measure slot. Kept slots 8 to 16 include it.
            var shortSensor = new SessionSensorEntry("GPU Core", "Load");
            foreach (var value in Enumerable.Range(0, 16))
                shortSensor.Values.AddLast(value);
            ((SessionSensorData2)session.Runs[0].SensorData2).Add("GPU Core", shortSensor);

            var cut = await Cut(session, inverse: false, startTime: 2, endTime: 4);

            Assert.IsNotNull(cut, "the cut record was not written");
            CollectionAssert.AreEqual(Enumerable.Range(8, 9).Select(i => (double)i).ToArray(), SensorValues(cut, "CPU Package"));
            var expected = Enumerable.Range(8, 8).Select(i => (double)i).Append(double.NaN).ToArray();
            CollectionAssert.AreEqual(expected, SensorValues(cut, "GPU Core"));
        }

        [TestMethod]
        public async Task SensorWithoutValues_StaysEmpty()
        {
            var session = SessionWithSensors(seconds: 10, sensorSamples: 40);
            ((SessionSensorData2)session.Runs[0].SensorData2).Add("GPU Core", new SessionSensorEntry("GPU Core", "Load"));

            var cut = await Cut(session, inverse: false, startTime: 2, endTime: 4);

            Assert.AreEqual(0, SensorValues(cut, "GPU Core").Length);
        }

        [TestMethod]
        public async Task LongSensorLog_IsCutInLinearTime()
        {
            // 5 h at 250 ms. Copying each kept sample with ElementAt and normalizing the measure times
            // through BetweenMeasureTimes were both O(n²): about 150 s here, against about 1 s now. The
            // limit only has to catch that, not measure the speed, as the distribution test does.
            const int samples = 72000;
            var session = SessionWithSensors(seconds: samples * SensorInterval, sensorSamples: samples, framesPerSecond: 1);

            var cut = Task.Run(() => Cut(session, inverse: false, startTime: 0, endTime: samples * SensorInterval));

            Assert.IsTrue(cut.Wait(TimeSpan.FromSeconds(30)), "The cut must not scale with the square of the sensor samples.");
            Assert.AreEqual(samples, SensorValues(await cut, "CPU Package").Length);
        }

        [TestMethod]
        public async Task Cut_IsWrittenToTheFolderTakenAtTheClick()
        {
            // The Analysis page takes the record folder at the click: the cut waits for the record write
            // queue, and the folder can be switched meanwhile.
            var folders = new BehaviorSubject<DirectoryInfo>(new DirectoryInfo(_folder));
            var manager = Manager(folders);
            string folderAtTheClick = await manager.GetRecordDirectory();
            var switchedFolder = Directory.CreateDirectory(Path.Combine(_folder, "switched")).FullName;
            folders.OnNext(new DirectoryInfo(switchedFolder));

            await manager.DuplicateSession(SessionWithSensors(seconds: 10, sensorSamples: 40), inverse: false,
                startTime: 2, endTime: 4, folderAtTheClick);

            Assert.AreEqual(_folder, folderAtTheClick);
            Assert.AreEqual(1, Directory.GetFiles(_folder, "*.json").Length);
            Assert.AreEqual(0, Directory.GetFiles(switchedFolder, "*.json").Length);
        }

        [TestMethod]
        public async Task Cut_OfARecordWithAHostileProcessName_StaysInTheRecordFolder()
        {
            // A downloaded record keeps the process name of its file; cut, it named the elevated write.
            string sibling = Path.Combine(Path.GetDirectoryName(_folder), "Escaped_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sibling);
            try
            {
                var session = SessionWithSensors(seconds: 10, sensorSamples: 40);
                session.Info.ProcessName = $@"\..\..\{Path.GetFileName(sibling)}\x.exe";

                await Cut(session, inverse: false, startTime: 2, endTime: 4);

                Assert.AreEqual(0, Directory.GetFiles(sibling).Length, "The cut left the record folder.");
                Assert.AreEqual(1, Directory.GetFiles(_folder, "*.json").Length);
            }
            finally
            {
                Directory.Delete(sibling, true);
            }
        }

        private static RecordManager Manager(IObservable<DirectoryInfo> recordFolders)
        {
            var observer = new Mock<IRecordDirectoryObserver>();
            observer.SetupGet(o => o.ObservingDirectoryStream).Returns(recordFolders);
            return new RecordManager(new Mock<ILogger<RecordManager>>().Object,
                null, observer.Object, null, null, null, null, null, new EventAggregator(), null, null);
        }

        private async Task<ISession> Cut(ISession session, bool inverse, double startTime, double endTime)
        {
            var manager = Manager(Observable.Return(new DirectoryInfo(_folder)));

            await manager.DuplicateSession(session, inverse, startTime, endTime);

            var files = Directory.GetFiles(_folder, "*.json");
            return files.Length == 1 ? manager.LoadData(files[0]) : null;
        }

        private static double[] SensorValues(ISession session, string name)
            => session.Runs[0].SensorData2[name].Values.ToArray();

        private static double[] MeasureTimes(ISession session)
            => session.Runs[0].SensorData2.MeasureTime.Values.ToArray();

        private static void AssertTimes(double[] expected, double[] actual)
        {
            Assert.AreEqual(expected.Length, actual.Length, "number of measure times");
            for (int i = 0; i < expected.Length; i++)
                Assert.AreEqual(expected[i], actual[i], Tolerance, $"measure time {i}");
        }

        private static Session SessionWithSensors(double seconds, int sensorSamples, int framesPerSecond = 100)
        {
            var frametimes = Enumerable.Repeat(1000d / framesPerSecond, (int)(seconds * framesPerSecond)).ToArray();
            var run = RecordFiles.Run(frametimes);

            var sensorData = new SessionSensorData2();
            var cpuPackage = new SessionSensorEntry("CPU Package", "Power") { StableIdentifier = CpuPackageIdentifier };
            sensorData.Add("CPU Package", cpuPackage);
            for (int i = 0; i < sensorSamples; i++)
            {
                sensorData.MeasureTime.Values.AddLast(i * SensorInterval);
                sensorData.BetweenMeasureTime.Values.AddLast(i == 0 ? 0 : SensorInterval);
                cpuPackage.Values.AddLast(i);
            }
            run.SensorData2 = sensorData;

            var session = RecordFiles.SessionWith("Game", run);
            session.Info.ProcessName = "Game.exe";
            return session;
        }
    }
}
