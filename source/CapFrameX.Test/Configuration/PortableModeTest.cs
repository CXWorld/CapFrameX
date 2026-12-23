using CapFrameX.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

namespace CapFrameX.Test.Configuration
{
    /// <summary>
    /// portable.json and the folders the portable version takes from it.
    /// </summary>
    [TestClass]
    [DoNotParallelize] // switches the process-wide portable mode
    public class PortableModeTest
    {
        private static readonly string AppDirectory = AppDomain.CurrentDomain.BaseDirectory;
        private string _file;

        [TestInitialize]
        public void Initialize() => _file = Path.Combine(Path.GetTempPath(), "cfx-portable-" + Guid.NewGuid().ToString("N") + ".json");

        [TestCleanup]
        public void Cleanup()
        {
            SetPortableMode(null);
            File.Delete(_file);
        }

        [TestMethod]
        [DataRow(@"{ ""paths"": { ""captures"": ""D:\CapFrameX"" } }", DisplayName = "Single backslash")]
        [DataRow(@"{ ""portable"": true", DisplayName = "Cut off")]
        [DataRow("", DisplayName = "Empty file")]
        [DataRow(@"{ ""paths"": { ""logs"": ""a\u0000b"" } }", DisplayName = "Impossible path")]
        public void AnUnusableFileIsReported(string json)
        {
            Assert.IsNull(Read(json, out string error));
            Assert.IsFalse(string.IsNullOrWhiteSpace(error));
        }

        [TestMethod]
        public void PortableModeSwitchedOff_IsNoError()
        {
            Assert.IsNull(Read(@"{ ""portable"": false }", out string error));
            Assert.IsNull(error);
        }

        [TestMethod]
        public void AMissingFile_IsNoError()
        {
            Assert.IsNull(PortableModeDetector.Read(_file, out string error));
            Assert.IsNull(error);
        }

