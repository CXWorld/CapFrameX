using CapFrameX.Contracts.Data;
using CapFrameX.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Test.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json;
using Prism.Events;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace CapFrameX.Test.Data
{
    /// <summary>
    /// A metadata edit rewrites the record and hands the new values to the session that is
    /// already loaded, so the views can keep it instead of parsing the record again.
    /// </summary>
    [TestClass]
    public class RecordMetadataEditTest
    {
        private string _folder;

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "CapFrameX.RecordMetadataEditTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var file in Directory.GetFiles(_folder))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_folder, true);
        }

        [TestMethod]
        public async Task JsonEdit_UpdatesTheLoadedSessionLikeAFreshRead()
        {
            var manager = CreateRecordManager();
            string path = WriteJsonRecord("a.json", "before");
            var session = manager.LoadData(path);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, "CPU 2", "GPU 2", "RAM 2", "Board 2", "Game 2", "after", "2560x1440");

            var expected = new[] { "CPU 2", "GPU 2", "RAM 2", "Board 2", "Game 2", "after", "2560x1440" };
            CollectionAssert.AreEqual(expected, Metadata(session.Info));
            var reread = CreateRecordManager().LoadData(path);
            CollectionAssert.AreEqual(expected, Metadata(reread.Info));
            Assert.AreEqual(reread.Hash, session.Hash);
        }

        [TestMethod]
        public async Task JsonEditWithoutResolution_KeepsTheResolution()
        {
            var manager = CreateRecordManager();
            string path = WriteJsonRecord("a.json", "before");
            var session = manager.LoadData(path);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, "CPU", "GPU", "RAM", "Board", "Game", "after");

            Assert.AreEqual("after", session.Info.Comment);
            Assert.AreEqual("1920x1080", session.Info.ResolutionInfo);
            Assert.AreEqual("1920x1080", CreateRecordManager().LoadData(path).Info.ResolutionInfo);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("Processor")]
        [DataRow("GPU")]
        [DataRow("System RAM")]
        [DataRow("Motherboard")]
        [DataRow("GameName")]
        [DataRow("Comment")]
        public async Task CsvEdit_UpdatesTheLoadedSessionLikeAFreshRead(string missingEntry)
        {
            var manager = CreateRecordManager();
            string path = WriteCsvRecord(line => line.StartsWith($"//{missingEntry}=") ? null : line);
            var session = manager.LoadData(path);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, "CPU 2", "GPU 2", "RAM 2", "Board 2", "Game 2", "after");

            var reread = CreateRecordManager().LoadData(path);
            CollectionAssert.AreEqual(new[] { "CPU 2", "GPU 2", "RAM 2", "Board 2", "Game 2", "after", null }, Metadata(reread.Info));
            CollectionAssert.AreEqual(Metadata(reread.Info), Metadata(session.Info));
            Assert.AreEqual("1", reread.Info.GPUCount);
        }

        [TestMethod]
        [DataRow("CPU without GPU", "Game", "fps=60")]
        [DataRow("CPU with GPU=off // OC", "GPU Simulator", "see https://example.com/?a=1&b=2")]
        public async Task CsvEdit_KeepsValuesThatLookLikeEntries(string processor, string gameName, string comment)
        {
            string path = WriteCsvRecord();
            int lineCount = File.ReadAllLines(path).Length;

            // The second edit has to find the entries among the values of the first one.
            foreach (string gpu in new[] { "GPU 1", "GPU 2" })
            {
                var manager = CreateRecordManager();
                var record = await manager.GetFileRecordInfo(new FileInfo(path));
                manager.UpdateCustomData(record, processor, gpu, "RAM", "Board", gameName, comment);
            }

            var reread = CreateRecordManager().LoadData(path);
            CollectionAssert.AreEqual(new[] { processor, "GPU 2", "RAM", "Board", gameName, comment, null }, Metadata(reread?.Info));
            Assert.AreEqual(lineCount, File.ReadAllLines(path).Length);
        }

        [TestMethod]
        public async Task CsvEdit_LeavesOutAnEmptyValueTheHeaderLacks()
        {
            var manager = CreateRecordManager();
            string path = WriteCsvRecord(line => line.StartsWith("//Motherboard=") ? null : line);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, "CPU", "GPU", "RAM", null, "Game", "after");

            Assert.IsFalse(File.ReadAllLines(path).Any(line => line.StartsWith("//Motherboard")));
            Assert.AreEqual("after", CreateRecordManager().LoadData(path).Info.Comment);
        }

        [TestMethod]
        public async Task CsvEdit_ReplacesAnEntryQuotedByASpreadsheet()
        {
            var manager = CreateRecordManager();
            string path = WriteCsvRecord(line => line.StartsWith("//Comment=") ? "\"//Comment=a, b\",,," : line);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, "CPU 2", "GPU", "RAM", "Board", "Game", "after");

            var reread = CreateRecordManager().LoadData(path);
            Assert.AreEqual("CPU 2", reread.Info.Processor);
            Assert.AreEqual("after", reread.Info.Comment);
        }

        [TestMethod]
        public async Task CsvEdit_KeepsACommentWithLineBreaksInOneEntry()
        {
            var manager = CreateRecordManager();
            string path = WriteCsvRecord();
            var session = manager.LoadData(path);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, "CPU", "GPU", "RAM", "Board", "Game", "first\r\nsecond\nthird");

            Assert.AreEqual("first second third", CreateRecordManager().LoadData(path)?.Info.Comment);
            Assert.AreEqual("first second third", session.Info.Comment);
        }

        [TestMethod]
        public async Task CsvCommentEdit_KeepsAProcessorNamedWithItsGpuCores()
        {
            string path = Path.Combine(_folder, "record.csv");
            File.Copy(@"TestRecordFiles\FrameView_RtxSparkN1X_Trimmed.csv", path);
            var manager = CreateRecordManager();
            var info = manager.LoadData(path).Info;
            string processor = info.Processor, gpu = info.GPU;
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, processor, gpu, info.SystemRam, info.Motherboard, info.GameName, "after");

            var reread = CreateRecordManager().LoadData(path);
            StringAssert.Contains(processor, "6144-core GPU");
            Assert.AreEqual(processor, reread?.Info.Processor);
            Assert.AreEqual(gpu, reread.Info.GPU);
            Assert.AreEqual("after", reread.Info.Comment);
        }

        [TestMethod]
        [DataRow("//GPU=GPU 2")] // what an edit before 1.9.4 made of a processor named "CPU without GPU"
        [DataRow("//no value")]
        public async Task CsvRecordWithADamagedHeader_IsStillListedAndEditable(string damagedLine)
        {
            var manager = CreateRecordManager();
            string path = WriteCsvRecord(line => line.StartsWith("//Processor=") ? damagedLine : line);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));
            Assert.IsNotNull(record);

            manager.UpdateCustomData(record, "CPU", "GPU 3", "RAM", "Board", "Game", "after");

            var reread = CreateRecordManager().LoadData(path);
            CollectionAssert.AreEqual(new[] { "CPU", "GPU 3", "RAM", "Board", "Game", "after", null }, Metadata(reread.Info));
        }

        [TestMethod]
        public async Task EditOfAFileChangedSinceItWasLoaded_LeavesThatSessionAlone()
        {
            var manager = CreateRecordManager();
            string path = WriteJsonRecord("a.json", "before");
            var session = manager.LoadData(path);
            WriteJsonRecord("a.json", "rewritten", hash: "other");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
            var record = await manager.GetFileRecordInfo(new FileInfo(path));

            manager.UpdateCustomData(record, "CPU", "GPU", "RAM", "Board", "Game", "after");

            Assert.AreEqual("before", session.Info.Comment);
            Assert.AreEqual("after", CreateRecordManager().LoadData(path).Info.Comment);
        }

        [TestMethod]
        public async Task FailedWrite_LeavesTheLoadedSessionAlone()
        {
            var manager = CreateRecordManager();
            string path = WriteJsonRecord("a.json", "before");
            var session = manager.LoadData(path);
            var record = await manager.GetFileRecordInfo(new FileInfo(path));
            File.SetAttributes(path, FileAttributes.ReadOnly);

            manager.UpdateCustomData(record, "CPU", "GPU", "RAM", "Board", "Game", "after");

            Assert.AreEqual("before", session.Info.Comment);
            Assert.AreEqual("before", CreateRecordManager().LoadData(path).Info.Comment);
        }

        [TestMethod]
        public void UpdateFrom_TakesOverEveryPropertyAndNotifiesTheBindings()
        {
            var entry = (FileRecordInfo)FileRecordInfo.Create(new FileInfo(Path.Combine(_folder, "a.json")),
                RecordFiles.SessionWith("Game", RecordFiles.Run()));
            var update = (FileRecordInfo)FileRecordInfo.Create(new FileInfo(Path.Combine(_folder, "b.json")),
                RecordFiles.SessionWith("Game", RecordFiles.Run()));
            var properties = typeof(FileRecordInfo)
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(property => property.CanWrite)
                .ToArray();
            // Every value of the update differs from the entry, so a property left out shows.
            foreach (var property in properties)
                property.SetValue(update, OtherValue(property, property.GetValue(entry)));
            var lines = typeof(FileRecordInfo).GetField("_lines", BindingFlags.Instance | BindingFlags.NonPublic);
            lines.SetValue(update, new[] { "line" });
            var raised = new List<string>();
            entry.PropertyChanged += (sender, args) => raised.Add(args.PropertyName);

            entry.UpdateFrom(update);

            foreach (var property in properties)
                Assert.AreEqual(property.GetValue(update), property.GetValue(entry), property.Name);
            Assert.AreSame(lines.GetValue(update), lines.GetValue(entry));
            Assert.AreEqual(update.CreationTimestamp, entry.CreationTimestamp);
            CollectionAssert.AreEqual(new[] { string.Empty }, raised);
        }

        private static object OtherValue(PropertyInfo property, object current)
        {
            if (property.PropertyType == typeof(string))
                return "other " + property.Name;
            if (property.PropertyType == typeof(bool))
                return !(bool)current;
            if (property.PropertyType == typeof(double))
                return (double)current + 42;
            if (property.PropertyType == typeof(FileInfo))
                return new FileInfo(Path.Combine(Path.GetTempPath(), "other.json"));
            throw new AssertFailedException($"No other value for {property.Name} ({property.PropertyType}).");
        }

        private static string[] Metadata(ISessionInfo info)
            => new[] { info.Processor, info.GPU, info.SystemRam, info.Motherboard, info.GameName, info.Comment, info.ResolutionInfo };

        private string WriteJsonRecord(string name, string comment, string hash = "hash")
        {
            var session = RecordFiles.SessionWith("Game", RecordFiles.Run());
            session.Hash = hash;
            session.Info.Processor = "CPU";
            session.Info.GPU = "GPU";
            session.Info.SystemRam = "RAM";
            session.Info.Motherboard = "Board";
            session.Info.Comment = comment;
            session.Info.ResolutionInfo = "1920x1080";
            string path = Path.Combine(_folder, name);
            File.WriteAllText(path, JsonConvert.SerializeObject(session));
            return path;
        }

        /// <param name="change">Gives a header line its new text; null leaves the line out.</param>
        private string WriteCsvRecord(Func<string, string> change = null)
        {
            string path = Path.Combine(_folder, "record.csv");
            File.WriteAllLines(path, File.ReadAllLines(@"TestRecordFiles\CapFrameXFileWithHeader.csv")
                .Select(change ?? (line => line)).Where(line => line != null));
            return path;
        }

        private static RecordManager CreateRecordManager()
            => new RecordManager(new Mock<ILogger<RecordManager>>().Object,
                null, null, null, null, null, null, null, new EventAggregator(), null, null);
    }
}
