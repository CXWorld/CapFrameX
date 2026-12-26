using System;
using System.IO;
using System.Threading.Tasks;
using CapFrameX.Configuration;
using CapFrameX.Contracts.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Test.Configuration
{
    /// <summary>
    /// AppSettings.json used to be written over its only copy, and a cut-off file kept CapFrameX
    /// from starting.
    /// </summary>
    [TestClass]
    public class JsonSettingsStorageDamagedFileTest
    {
        private string _folder;
        private string SettingsPath => Path.Combine(_folder, "AppSettings.json");

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "cfx-damaged-settings-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_folder, true);

        [TestMethod]
        [DataRow("{\n  \"UiLanguage\": \"es\",\n  \"CustomMainboardDescr")]
        [DataRow("")]
        [DataRow("\0\0\0\0")]
        [DataRow("[1, 2]")]
        public async Task ADamagedFileIsKeptAsideAndTheDefaultsAreUsed(string content)
        {
            File.WriteAllText(SettingsPath, content);
            var storage = CreateStorage();

            await storage.Load();

            Assert.IsNotNull(storage.DamagedFileCopy);
            Assert.AreEqual(content, File.ReadAllText(storage.DamagedFileCopy));
            storage.SetValue("Count", 1);
            await storage.WaitForPendingSaveAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(1, JObject.Parse(File.ReadAllText(SettingsPath)).Value<int>("Count"));
        }

        [TestMethod]
        public async Task AReadableFileIsNotReportedAsDamaged()
        {
            File.WriteAllText(SettingsPath, "{ \"Count\": 3 }");
            var storage = CreateStorage();

            await storage.Load();

            Assert.IsNull(storage.DamagedFileCopy);
            Assert.AreEqual(3, storage.GetValue<int>("Count"));
        }

        // An antivirus or a backup that reads the file at that moment.
        [TestMethod]
        public async Task AFileHeldForAMomentIsReadAfterwards()
        {
            File.WriteAllText(SettingsPath, "{ \"Count\": 3 }");
            var storage = CreateStorage();
            var holder = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None);

            var loading = Task.Run(storage.Load);
            await Task.Delay(500);
            holder.Dispose();
            await loading;

            Assert.IsNull(storage.DamagedFileCopy);
            Assert.AreEqual(3, storage.GetValue<int>("Count"));
        }

        // Another program may keep the file open. That says nothing about its content.
        [TestMethod]
        public void AFileThatCannotBeReadIsLeftAlone()
        {
            File.WriteAllText(SettingsPath, "{ \"Count\": 3 }");
            using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<Exception>(() => CreateStorage().Load().Wait());

            Assert.AreEqual("{ \"Count\": 3 }", File.ReadAllText(SettingsPath));
        }

        // Whoever has the file open while it is saved, or finds it after a power cut, sees either
        // the former settings or the new ones, never a part of them.
        [TestMethod]
        public async Task ASaveReplacesTheFileInOneStep()
        {
            File.WriteAllText(SettingsPath, "{ \"Count\": 3 }");
            var storage = CreateStorage();
            await storage.Load();

            using (var reader = new StreamReader(new FileStream(SettingsPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete)))
            {
                storage.SetValue("Count", 4);
                await storage.WaitForPendingSaveAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.AreEqual("{ \"Count\": 3 }", reader.ReadToEnd());
            }

            Assert.AreEqual(4, JObject.Parse(File.ReadAllText(SettingsPath)).Value<int>("Count"));
            CollectionAssert.AreEqual(new[] { SettingsPath }, Directory.GetFiles(_folder), "No temporary file stays behind.");
        }

        private JsonSettingsStorage CreateStorage()
        {
            var paths = new Mock<IPathService>();
            paths.SetupGet(path => path.ConfigFolder).Returns(_folder);
            return new JsonSettingsStorage(NullLogger<JsonSettingsStorage>.Instance, paths.Object);
        }
    }
}