        [TestMethod]
        [DataRow(@"{ ""paths"": { ""config"": """", ""captures"": "" "", ""screenshots"": null, ""logs"": """", ""cloud"": """" } }")]
        [DataRow(@"{ ""paths"": null }")]
        [DataRow("{}")]
        public void MissingPathsTakeTheDocumentedDefaults(string json)
        {
            SetPortableMode(Read(json, out _));
            var paths = new PathService(NullLogger<PathService>.Instance);

            Assert.AreEqual(Path.Combine(AppDirectory, "Portable", "Config"), paths.ConfigFolder);
            Assert.AreEqual(Path.Combine(AppDirectory, "Portable", "Captures"), paths.CapturesFolder);
            Assert.AreEqual(Path.Combine(AppDirectory, "Portable", "Screenshots"), paths.ScreenshotsFolder);
            Assert.AreEqual(Path.Combine(AppDirectory, "Portable", "Logs"), paths.LogsFolder);
            Assert.AreEqual(Path.Combine(AppDirectory, "Portable", "Captures", "Cloud"), paths.CloudFolder);
            Assert.AreEqual(Path.Combine(AppDirectory, "Updates"), paths.UpdatesFolder);
        }

        [TestMethod]
        public void InstalledMode_KeepsTheFoldersOfTheUser()
        {
            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapFrameX");
            string documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CapFrameX");
            var paths = new PathService(NullLogger<PathService>.Instance);

            Assert.IsFalse(paths.IsPortableMode);
            Assert.AreEqual(Path.Combine(appData, "Configuration"), paths.ConfigFolder);
            Assert.AreEqual(Path.Combine(appData, "Logs"), paths.LogsFolder);
            Assert.AreEqual(Path.Combine(appData, "Updates"), paths.UpdatesFolder);
            Assert.AreEqual(Path.Combine(documents, "Captures"), paths.CapturesFolder);
            Assert.AreEqual(Path.Combine(documents, "Screenshots"), paths.ScreenshotsFolder);
            Assert.AreEqual(Path.Combine(documents, "Captures", "Cloud"), paths.CloudFolder);
        }

        [TestMethod]
        [DataRow(@"E:\CapFrameX\Portable\Mine", @".\Portable\Mine")]
        [DataRow(@"e:\capframex\Mine", @".\Mine")]
        [DataRow(@"E:\CapFrameX", @".\")]
        [DataRow(@"E:\CapFrameX\..hidden", @".\..hidden")]
        [DataRow(@"E:\CapFrameX 2\Mine", @"E:\CapFrameX 2\Mine")]
        [DataRow(@"E:\", @"E:\")]
        [DataRow(@"D:\Captures", @"D:\Captures")]
        [DataRow(@"\\server\share\Captures", @"\\server\share\Captures")]
        [DataRow(@"MyDocuments\CapFrameX\Captures", @"MyDocuments\CapFrameX\Captures")]
        [DataRow("", "")]
        [DataRow(null, null)]
        public void OnlyFoldersInsideTheApplicationFolderAreStoredRelative(string folder, string stored)
        {
            Assert.AreEqual(stored, PortableFolderSetting.ToStored(folder, @"E:\CapFrameX\"));
            Assert.AreEqual(folder, PortableFolderSetting.FromStored(stored, @"E:\CapFrameX\"), ignoreCase: true);
        }

        [TestMethod]
        public void AStoredFolderFollowsTheApplicationFolder()
        {
            string stored = PortableFolderSetting.ToStored(@"E:\CapFrameX 1.9.3\Portable\Mine", @"E:\CapFrameX 1.9.3\");

            Assert.AreEqual(@"F:\CapFrameX 1.9.4\Portable\Mine", PortableFolderSetting.FromStored(stored, @"F:\CapFrameX 1.9.4\"));
        }

        [TestMethod]
        public void ASelectedFolderIsStoredRelativeAndReadWithItsFullPath()
        {
            SetPortableMode(new PortableConfig());
            var settings = new MemorySettings();
            var configuration = new CapFrameXConfiguration(NullLogger<CapFrameXConfiguration>.Instance, settings);
            string folder = Path.Combine(AppDirectory, "Portable", "Mine");
            object published = null;
            using var subscription = configuration.OnValueChanged.Subscribe(change => published = change.value);

            configuration.CaptureRootDirectory = folder;

            Assert.AreEqual(@".\Portable\Mine", settings.Values["CaptureRootDirectory"]);
            Assert.AreEqual(folder, configuration.CaptureRootDirectory);
            Assert.AreEqual(folder, published);
        }

        [TestMethod]
        public void FullPathsOfEarlierVersionsBecomeRelativeAtTheStart()
        {
            SetPortableMode(new PortableConfig());
            var settings = new MemorySettings();
            settings.Values["ScreenshotDirectory"] = Path.Combine(AppDirectory, "Shots");
            settings.Values["ObservedDirectory"] = @"MyDocuments\CapFrameX\Captures";

            _ = new CapFrameXConfiguration(NullLogger<CapFrameXConfiguration>.Instance, settings);

            Assert.AreEqual(@".\Shots", settings.Values["ScreenshotDirectory"]);
            Assert.AreEqual(@"MyDocuments\CapFrameX\Captures", settings.Values["ObservedDirectory"]);
        }

        [TestMethod]
        public void InstalledMode_StoresTheFullPath()
        {
            var settings = new MemorySettings();
            var configuration = new CapFrameXConfiguration(NullLogger<CapFrameXConfiguration>.Instance, settings);
            string folder = Path.Combine(AppDirectory, "Mine");

            configuration.ScreenshotDirectory = folder;

            Assert.AreEqual(folder, settings.Values["ScreenshotDirectory"]);
        }

        private PortableConfig Read(string json, out string error)
        {
            File.WriteAllText(_file, json);
            return PortableModeDetector.Read(_file, out error);
        }

        private static void SetPortableMode(PortableConfig config)
        {
            var type = typeof(PortableModeDetector);
            type.GetProperty(nameof(PortableModeDetector.Config), BindingFlags.Static | BindingFlags.Public).SetValue(null, config);
            type.GetProperty(nameof(PortableModeDetector.IsPortableMode), BindingFlags.Static | BindingFlags.Public).SetValue(null, config != null);
        }

        private sealed class MemorySettings : ISettingsStorage
        {
            public Dictionary<string, object> Values { get; } = [];

            public Task Load() => Task.CompletedTask;

            public T GetValue<T>(string key)
                => Values.TryGetValue(key, out object value) ? (T)value : throw new KeyNotFoundException(key);

            public void SetValue(string key, object value) => Values[key] = value;
        }
    }
}
