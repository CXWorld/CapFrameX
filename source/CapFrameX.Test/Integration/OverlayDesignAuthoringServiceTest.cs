using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using CapFrameX.View.OverlayDesignAuthoring;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Test.Integration
{
    [STATestClass]
    [DoNotParallelize]
    public class OverlayDesignAuthoringServiceTest
    {
        private const string TwoMetrics = @"{ ""width"": 320, ""tiles"": [
            { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"", ""valueSize"": 36 },
            { ""kind"": ""metric"", ""key"": ""gpuTemp"", ""label"": ""GPU"" } ] }";
        private string _folder;
        private Mock<IAppConfiguration> _configuration;
        private Subject<(string key, object value)> _changes;
        private OverlayDesignService _designService;
        private FakeEditorHost _editor;
        private FakeTelemetry _telemetry;
        private OverlayDesignAuthoringService _service;

        public TestContext TestContext { get; set; }

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "CapFrameX-authoring-tests", Guid.NewGuid().ToString("N"));
            _configuration = new Mock<IAppConfiguration>();
            _configuration.SetupAllProperties();
            _configuration.Object.EnableHookOverlay = true;
            _changes = new Subject<(string, object)>();
            _configuration.SetupGet(config => config.OnValueChanged).Returns(_changes);
            _designService = new OverlayDesignService(_folder, _configuration.Object, () => _configuration.Object.IsOverlayActive = true);
            _editor = new FakeEditorHost();
            _telemetry = new FakeTelemetry();
            _service = new OverlayDesignAuthoringService(_folder, _designService, _telemetry, null, _editor);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _designService.Dispose();
            _changes.Dispose();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [TestMethod]
        public async Task CreatedProfilesOpenInTheEditorStoreWithBoundKeys()
        {
            var created = await _service.CreateProfileAsync("Claude test", TwoMetrics, null, null);

            Assert.AreEqual("Claude test", created.Profile.Name);
            Assert.AreEqual("canvas", created.Profile.Layout);
            Assert.AreEqual(2, created.Profile.TileCount);
            var editorStore = new OverlayDesignProfileStore(_folder, json => OsdDesignDocument.FromJson(json).ToJson());
            var saved = editorStore.Get(created.Profile.Id);
            var document = OsdDesignDocument.FromJson(saved.DesignJson);
            Assert.AreEqual("Claude test", document.Name);
            Assert.AreEqual("sensor:gpu", document.Tiles[1].Key, "The portable role was bound to this machine's reading.");
            Assert.AreEqual("sensor:fps", document.Tiles[0].Key);
            Assert.IsFalse(created.EditorReloaded);
            Assert.AreEqual(0, _editor.Reloads.Count, "A closed editor is not reloaded.");
        }

        [TestMethod]
        public async Task GetEditAndUpdateWorkOnTheSavedDocument()
        {
            var created = await _service.CreateProfileAsync("Edit me", TwoMetrics, null, null);

            var edited = await _service.EditProfileAsync("edit ME", @"[
                { ""op"": ""updateTile"", ""path"": ""1"", ""values"": { ""label"": ""GPU temp"", ""color"": ""#FF6A00FF"" } },
                { ""op"": ""addTile"", ""tile"": { ""kind"": ""chart"", ""columnSpan"": 2 } } ]");
            var fetched = await _service.GetProfileAsync(created.Profile.Id);

            Assert.AreEqual(3, edited.Profile.TileCount);
            var document = JObject.Parse(fetched.DocumentJson);
            Assert.AreEqual("GPU temp", (string)document["tiles"][1]["label"]);
            Assert.AreEqual("#FF6A00FF", (string)document["tiles"][1]["color"]);
            Assert.AreEqual("2", (string)document["tiles"][2]["path"]);
            Assert.AreEqual("frametimes", (string)document["tiles"][2]["key"]);

            document["accent"] = "#00C8FFFF";
            ((JArray)document["tiles"]).RemoveAt(2);
            var updated = await _service.UpdateProfileAsync("Edit me", document.ToString());
            Assert.AreEqual(2, updated.Profile.TileCount);
            Assert.AreEqual("#00C8FFFF", (string)JObject.Parse(updated.DocumentJson)["accent"]);
            Assert.AreEqual(created.Profile.Id, updated.Profile.Id);
        }

        [TestMethod]
        public async Task FailedEditsLeaveTheProfileUnchanged()
        {
            var created = await _service.CreateProfileAsync("Atomic", TwoMetrics, null, null);
            string before = new OverlayDesignProfileStore(_folder, OverlayRuntimeDesignCanonical).Get(created.Profile.Id).DesignJson;

            var error = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.EditProfileAsync("Atomic", @"[
                { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""label"": ""Changed"" } },
                { ""op"": ""updateTile"", ""path"": ""1"", ""values"": { ""digits"": 9 } } ]"));

            StringAssert.Contains(error.Message, "Tile 1");
            Assert.AreEqual(before, new OverlayDesignProfileStore(_folder, OverlayRuntimeDesignCanonical).Get(created.Profile.Id).DesignJson);
        }

        [TestMethod]
        public async Task EditorCommandsWorkOnTheSavedProfilesAndThisMachinesReadings()
        {
            await _service.CreateProfileAsync("Base", TwoMetrics, null, null);
            await _service.CreateProfileAsync("Extra", @"{ ""width"": 320, ""tiles"": [ { ""kind"": ""text"", ""text"": ""Extra"" } ] }", null, null);
            var family = (await _service.GetSourcesAsync()).Groups.Single();
            Assert.IsNull(family.CoreTypes, "A family of one core type offers none.");

            var edited = await _service.EditProfileAsync("Base", @"[
                { ""op"": ""mergeProfile"", ""profile"": ""extra"" },
                { ""op"": ""addTile"", ""tile"": { ""kind"": ""group"", ""groupKey"": """ + family.Key + @""", ""columnSpan"": 2 } },
                { ""op"": ""numberGroupMembers"", ""path"": ""3"" },
                { ""op"": ""placeIntoContainer"", ""paths"": [""0"", ""1""] } ]");

            Assert.AreEqual(5, edited.Profile.TileCount, "A container of the two metrics, the merged text and the group.");
            var tiles = (JArray)JObject.Parse((await _service.GetProfileAsync("Base")).DocumentJson)["tiles"];
            Assert.AreEqual("container", (string)tiles[0]["kind"]);
            Assert.AreEqual(2, ((JArray)tiles[0]["children"]).Count);
            Assert.AreEqual("Extra", (string)tiles[1]["text"], "The other profile is found by its name.");
            CollectionAssert.AreEqual(new[] { "1", "2", "3", "4" }, tiles[2]["groupMembers"].Select(member => (string)member["label"]).ToArray());

            var missing = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() =>
                _service.EditProfileAsync("Base", @"[ { ""op"": ""mergeProfile"", ""profile"": ""Nowhere"" } ]"));
            StringAssert.Contains(missing.Message, "Operation 0 (mergeProfile)");
            StringAssert.Contains(missing.Message, "There is no tile profile 'Nowhere'");

            // A hybrid CPU: the catalog names the core types, and a family key with one of them is a group of it.
            _telemetry.Hybrid = true;
            var catalog = await _service.GetSourcesAsync();
            CollectionAssert.AreEqual(new[] { "P", "E" }, catalog.Groups.Single().CoreTypes.ToArray());
            Assert.AreEqual("E", catalog.Sources.Single(source => source.Name == "Core #3").CoreType);
            var cores = await _service.CreateProfileAsync("Cores", @"{ ""tiles"": [ { ""kind"": ""group"", ""groupKey"": """ + family.Key + @"|E"" } ] }", null, null);
            var members = JObject.Parse(cores.DocumentJson)["tiles"][0]["groupMembers"];
            CollectionAssert.AreEqual(new[] { "sensor:core2", "sensor:core3" }, members.Select(member => (string)member["key"]).ToArray());
        }

        [TestMethod]
        public async Task UnsavedEditorChangesBlockEveryLibraryChange()
        {
            var created = await _service.CreateProfileAsync("Guarded", TwoMetrics, null, null);
            _editor.State = new OverlayDesignEditorState(true, created.Profile.Id, true, false);

            await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.CreateProfileAsync("Second", TwoMetrics, null, null));
            await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() =>
                _service.EditProfileAsync("Guarded", @"[ { ""op"": ""removeTile"", ""path"": ""0"" } ]"));
            await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.RenameProfileAsync("Guarded", "Renamed"));

            var library = await _service.GetLibraryAsync();
            Assert.IsTrue(library.EditorHasUnsavedChanges);
            Assert.IsFalse(library.Profiles.Any(profile => profile.Name == "Second" || profile.Name == "Renamed"));
            Assert.AreEqual(2, library.Profiles.Single(profile => profile.Id == created.Profile.Id).TileCount);
        }

        [TestMethod]
        public async Task AnOpenEditorFollowsEveryChange()
        {
            _editor.State = new OverlayDesignEditorState(true, null, false, false);

            var created = await _service.CreateProfileAsync("Followed", TwoMetrics, null, null);
            var renamed = await _service.RenameProfileAsync(created.Profile.Id, "Followed 2");

            Assert.IsTrue(created.EditorReloaded);
            CollectionAssert.AreEqual(new[] { created.Profile.Id, created.Profile.Id }, _editor.Reloads);
            Assert.AreEqual("Followed 2", renamed.Name);
        }

        [TestMethod]
        public async Task EditingTheActiveProfileUpdatesTheOverlayAtOnce()
        {
            var created = await _service.CreateProfileAsync("Live", TwoMetrics, null, null);
            var state = await _service.ActivateProfileAsync("Live");
            Assert.AreEqual(created.Profile.Id, state.ActiveProfileId);
            Assert.IsTrue(_configuration.Object.IsOverlayActive, "Activating a profile shows the overlay.");

            var edited = await _service.EditProfileAsync("Live", @"[ { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""label"": ""Frames"" } } ]");

            Assert.IsTrue(edited.OverlayUpdated);
            StringAssert.Contains(_designService.CurrentDesign.TemplateJson, "\"label\":\"Frames\"");

            var rows = await _service.DeactivateProfileAsync();
            Assert.IsNull(rows.ActiveProfileId);
        }

        [TestMethod]
        public async Task TileProfilesCannotBeActivatedForRtss()
        {
            await _service.CreateProfileAsync("Rtss", TwoMetrics, null, null);
            _configuration.Object.EnableHookOverlay = false;
            _configuration.Object.EnableHookFreeOverlay = false;

            var error = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.ActivateProfileAsync("Rtss"));
            StringAssert.Contains(error.Message, "cfx_set_osd_options");
        }

        [TestMethod]
        public async Task ProfilesComeFromTemplatesAndCopiesWithUniqueNames()
        {
            var template = await _service.CreateProfileAsync("From template", null, "minimal", null);
            var copy = await _service.CreateProfileAsync("Copy", null, null, "From template");

            Assert.AreEqual("canvas", template.Profile.Layout, "Templates become canvas designs, as in the editor.");
            Assert.AreEqual(template.Profile.TileCount, copy.Profile.TileCount);
            var duplicate = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() =>
                _service.CreateProfileAsync("copy", TwoMetrics, null, null));
            StringAssert.Contains(duplicate.Message, "already exists");
            await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.CreateProfileAsync("Two sources", TwoMetrics, "minimal", null));
            await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.CreateProfileAsync("Missing", null, "no-such-template", null));
        }

        [TestMethod]
        public async Task DesignFilesImportAsNewProfilesOrIntoSavedOnes()
        {
            string file = DesignFile("Shared design",
                new OsdDesignTile { Kind = "metric", Key = "fps", Label = "FPS" },
                new OsdDesignTile { Kind = "gauge", Key = "gpuTemp", Label = "GPU", Unit = "°C", GaugeValueSize = 30 });

            var imported = await _service.ImportProfileAsync(file, null, null, adaptToThisMachine: true);

            Assert.AreEqual("Shared design", imported.Profile.Name, "Without a name the profile takes the file's.");
            Assert.IsTrue(imported.Import.IsGeneric && imported.Import.IsMapped);
            Assert.AreEqual(0, imported.Import.Unresolved.Count);
            var saved = OsdDesignDocument.FromJson(new OverlayDesignProfileStore(_folder, json => OsdDesignDocument.FromJson(json).ToJson())
                .Get(imported.Profile.Id).DesignJson);
            CollectionAssert.AreEqual(new[] { "sensor:fps", "sensor:gpu" }, saved.Tiles.Select(tile => tile.Key).ToArray(),
                "Portable keys bind to this machine's readings, as in the editor's import.");
            Assert.AreEqual(30.0, saved.Tiles[1].GaugeValueSize);

            var duplicate = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.ImportProfileAsync(file, null, null, true));
            StringAssert.Contains(duplicate.Message, "replaceProfile");
            var second = await _service.ImportProfileAsync(file, "Second copy", null, true);
            Assert.AreEqual("Second copy", second.Profile.Name);

            string smaller = DesignFile("Other name", new OsdDesignTile { Kind = "text", Label = "Heading", Text = "Replaced" });
            var replaced = await _service.ImportProfileAsync(smaller, null, "second COPY", true);
            Assert.AreEqual((second.Profile.Id, "Second copy", 1), (replaced.Profile.Id, replaced.Profile.Name, replaced.Profile.TileCount),
                "A replaced profile keeps its id and name.");
            await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.ImportProfileAsync(smaller, "Name", "Second copy", true));
        }

        [TestMethod]
        public async Task OnlyWholeUnchangedDesignFilesImport()
        {
            int before = (await _service.GetLibraryAsync()).Profiles.Count;

            var tileDocument = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() =>
                _service.ImportProfileAsync(TwoMetrics, "Tile document", null, true));
            StringAssert.Contains(tileDocument.Message, "cfx_create_tile_profile", "A tile document is pointed to the tool that takes it.");
            var tampered = JObject.Parse(DesignFile("Tampered", new OsdDesignTile { Kind = "metric", Key = "fps", Label = "FPS" }));
            tampered["root"]["customIgnoredProperty"] = true;
            var changed = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() =>
                _service.ImportProfileAsync(tampered.ToString(), null, null, true));
            StringAssert.Contains(changed.Message, "cannot be imported");

            Assert.AreEqual(before, (await _service.GetLibraryAsync()).Profiles.Count, "A rejected file adds nothing.");
        }

        [TestMethod]
        public async Task SensorsOfAnotherMachineAreReportedAndKeepTheirKeys()
        {
            const string foreign = "sensor:Other GPU/temperature/GPU Core";
            string file = DesignFile("Foreign",
                new OsdDesignTile { Kind = "metric", Key = foreign, Label = "GPU" },
                new OsdDesignTile { Kind = "metric", Key = "fps", Label = "FPS" });

            var mapped = await _service.ImportProfileAsync(file, null, null, true);

            Assert.IsFalse(mapped.Import.IsGeneric);
            Assert.IsTrue(mapped.Import.IsMapped);
            var reading = mapped.Import.Unresolved.Single();
            Assert.AreEqual((foreign, "GPU"), (reading.Key, reading.Tile));
            Assert.IsFalse(string.IsNullOrEmpty(reading.Issue));
            Assert.IsTrue(mapped.Import.Devices.Any(device => device.SourceDevice == "Other GPU" && device.TargetDevice == null),
                "The device the design read from is reported without a match.");
            var tiles = JObject.Parse(mapped.DocumentJson)["tiles"];
            Assert.AreEqual(foreign, (string)tiles[0]["key"], "An unmatched reading keeps its key, so the design works again on its own machine.");
            Assert.AreEqual("sensor:fps", (string)tiles[1]["key"]);

            var kept = await _service.ImportProfileAsync(file, "Kept", null, adaptToThisMachine: false);
            Assert.IsFalse(kept.Import.IsMapped);
            Assert.AreEqual(0, kept.Import.Devices.Count);
            Assert.AreEqual("fps", (string)JObject.Parse(kept.DocumentJson)["tiles"][1]["key"], "Without adaptation every key stays as it came.");
        }

        private static string DesignFile(string name, params OsdDesignTile[] tiles)
        {
            var document = new OsdDesignDocument { Name = name, Width = 320, Columns = 2 };
            foreach (var tile in tiles) document.Tiles.Add(tile);
            return document.ToJson();
        }

        [TestMethod]
        public async Task DeletingAProfileKeepsTheLastOne()
        {
            var created = await _service.CreateProfileAsync("Doomed", TwoMetrics, null, null);
            int count = (await _service.GetLibraryAsync()).Profiles.Count;

            var library = await _service.DeleteProfileAsync("Doomed");

            Assert.AreEqual(count - 1, library.Profiles.Count);
            Assert.IsFalse(library.Profiles.Any(profile => profile.Id == created.Profile.Id));
            var unknown = await Assert.ThrowsExactlyAsync<OverlayDesignAuthoringException>(() => _service.GetProfileAsync("Doomed"));
            StringAssert.Contains(unknown.Message, "There is no tile profile 'Doomed'");
        }

        [TestMethod]
        public async Task PreviewsRenderSavedProfilesAndUnsavedDocuments()
        {
            await _service.CreateProfileAsync("Preview", TwoMetrics, null, null);

            var saved = await _service.RenderPreviewAsync("Preview", null, liveValues: false);
            var draft = await _service.RenderPreviewAsync(null, @"{ ""tiles"": [ { ""kind"": ""text"", ""text"": ""Draft"" } ] }", liveValues: true);

            await _service.CreateProfileAsync("Template preview", null, "benchmark", null);
            var template = await _service.RenderPreviewAsync("Template preview", null, liveValues: false);
            foreach (var (name, preview) in new[] { ("saved", saved), ("draft", draft), ("template", template) })
            {
                CollectionAssert.AreEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, preview.PngBytes.Take(4).ToArray(), "A PNG image.");
                Assert.IsTrue(preview.Width > 0 && preview.Height > 0);
                if (TestContext?.ResultsDirectory == null) continue;
                string path = Path.Combine(TestContext.ResultsDirectory, "tile-preview-" + name + ".png");
                File.WriteAllBytes(path, preview.PngBytes);
                TestContext.AddResultFile(path);
            }
            Assert.AreEqual("demo", saved.Values);
            Assert.AreEqual(2, saved.Tiles.Count);
            Assert.AreEqual("0", saved.Tiles[0].Path);
            Assert.IsTrue(saved.Tiles[1].X > saved.Tiles[0].X, "The two half-width tiles sit side by side.");
            Assert.AreEqual("live", draft.Values);
            Assert.AreEqual(1, draft.Tiles.Count);
        }

        // Neither the replayed snapshot nor the first poll after the request may reach the preview.
        [TestMethod]
        public async Task LivePreviewsShowReadingsFromAfterTheRequest()
        {
            await _service.CreateProfileAsync("Live", TwoMetrics, null, null);
            var expected = await _service.RenderPreviewAsync("Live", null, liveValues: true);

            _telemetry.SetLastSnapshot(null);
            _telemetry.Polls = [99, 61];
            var preview = await _service.RenderPreviewAsync("Live", null, liveValues: true);

            Assert.AreEqual("live", preview.Values);
            CollectionAssert.AreEqual(expected.PngBytes, preview.PngBytes);
        }

        [TestMethod]
        public async Task TheSourceCatalogListsReadingsAndFamilies()
        {
            var catalog = await _service.GetSourcesAsync();

            Assert.IsTrue(catalog.Sources.Any(source => source.Key == "sensor:gpu" && source.SemanticKey == "gpuTemp"));
            var family = catalog.Groups.Single();
            Assert.AreEqual(4, family.MemberCount);
            Assert.AreEqual(family.Key, catalog.Sources.First(source => source.Name == "Core #0").GroupKey);
            Assert.IsTrue(_service.GetTemplates().Any(template => template.Id == "minimal"));
            StringAssert.Contains(_service.GetDesignGuide(), "## Tile document");
        }

        private static string OverlayRuntimeDesignCanonical(string json) => JObject.Parse(json).ToString(Newtonsoft.Json.Formatting.None);

        private sealed class FakeEditorHost : IOverlayDesignEditorHost
        {
            public OverlayDesignEditorState State { get; set; }
            public List<string> Reloads { get; } = new List<string>();

            public Task<bool> ReloadAsync(string profileId)
            {
                Reloads.Add(profileId);
                return Task.FromResult(true);
            }

            public Task OpenAsync(string profileId) => Task.CompletedTask;
        }

        private sealed class FakeTelemetry : IOverlayTelemetryService
        {
            private readonly BehaviorSubject<OverlayTelemetrySnapshot> _snapshots;

            public FakeTelemetry()
            {
                _snapshots = new BehaviorSubject<OverlayTelemetrySnapshot>(Snapshot(61));
            }

            /// <summary>The GPU temperature of each poll after a lease.</summary>
            public double[] Polls { get; set; } = [61, 61];

            /// <summary>The snapshot the stream replays to a new subscriber.</summary>
            public void SetLastSnapshot(double? gpu) => _snapshots.OnNext(Snapshot(gpu));

            private static OverlayTelemetrySnapshot Snapshot(double? gpu) => new(DateTime.UtcNow,
                new Dictionary<string, double?> { ["sensor:fps"] = 144, ["sensor:gpu"] = gpu });

            /// <summary>The four cores are two P-cores and two E-cores.</summary>
            public bool Hybrid { get; set; }

            public IObservable<OverlayTelemetrySnapshot> Snapshots => _snapshots.AsObservable();

            public Task<IReadOnlyList<OverlayTelemetrySource>> GetSourcesAsync()
            {
                var sources = new List<OverlayTelemetrySource>
                {
                    new OverlayTelemetrySource { Id = "sensor:fps", Name = "Framerate", Unit = "FPS", Category = "Performance", SemanticKey = "fps" },
                    new OverlayTelemetrySource { Id = "sensor:gpu", Name = "GPU Core", Unit = "°C", Category = "Graphics", SemanticKey = "gpuTemp" }
                };
                for (int core = 0; core < 4; core++)
                    sources.Add(new OverlayTelemetrySource
                    {
                        Id = "sensor:core" + core, Name = "Core #" + core, Unit = "MHz", Category = "Processor",
                        HardwareName = "Test CPU", DeviceKey = "device:cpu", GroupKey = "core-clocks", GroupName = "Core clocks", GroupOrder = core,
                        CoreType = !Hybrid ? null : core < 2 ? "P" : "E"
                    });
                return Task.FromResult<IReadOnlyList<OverlayTelemetrySource>>(sources);
            }

            public IDisposable AcquirePreview()
                => Observable.Interval(TimeSpan.FromMilliseconds(50)).Zip(Polls, (_, gpu) => Snapshot(gpu)).Subscribe(_snapshots.OnNext);

            public void Dispose() => _snapshots.Dispose();
        }
    }
}
