using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CapFrameX.Contracts.Localization;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Test.Integration
{
    [TestClass]
    public class OverlayDesignStarterCatalogTest
    {
        private static readonly string[] SlickPresetIds =
        {
            "Slick-Overlay-Vertical-Panel", "Slick-Overlay-Wide-3-Rows", "Slick-Overlay-Compact-2x2", "Slick-Overlay-Single-Line"
        };
        private static readonly string[] AnimePresetIds = { "Anime-Cherry-Blossom", "Anime-Neon-Night", "Anime-Lunar" };
        private static readonly string[] DuolinePresetIds =
        {
            "DUOLINE-Radeon-Ryzen", "DUOLINE-GeForce-Ryzen", "DUOLINE-Radeon-Intel", "DUOLINE-GeForce-Intel", "DUOLINE-Arc-Intel"
        };
        private static readonly string[] BluelinePresetIds = { "BLUELINE-Core-Ultra-X9", "BLUELINE-Core-Ultra-X7", "BLUELINE-Core-Ultra-X5" };
        private static readonly string[] BluelineCorePresetIds = { "BLUELINE-Core-9", "BLUELINE-Core-7", "BLUELINE-Core-5" };
        private string _folder;
        private string LibraryPath => Path.Combine(_folder, "OverlayDesigns", "profiles.json");

        [TestInitialize]
        public void Initialize() => _folder = Path.Combine(Path.GetTempPath(), "CapFrameX-starter-design-tests", Guid.NewGuid().ToString("N"));

        [TestCleanup]
        public void Cleanup()
        {
            if (File.Exists(LibraryPath)) File.SetAttributes(LibraryPath, FileAttributes.Normal);
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [TestMethod]
        public void CatalogUpgradeAddsOnlyNewDesignsAndNeverResurrectsDeletedStarters()
        {
            var oldStarter = new OverlayDesignStarterProfile("old-fixture", Design("minimal", 400), 1);
            var newStarter = new OverlayDesignStarterProfile("new-fixture", Design("compact", 480), 2);
            var store = Open();
            var custom = store.Create("My design", Design("benchmark", 640));
            Assert.IsTrue(store.EnsureStarterProfiles(new[] { oldStarter }, 1));
            store.Delete(oldStarter.Id);
            store.SetActive(custom.Id);
            Assert.IsTrue(store.EnsureStarterProfiles(new[] { oldStarter, newStarter }, 2));
            Assert.AreEqual(2, store.Profiles.Count);
            Assert.IsFalse(store.Profiles.Any(profile => profile.Id == oldStarter.Id));
            Assert.IsTrue(store.Profiles.Any(profile => profile.Id == newStarter.Id));
            Assert.AreEqual(custom.Id, store.ActiveProfileId);
            store.Delete(newStarter.Id);
            var reopened = Open();
            Assert.IsTrue(reopened.EnsureStarterProfiles(new[] { oldStarter, newStarter }, 2));
            Assert.AreEqual(1, reopened.Profiles.Count);
        }

        [TestMethod]
        [DataRow("original")]
        [DataRow("older-original")]
        [DataRow("edited")]
        [DataRow("renamed")]
        [DataRow("deleted")]
        [DataRow("same-name")]
        public void CatalogCorrectionUpdatesOnlyTheKnownOriginalAndPreservesSelection(string state)
        {
            // The correction knows two earlier revisions and replaces either of them unmodified.
            string olderJson = Design("minimal", 360);
            string originalJson = Design("minimal", 400);
            var original = new OverlayDesignStarterProfile("revision-fixture", state == "older-original" ? olderJson : originalJson, 4);
            var corrected = new OverlayDesignStarterProfile("revision-fixture", Design("minimal", 480), 4,
                OverlayDesignStarterProfile.ComputeDesignHash(olderJson), OverlayDesignStarterProfile.ComputeDesignHash(originalJson));
            var store = Open();
            var custom = store.Create("My custom design", Design("benchmark", 640));
            Assert.IsTrue(store.EnsureStarterProfiles(new[] { original }, 4));
            store.SetActive(original.Id);
            if (state == "edited") store.Save(original.Id, Design("minimal", 420));
            if (state == "renamed") store.Rename(original.Id, "My renamed design");
            if (state == "deleted" || state == "same-name")
            {
                store.Delete(original.Id);
                store.SetActive(custom.Id);
            }
            if (state == "same-name") store.Create(original.Name, originalJson);
            var before = store.Profiles.ToArray();
            string selected = store.ActiveProfileId;

            var upgraded = Open();
            Assert.IsTrue(upgraded.EnsureStarterProfiles(new[] { corrected }, 5));
            Assert.AreEqual(before.Length, upgraded.Profiles.Count);
            Assert.AreEqual(selected, upgraded.ActiveProfileId);
            foreach (var profile in before)
            {
                Assert.AreEqual(profile.Name, upgraded.Get(profile.Id).Name);
                bool replaced = (state == "original" || state == "older-original") && profile.Id == original.Id;
                Assert.AreEqual(replaced ? corrected.DesignJson : profile.DesignJson,
                    upgraded.Get(profile.Id).DesignJson);
            }
            Assert.AreEqual(5, (int)JObject.Parse(File.ReadAllText(LibraryPath))["StarterCatalogVersion"]);
            string updatedBytes = File.ReadAllText(LibraryPath);
            Assert.IsTrue(Open().EnsureStarterProfiles(new[] { corrected }, 5));
            Assert.AreEqual(updatedBytes, File.ReadAllText(LibraryPath));
        }

        [TestMethod]
        [DataRow("original", true)]
        [DataRow("renamed", false)]
        [DataRow("edited", false)]
        [DataRow("name-taken", false)]
        public void CatalogUpgradeRenamesOnlyAnUnmodifiedStarterWhoseNewNameIsFree(string state, bool replaced)
        {
            // Version eighteen renamed hardware starters: the corrected design keeps the profile ID of
            // the former preset and replaces it under its former name only.
            string originalJson = WithName(Design("minimal", 400), "OLD - Model 1234");
            var original = new OverlayDesignStarterProfile("old-preset", originalJson, 4);
            var corrected = new OverlayDesignStarterProfile("new-preset", "old-preset", WithName(Design("minimal", 480), "NEW - Series"), 4,
                new[] { OverlayDesignStarterProfile.ComputeDesignHash(originalJson) })
            {
                PreviousNames = new[] { "OLD - Model 1234" }
            };
            Assert.AreEqual(original.Id, corrected.Id);
            var store = Open();
            Assert.IsTrue(store.EnsureStarterProfiles(new[] { original }, 4));
            store.SetActive(original.Id);
            if (state == "renamed") store.Rename(original.Id, "My model");
            if (state == "edited") store.Save(original.Id, WithName(Design("minimal", 420), original.Name));
            if (state == "name-taken") store.Create("new - series", Design("compact", 480));
            var before = store.Get(original.Id);
            string selected = store.ActiveProfileId;

            var upgraded = Open();
            Assert.IsTrue(upgraded.EnsureStarterProfiles(new[] { corrected }, 5));
            var profile = upgraded.Get(original.Id);
            Assert.AreEqual(replaced ? corrected.Name : before.Name, profile.Name);
            Assert.AreEqual(replaced ? corrected.DesignJson : before.DesignJson, profile.DesignJson);
            Assert.AreEqual(selected, upgraded.ActiveProfileId);
            Assert.AreEqual(upgraded.Profiles.Count, Open().Profiles.Count, "The upgraded library must load again.");
        }

        [TestMethod]
        public void GenericHardwareStartersKeepTheProfilesOfTheModelSpecificDesignsTheyReplace()
        {
            foreach (var (presetId, formerPresetId, formerName) in new[]
            {
                ("RTX-50-Ryzen-3D-APEX", "RTX-5090-9800X3D-APEX", "APEX - RTX 5090 + 9800X3D"),
                ("AMD-Ryzen-Radeon-REDLINE", "AMD-Ryzen-Radeon-REDLINE", "REDLINE - Ryzen 7 9800X3D + Radeon"),
                ("RTX-50-Core-Ultra-FUSION-ARL", "RTX-5090-Core-Ultra-285K-FUSION", "FUSION - RTX 5090 + Core Ultra 9 285K")
            })
            {
                var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
                Assert.AreEqual(new OverlayDesignStarterProfile(formerPresetId, starter.DesignJson).Id, starter.Id, presetId);
                CollectionAssert.AreEqual(new[] { formerName }, starter.PreviousNames.ToArray(), presetId);
            }
        }

        [TestMethod]
        public void BluelineCoreUltraX9KeepsTheProfileOfBluelineNovaLake()
        {
            // Version thirty-seven turned the one design named after the Nova Lake family into a design per
            // Core Ultra badge. The X9 design keeps the profile of the former one, so an unmodified copy
            // becomes it; X7 and X5 are profiles of their own that the upgrade adds.
            var starters = BluelinePresetIds.Select(presetId => OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId)).ToArray();
            Assert.AreEqual(new OverlayDesignStarterProfile("BLUELINE-Nova-Lake", starters[0].DesignJson).Id, starters[0].Id);
            CollectionAssert.AreEqual(new[] { "BLUELINE - Nova Lake" }, starters[0].PreviousNames.ToArray());
            Assert.AreEqual(29, starters[0].IntroducedInVersion);
            foreach (var starter in starters.Skip(1))
            {
                Assert.AreEqual(new OverlayDesignStarterProfile(starter.PresetId, starter.DesignJson).Id, starter.Id, starter.PresetId);
                Assert.AreEqual(0, starter.PreviousNames.Count, starter.PresetId);
                Assert.AreEqual(37, starter.IntroducedInVersion, starter.PresetId);
            }
            // The profile lists show the flagship first, and the designs of the Core 9, 7 and 5 after
            // those of the Core Ultra X badges.
            var listed = OverlayDesignStarterCatalog.Profiles.Select(profile => profile.PresetId).ToList();
            CollectionAssert.AreEqual(BluelinePresetIds.Concat(BluelineCorePresetIds).ToArray(),
                listed.Skip(listed.IndexOf(BluelinePresetIds[0])).Take(6).ToArray());
            foreach (string presetId in BluelineCorePresetIds)
            {
                var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
                Assert.AreEqual(new OverlayDesignStarterProfile(presetId, starter.DesignJson).Id, starter.Id, presetId);
                Assert.AreEqual((0, 37), (starter.PreviousNames.Count, starter.IntroducedInVersion), presetId);
            }

            // A copy of the former design that was edited or renamed stays the user's own.
            var edited = new OverlayDesignProfile(starters[0].Id, "BLUELINE - Nova Lake", Design("minimal", 400), DateTime.UtcNow);
            Assert.IsFalse(starters[0].CanUpdate(edited));
        }

        [TestMethod]
        [DataRow(2, 3)]
        [DataRow(3, 4)]
        [DataRow(5, 6)]
        [DataRow(6, 7)]
        [DataRow(16, 17)]
        [DataRow(17, 18)]
        [DataRow(18, 19)]
        [DataRow(19, 20)]
        [DataRow(20, 21)]
        [DataRow(21, 22)]
        [DataRow(22, 23)]
        [DataRow(23, 24)]
        [DataRow(24, 25)]
        [DataRow(26, 27)]
        [DataRow(27, 28)]
        [DataRow(28, 29)]
        [DataRow(29, 30)]
        [DataRow(30, 31)]
        [DataRow(31, 32)]
        [DataRow(32, 33)]
        [DataRow(33, 34)]
        [DataRow(35, 36)]
        [DataRow(36, 37)]
        [DataRow(37, 38)]
        public void VersionUpgradeAddsOnlyNewProfilesAndPreservesTheExistingLibrary(int previousVersion, int targetVersion)
        {
            var catalog = OverlayDesignStarterCatalog.Profiles.Where(profile => profile.IntroducedInVersion <= targetVersion).ToArray();
            var newStarters = catalog.Where(profile => profile.IntroducedInVersion == targetVersion).ToArray();
            string[] expectedIds = targetVersion switch
            {
                3 => new[] { "core-types-overview", "core-types-compact", "core-types-thermal" },
                // Version four also added the Ryzen 9600X and 9800X3D badges, which the editor palette replaced.
                4 => new[] { "RTX-50-Ryzen-3D-APEX", "AMD-Ryzen-Radeon-REDLINE", "RTX-50-Core-Ultra-FUSION-ARL" },
                6 => new[] { "Panther-Lake-Arc-Aurora", "OLED-Minimal" },
                17 => SlickPresetIds,
                18 => new[] { "RTX-50-Core-FUSION-RPL", "RTX-50-Ryzen-FUSION" },
                19 or 20 or 21 or 22 or 23 or 31 or 33 or 34 or 38 => Array.Empty<string>(),
                24 => AnimePresetIds,
                25 => DuolinePresetIds,
                27 => new[] { "Blackwell-Thermals-RTX-5090" },
                28 => new[] { "Blackwell-Thermals-RTX-5080", "Blackwell-Thermals-RTX-5070", "Blackwell-Thermals-RTX-5060" },
                // Shipped as "BLUELINE - Nova Lake"; version thirty-seven made it the X9 design.
                29 => new[] { "BLUELINE-Core-Ultra-X9" },
                30 => new[] { "Performance-Strip" },
                32 => new[] { "AQUALINE-GeForce-RTX" },
                36 => new[] { "Capture-Session" },
                37 => new[] { "BLUELINE-Core-Ultra-X7", "BLUELINE-Core-Ultra-X5" }.Concat(BluelineCorePresetIds).ToArray(),
                _ =>new[] { "NVIDIA-GeForce-RTX-GREENLINE", "ICELINE-Vertical" }
            };
            CollectionAssert.AreEquivalent(expectedIds,
                newStarters.Select(profile => profile.PresetId).ToArray());

            bool EnsureProfiles(OverlayDesignProfileStore library) => targetVersion == OverlayDesignStarterCatalog.Version
                ? OverlayDesignStarterCatalog.EnsureProfiles(library)
                : library.EnsureStarterProfiles(catalog, targetVersion);

            var store = Open();
            Assert.IsTrue(store.EnsureStarterProfiles(catalog.Where(profile => profile.IntroducedInVersion <= previousVersion).ToArray(), previousVersion));
            var deleted = catalog.Where(profile => profile.PresetId == "compact" || profile.PresetId == "turquoise-compact").ToArray();
            foreach (var starter in deleted) store.Delete(starter.Id);
            var edited = catalog.Single(profile => profile.PresetId == "benchmark");
            store.Rename(edited.Id, "My edited benchmark");
            store.Save(edited.Id, Design("benchmark", 920));
            store.Create("My custom capture", Design("minimal", 520));
            store.SetActive(edited.Id);
            var beforeUpgrade = store.Profiles.ToArray();
            Assert.AreEqual(previousVersion, (int)JObject.Parse(File.ReadAllText(LibraryPath))["StarterCatalogVersion"]);

            var upgraded = Open();
            Assert.IsTrue(EnsureProfiles(upgraded));
            Assert.AreEqual(beforeUpgrade.Length + expectedIds.Length, upgraded.Profiles.Count);
            CollectionAssert.AreEquivalent(newStarters.Select(profile => profile.Id).ToArray(),
                upgraded.Profiles.Where(profile => beforeUpgrade.All(previous => previous.Id != profile.Id))
                    .Select(profile => profile.Id).ToArray());
            foreach (var previous in beforeUpgrade)
            {
                Assert.AreEqual(previous.Name, upgraded.Get(previous.Id).Name);
                Assert.AreEqual(previous.DesignJson, upgraded.Get(previous.Id).DesignJson);
            }
            Assert.IsFalse(upgraded.Profiles.Any(profile => deleted.Any(starter => starter.Id == profile.Id)),
                "Deleted designs from catalog versions one and two must remain deleted.");
            Assert.AreEqual(edited.Id, upgraded.ActiveProfileId);
            Assert.AreEqual(targetVersion, (int)JObject.Parse(File.ReadAllText(LibraryPath))["StarterCatalogVersion"]);

            string upgradedBytes = File.ReadAllText(LibraryPath);
            Assert.IsTrue(EnsureProfiles(upgraded));
            Assert.IsTrue(EnsureProfiles(Open()));
            Assert.AreEqual(upgradedBytes, File.ReadAllText(LibraryPath), "Repeated upgrades must not rewrite or duplicate profiles.");

            foreach (var starter in newStarters) upgraded.Delete(starter.Id);
            string deletedBytes = File.ReadAllText(LibraryPath);
            var reopened = Open();
            Assert.IsTrue(EnsureProfiles(reopened));
            Assert.AreEqual(beforeUpgrade.Length, reopened.Profiles.Count);
            Assert.IsFalse(reopened.Profiles.Any(profile => newStarters.Concat(deleted).Any(starter => starter.Id == profile.Id)));
            Assert.AreEqual(edited.Id, reopened.ActiveProfileId);
            Assert.AreEqual(deletedBytes, File.ReadAllText(LibraryPath), "Deleted starters must not be installed again.");
        }

        [TestMethod]
        public void CatalogUpgradeListsShippedDesignsInCatalogOrderAndKeepsTheUsersOwnProfilesInPlace()
        {
            // A library that grew with the catalog: every version appended its designs, so FUSION RPL
            // and FUSION Ryzen ended up behind the Slick Overlay designs instead of beside FUSION ARL.
            var catalog = OverlayDesignStarterCatalog.Profiles;
            var store = Open();
            var grown = catalog.Where(profile => profile.IntroducedInVersion <= 18).OrderBy(profile => profile.IntroducedInVersion).ToArray();
            Assert.IsTrue(store.EnsureStarterProfiles(grown, 18));
            CollectionAssert.AreEqual(grown.Select(profile => profile.Id).ToArray(), store.Profiles.Select(profile => profile.Id).ToArray());
            var deleted = catalog.Single(profile => profile.PresetId == "compact");
            store.Delete(deleted.Id);
            var custom = store.Create("My capture", Design("minimal", 520));
            var renamed = catalog.Single(profile => profile.PresetId == "turquoise-wide");
            store.Rename(renamed.Id, "My turquoise");

            var upgraded = Open();
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(upgraded));

            var ids = upgraded.Profiles.Select(profile => profile.Id).ToList();
            Assert.AreEqual(ids.Count - 1, ids.IndexOf(custom.Id), "The user's own profile keeps its place.");
            CollectionAssert.AreEqual(catalog.Where(profile => profile.Id != deleted.Id).Select(profile => profile.Id).ToArray(),
                ids.Where(id => id != custom.Id).ToArray(), "The shipped designs follow the catalog order, renamed ones included.");
            Assert.AreEqual("My turquoise", upgraded.Get(renamed.Id).Name);
            int fusion = ids.IndexOf(catalog.Single(profile => profile.PresetId == "RTX-50-Core-Ultra-FUSION-ARL").Id);
            CollectionAssert.AreEqual(new[] { "RTX-50-Core-FUSION-RPL", "RTX-50-Ryzen-FUSION" },
                ids.Skip(fusion + 1).Take(2).Select(id => catalog.Single(profile => profile.Id == id).PresetId).ToArray());
        }

        [TestMethod]
        public void NewShippedDesignJoinsItsGroupBeforeTheUsersOwnProfiles()
        {
            // An upgrade adds a design beside the designs listed around it in the catalog, not at the end.
            var oldStarter = new OverlayDesignStarterProfile("first-fixture", Design("minimal", 400), 1);
            var newStarter = new OverlayDesignStarterProfile("second-fixture", Design("compact", 480), 2);
            var lastStarter = new OverlayDesignStarterProfile("third-fixture", Design("benchmark", 560), 1);
            var store = Open();
            Assert.IsTrue(store.EnsureStarterProfiles(new[] { oldStarter, lastStarter }, 1));
            var custom = store.Create("My design", Design("benchmark", 640));
            Assert.IsTrue(store.EnsureStarterProfiles(new[] { oldStarter, newStarter, lastStarter }, 2));
            CollectionAssert.AreEqual(new[] { oldStarter.Id, newStarter.Id, lastStarter.Id, custom.Id },
                store.Profiles.Select(profile => profile.Id).ToArray());
        }

        [TestMethod]
        [DataRow("RTX-50-Ryzen-3D-APEX", "APEX 3D - RTX 50 Series + Ryzen 3D", false, 4)]
        [DataRow("AMD-Ryzen-Radeon-REDLINE", "REDLINE - Ryzen + Radeon", true, 4)]
        [DataRow("RTX-50-Core-Ultra-FUSION-ARL", "FUSION ARL - RTX 50 Series + Intel Core Ultra", true, 4)]
        [DataRow("RTX-50-Core-FUSION-RPL", "FUSION RPL - RTX 50 Series + Intel Core", true, 18)]
        [DataRow("RTX-50-Ryzen-FUSION", "FUSION Ryzen - RTX 50 Series + Ryzen", true, 18)]
        [DataRow("Panther-Lake-Arc-Aurora", "Panther Lake - Arc Aurora", false, 6)]
        [DataRow("BLUELINE-Core-Ultra-X9", "BLUELINE - Core Ultra X9", true, 29)]
        [DataRow("BLUELINE-Core-Ultra-X7", "BLUELINE - Core Ultra X7", true, 37)]
        [DataRow("BLUELINE-Core-Ultra-X5", "BLUELINE - Core Ultra X5", true, 37)]
        [DataRow("BLUELINE-Core-9", "BLUELINE - Core 9", true, 37)]
        [DataRow("BLUELINE-Core-7", "BLUELINE - Core 7", true, 37)]
        [DataRow("BLUELINE-Core-5", "BLUELINE - Core 5", true, 37)]
        [DataRow("OLED-Minimal", "OLED Minimal", false, 6)]
        [DataRow("Performance-Strip", "Performance Strip", false, 30)]
        [DataRow("Capture-Session", "Capture Session", true, 36)]
        [DataRow("NVIDIA-GeForce-RTX-GREENLINE", "GREENLINE - GeForce RTX", true, 7)]
        [DataRow("ICELINE-Vertical", "ICELINE - Vertical", true, 7)]
        [DataRow("AQUALINE-GeForce-RTX", "AQUALINE - GeForce RTX", true, 32)]
        [DataRow("DUOLINE-Radeon-Ryzen", "DUOLINE - Radeon + Ryzen", false, 25)]
        [DataRow("DUOLINE-GeForce-Ryzen", "DUOLINE - GeForce RTX + Ryzen", false, 25)]
        [DataRow("DUOLINE-Radeon-Intel", "DUOLINE - Radeon + Intel Core", false, 25)]
        [DataRow("DUOLINE-GeForce-Intel", "DUOLINE - GeForce RTX + Intel Core", false, 25)]
        [DataRow("DUOLINE-Arc-Intel", "DUOLINE - Arc + Intel Core", false, 25)]
        [DataRow("Blackwell-Thermals-RTX-5090", "BLACKWELL THERMALS - RTX 5090", true, 27)]
        [DataRow("Blackwell-Thermals-RTX-5080", "BLACKWELL THERMALS - RTX 5080 & 5070 Ti", true, 28)]
        [DataRow("Blackwell-Thermals-RTX-5070", "BLACKWELL THERMALS - RTX 5070", true, 28)]
        [DataRow("Blackwell-Thermals-RTX-5060", "BLACKWELL THERMALS - RTX 5060 & 5060 Ti 8 GB", true, 28)]
        [DataRow("Anime-Cherry-Blossom", "CHERRY BLOSSOM - Anime", true, 24)]
        [DataRow("Anime-Neon-Night", "NEON NIGHT - Anime", true, 24)]
        [DataRow("Anime-Lunar", "LUNAR - Anime", true, 24)]
        [DataRow("Slick-Overlay-Vertical-Panel", "Slick Overlay - Vertical Panel", true, 17)]
        [DataRow("Slick-Overlay-Wide-3-Rows", "Slick Overlay - Wide 3 Rows", true, 17)]
        [DataRow("Slick-Overlay-Compact-2x2", "Slick Overlay - Compact 2x2", true, 17)]
        [DataRow("Slick-Overlay-Single-Line", "Slick Overlay - Single Line", true, 17)]
        public void HardwareStarterCanBeEditedAndRenderedWithItsEmbeddedGraphics(string presetId, string name, bool hasImages, int introducedInVersion)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            Assert.AreEqual(introducedInVersion, starter.IntroducedInVersion);
            Assert.AreEqual(name, starter.Name);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            Assert.IsTrue(document.IsCanvas);
            Assert.AreEqual(name, document.Name);
            var original = OverlayRuntimeDesign.Parse(starter.Id, starter.Name, starter.DesignJson);
            var runtime = OverlayRuntimeDesign.Parse(starter.Id, starter.Name, document.ToJson());
            CollectionAssert.AreEqual(original.MetricKeys.ToArray(), runtime.MetricKeys.ToArray());
            Assert.AreEqual(original.PixelShift, runtime.PixelShift, "Editing must retain the design's pixel orbit request.");
            Assert.AreEqual((bool?)JObject.Parse(original.TemplateJson)["fullWidth"], (bool?)JObject.Parse(runtime.TemplateJson)["fullWidth"],
                "Editing must retain the design's full width.");
            string[] Images(string json) => JObject.Parse(json).Descendants().OfType<JProperty>()
                .Where(property => property.Name == "dataUri").Select(property => (string)property.Value).ToArray();
            // Compare renderer scenes: editor metadata contains additional copies of each image.
            // APEX, Panther Lake, DUOLINE and OLED Minimal use text and vector elements only, while
            // the other hardware profiles embed PNGs.
            var images = Images(original.TemplateJson);
            Assert.AreEqual(hasImages, images.Length > 0);
            Assert.IsTrue(images.All(uri => uri.StartsWith("data:image/png;base64,", StringComparison.Ordinal)));
            CollectionAssert.AreEqual(images, Images(runtime.TemplateJson), "Editing and rendering must retain every embedded image.");
        }

        [TestMethod]
        [DataRow("RTX-50-Ryzen-3D-APEX", 136.0)]
        [DataRow("AMD-Ryzen-Radeon-REDLINE", 144.0)]
        [DataRow("RTX-50-Core-Ultra-FUSION-ARL", 144.0)]
        [DataRow("RTX-50-Core-FUSION-RPL", 144.0)]
        [DataRow("RTX-50-Ryzen-FUSION", 144.0)]
        public void FramePacingChartIsTwiceAsHighAndReplacesTheUnmodifiedEarlierCopy(string presetId, double height)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            var chart = document.Tiles.Single(tile => tile.Kind == "chart" && tile.Label == "FRAME PACING");
            Assert.AreEqual(height, chart.FrameHeight);

            if (presetId == "AMD-Ryzen-Radeon-REDLINE")
            {
                RevertRedlineToVersionThirty(document);
                // Version nineteen: the GPU block below the CPU tiles, not above them as in version twenty.
                var gpu = document.Tiles.Single(tile => tile.Label == "AMD Radeon GPU");
                var cpuTiles = new[] { "AMD Ryzen CPU", "CORE / THREAD LOADS", "CPU Load Heatmap" }
                    .Select(label => document.Tiles.Single(tile => tile.Label == label)).ToArray();
                foreach (var tile in cpuTiles) tile.Y -= gpu.FrameHeight + document.Gap;
                gpu.Y = cpuTiles[^1].Y + cpuTiles[^1].FrameHeight + document.Gap;
                document.Tiles.Remove(gpu);
                document.Tiles.Insert(document.Tiles.IndexOf(cpuTiles[^1]) + 1, gpu);
                Assert.IsTrue(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                    "An unmodified version-nineteen REDLINE gets the GPU block above its CPU tiles.");
                // Version nineteen also gave REDLINE the core loads below its CPU block.
                var loads = document.Tiles.Where(tile => tile.Label is "CORE / THREAD LOADS" or "CPU Load Heatmap").ToArray();
                Assert.AreEqual(2, loads.Length);
                double top = loads.Min(tile => tile.Y.Value);
                double space = loads.Max(tile => tile.Y.Value + tile.FrameHeight.Value) + document.Gap - top;
                foreach (var tile in loads) document.Tiles.Remove(tile);
                foreach (var tile in document.Tiles.Where(tile => tile.Y >= top)) tile.Y -= space;
                document.CanvasHeight -= space;
                // Its badge image sat in a container of its own, which stored the image four times.
                var cpu = document.Tiles.Single(tile => tile.Label == "AMD Ryzen CPU");
                var image = cpu.Children.Single(tile => tile.Label == "Ryzen badge");
                var container = new OsdDesignTile
                {
                    Kind = "container", Label = "Ryzen badge", Key = null, Padding = 0, BorderWidth = 0, BackgroundColor = "#00000000",
                    X = image.X, Y = image.Y, FrameWidth = image.FrameWidth, FrameHeight = image.FrameHeight
                };
                cpu.Children[cpu.Children.IndexOf(image)] = container;
                image.Label = "Frame and branding";
                image.X = 0;
                image.Y = 0;
                container.Children.Add(image);
            }
            // Before version twenty-three no chart drew the stutter threshold.
            chart.ChartLines = null;
            // Version eighteen: the chart half as high, every tile below it higher up by the difference.
            double bottom = chart.Y.Value + chart.FrameHeight.Value, half = height / 2;
            foreach (var tile in document.Tiles.Where(tile => tile.Y >= bottom - .001)) tile.Y -= half;
            chart.FrameHeight = half;
            document.CanvasHeight -= half;
            var earlier = new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow);
            Assert.IsTrue(starter.CanUpdate(earlier), "An unmodified version-eighteen copy gets the higher chart.");
            Assert.IsFalse(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, starter.DesignJson, DateTime.UtcNow)),
                "The current design is never replaced.");
        }

        [TestMethod]
        public void RedlineNamesItsHardwareAboveTheTilesAndSetsTheRadeonCaptionsOnANeutralBackground()
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "AMD-Ryzen-Radeon-REDLINE");
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");
            OsdDesignTile Tile(string key) => document.EnumerateTiles().Single(tile => tile.Key == key);

            // The installed GPU and CPU by name alone, larger than before and ending where the tiles below them end.
            foreach (var (name, below) in new[] { (Tile("gpuNameShort"), Tile("gpuPower")), (Tile("cpuNameShort"), Tile("cpuPower")) })
            {
                Assert.AreEqual("none", name.LabelPosition, name.Key);
                Assert.AreEqual("right", name.Align, name.Key);
                Assert.AreEqual(18, name.ValueSize, name.Key);
                Assert.AreEqual(below.X + below.FrameWidth, name.X + name.FrameWidth, name.Key);
            }
            // The red captions of the Radeon tiles keep AMD red; their background is neutral instead of red-tinted.
            foreach (string key in new[] { "gpuLoad", "gpuTemp", "gpuClock", "gpuPower" })
            {
                Assert.AreEqual("#ED1C24FF", Tile(key).LabelColor, key);
                Assert.AreEqual("#0A0A0CF5", Tile(key).BackgroundColor, key);
            }
            // The badge stays generic: the housing and wordmarks without a tier or model layer.
            var badge = document.EnumerateTiles().Single(tile => tile.Label == "Ryzen badge");
            Assert.AreEqual("image", badge.Kind);

            RevertRedlineToVersionThirty(document);
            Assert.IsTrue(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An unmodified version-thirty REDLINE gets the new names and Radeon tiles.");
        }

        /// <summary>REDLINE before version thirty-one: "GPU /" and "CPU /" captions before smaller, left-aligned names, red-tinted Radeon tiles.</summary>
        private static void RevertRedlineToVersionThirty(OsdDesignDocument document)
        {
            var tiles = document.EnumerateTiles().ToArray();
            foreach (var (key, x, y, width) in new[] { ("gpuNameShort", 342d, 28d, 164d), ("cpuNameShort", 240d, 14d, 264d) })
            {
                var name = tiles.Single(tile => tile.Key == key);
                name.LabelPosition = "left";
                name.Align = "left";
                name.ValueSize = 12;
                name.X = x;
                name.Y = y;
                name.FrameWidth = width;
                name.FrameHeight = 20;
            }
            foreach (string key in new[] { "gpuLoad", "gpuTemp", "gpuClock", "gpuPower" })
                tiles.Single(tile => tile.Key == key).BackgroundColor = "#140D10DD";
        }

        [TestMethod]
        [DataRow("RTX-50-Core-Ultra-FUSION-ARL", "#6DDBFEFF")]
        [DataRow("RTX-50-Core-FUSION-RPL", "#6DDBFEFF")]
        [DataRow("RTX-50-Ryzen-FUSION", "#ED7618FF")]
        public void FusionFramePacingChartDrawsTheStutterThresholdAndReplacesTheUnmodifiedEarlierCopy(string presetId, string color)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");
            // The frametimes in the design's color under the stutter threshold of the analysis chart.
            var chart = document.Tiles.Single(tile => tile.Kind == "chart" && tile.Label == "FRAME PACING");
            Assert.AreEqual("frametimes", chart.Key);
            Assert.AreEqual(2, chart.ChartLines.Count);
            var values = chart.ChartLines[0];
            Assert.AreEqual(OsdChartLine.ValueKind, values.Kind);
            Assert.AreEqual("frametimes", values.Series);
            Assert.AreEqual(color, values.Color);
            var threshold = chart.ChartLines[1];
            Assert.AreEqual(OsdChartLine.StutterKind, threshold.Kind);
            Assert.AreEqual("frametimes", threshold.Series);
            Assert.AreEqual(OsdChartLine.DefaultStutterFactor, threshold.Factor);
            Assert.AreEqual(OsdChartLine.DefaultStutterColor, threshold.Color);
            Assert.AreEqual("Stutter Threshold", threshold.Label);

            // Version twenty-two: the same chart with the frametimes alone.
            chart.ChartLines = null;
            Assert.IsTrue(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An unmodified version-twenty-two copy gets the stutter threshold.");
        }

        [TestMethod]
        [DataRow("RTX-50-Core-Ultra-FUSION-ARL", true)]
        [DataRow("RTX-50-Core-FUSION-RPL", true)]
        [DataRow("RTX-50-Ryzen-FUSION", false)]
        [DataRow("AMD-Ryzen-Radeon-REDLINE", false)]
        public void CoreLoadStartersBreakDownTheCpuOfTheirFamilyByCoreType(string presetId, bool hybrid)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            // Core loads bind to the CPU's load family on first use, whatever the core count; hybrid
            // CPUs show their P- and E-cores in tiles of their own.
            var groups = document.EnumerateTiles().Where(tile => tile.Kind == "group").ToArray();
            var heatmap = groups.Single(group => group.GroupDisplay == "heatmap");
            Assert.AreEqual("role:cpu-loads", heatmap.GroupKey);
            Assert.IsNull(heatmap.GroupWindowSeconds, "The heatmap keeps the default window.");
            var bars = groups.Where(group => group.GroupDisplay == "bar").ToArray();
            CollectionAssert.AreEqual(hybrid ? new[] { "role:cpu-loads|P", "role:cpu-loads|E" } : new[] { "role:cpu-loads" },
                bars.Select(group => group.GroupKey).ToArray());
            Assert.IsTrue(bars.All(group => group.Key == group.GroupKey && group.GroupBarHeight.HasValue && group.GroupBarWidth == null
                && group.GroupColumns == 32), "The bars spread over the tile: the layout derives their width from the readings.");

            // Hybrid CPUs name the fastest P- and E-core; one core type needs the CPU's max clock only.
            var keys = OverlayRuntimeDesign.Parse(starter.Id, starter.Name, starter.DesignJson).MetricKeys.ToArray();
            string[] clocks = hybrid ? new[] { "cpuPCoreClock", "cpuECoreClock" } : new[] { "cpuClock" };
            CollectionAssert.IsSubsetOf(clocks, keys);
            CollectionAssert.AreEquivalent(clocks, keys.Where(key => key.StartsWith("cpu", StringComparison.Ordinal) && key.EndsWith("Clock", StringComparison.Ordinal)).ToArray());
        }

        [TestMethod]
        [DataRow("NVIDIA-GeForce-RTX-GREENLINE", new[] { "gpuName" })]
        [DataRow("ICELINE-Vertical", new[] { "gpuName", "cpuName" })]
        [DataRow("Slick-Overlay-Vertical-Panel", new[] { "gpuNameShort", "cpuNameShort", "gpuDriver" })]
        [DataRow("Slick-Overlay-Wide-3-Rows", new[] { "gpuNameShort", "cpuNameShort", "gpuDriver" })]
        [DataRow("Slick-Overlay-Compact-2x2", new[] { "gpuNameShort", "cpuNameShort", "gpuDriver" })]
        [DataRow("Slick-Overlay-Single-Line", new[] { "gpuNameShort", "cpuNameShort", "gpuDriver" })]
        [DataRow("RTX-50-Ryzen-3D-APEX", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("AMD-Ryzen-Radeon-REDLINE", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("RTX-50-Core-Ultra-FUSION-ARL", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("RTX-50-Core-FUSION-RPL", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("RTX-50-Ryzen-FUSION", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("AQUALINE-GeForce-RTX", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("DUOLINE-Radeon-Ryzen", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("DUOLINE-GeForce-Ryzen", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("DUOLINE-Radeon-Intel", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("DUOLINE-GeForce-Intel", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("DUOLINE-Arc-Intel", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("Blackwell-Thermals-RTX-5090", new[] { "gpuNameShort" })]
        [DataRow("Blackwell-Thermals-RTX-5080", new[] { "gpuNameShort" })]
        [DataRow("Blackwell-Thermals-RTX-5070", new[] { "gpuNameShort" })]
        [DataRow("Blackwell-Thermals-RTX-5060", new[] { "gpuNameShort" })]
        // The BLUELINE badge shows a tier, X9, X7 or X5, or 9, 7 or 5; the model beside it is the installed one.
        [DataRow("BLUELINE-Core-Ultra-X9", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("BLUELINE-Core-Ultra-X7", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("BLUELINE-Core-Ultra-X5", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("BLUELINE-Core-9", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("BLUELINE-Core-7", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("BLUELINE-Core-5", new[] { "gpuNameShort", "cpuNameShort" })]
        [DataRow("Performance-Strip", new string[0])]
        [DataRow("Capture-Session", new string[0])]
        [DataRow("Anime-Cherry-Blossom", new string[0])]
        [DataRow("Anime-Neon-Night", new string[0])]
        [DataRow("Anime-Lunar", new string[0])]
        public void GenericStarterNamesTheInstalledHardwareAndStaysPortable(string presetId, string[] nameKeys)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            var tiles = document.EnumerateTiles().ToArray();
            foreach (string key in nameKeys)
                Assert.AreEqual(1, tiles.Count(tile => tile.Kind == "metric" && tile.Key == key), key + " must show the name the system reports.");
            // The native metric draws text readouts in the theme text colour whatever their value
            // colour, so each one declares that colour and the editor shows what is rendered.
            foreach (var readout in tiles.Where(tile => tile.Kind == "metric"
                && new[] { "gpuName", "cpuName", "gpuNameShort", "cpuNameShort", "graphicsApi", "gpuDriver" }.Contains(tile.Key)))
                Assert.AreEqual(document.TextColor, readout.ValueColor, readout.Key);
            // Also the bare model numbers the former hardware designs showed: "5090", "9800X3D", "285K", "Ultra 9".
            Assert.IsFalse(tiles.Any(tile => Regex.IsMatch(tile.Label + " " + tile.Text,
                    @"\b(?:[RG]TX|RX)\s*\d{3,4}\b|\bi[3579]-\d{4}|\bRyzen\s+\d|\b[2-5]0[5-9]0\b|\b\d{4}X3D\b|\b\d{3}K\b|\bUltra\s+[3579]\b", RegexOptions.IgnoreCase)),
                "No tile may name a specific CPU or GPU model.");
            var keys = OverlayRuntimeDesign.Parse(starter.Id, starter.Name, starter.DesignJson).MetricKeys;
            Assert.IsFalse(keys.Any(key => key.StartsWith("sensor", StringComparison.Ordinal)),
                "Semantic keys bind on any GPU and CPU; hardware sensor keys would tie the design to one system.");
        }

        [TestMethod]
        [DoNotParallelize] // switches the process-wide overlay language
        [DataRow("Anime-Cherry-Blossom")]
        [DataRow("Anime-Neon-Night")]
        [DataRow("Anime-Lunar")]
        public void AnimeStarterShowsTheChannelNameAndTakesItsLabelsFromCxLang(string presetId)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");
            var tiles = document.EnumerateTiles().ToArray();
            Assert.AreEqual("@channel_name", tiles.Single(tile => tile.Label == "Channel name").Text);
            Assert.AreEqual(2, tiles.Count(tile => tile.Kind == "image"), "The banner and the character whose head rises above it.");

            // Every reading is labelled with a CxLang source text, which the overlay translation knows;
            // a few abbreviations read the same in Korean. Translations never come from the design itself.
            var labels = tiles.Where(tile => tile.Kind is "metric" or "gauge" or "bar" or "chart").Select(tile => tile.Label).ToArray();
            string language = CxLang.Instance.OverlayLanguage;
            try
            {
                CxLang.Instance.SetOverlayLanguage("ko");
                foreach (string label in labels.Except(new[] { "1% Low", "GPU", "CPU", "VRAM" }))
                    Assert.AreNotEqual(label, CxLang.Instance.TranslateOverlay(label), label + " must be a text CxLang translates.");
            }
            finally
            {
                CxLang.Instance.SetOverlayLanguage(language);
            }
            Assert.IsTrue(tiles.All(tile => (tile.Label + tile.Text).All(c => c < '⺀')), "No CJK text outside CxLang.");
        }

        [TestMethod]
        [DataRow("DUOLINE-Radeon-Ryzen", "#ED1C24FF", "#ED7618FF")]
        [DataRow("DUOLINE-GeForce-Ryzen", "#76B900FF", "#ED7618FF")]
        [DataRow("DUOLINE-Radeon-Intel", "#ED1C24FF", "#6DDBFEFF")]
        [DataRow("DUOLINE-GeForce-Intel", "#76B900FF", "#6DDBFEFF")]
        [DataRow("DUOLINE-Arc-Intel", "#B59AFFFF", "#6DDBFEFF")]
        public void DuolineStarterShowsTheGpuAboveTheCpuInTheColorsOfTheirVendors(string presetId, string gpuColor, string cpuColor)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");
            // A block per device under a header in its vendor's color that names the installed model,
            // the GPU above the CPU, then the frame time graph with the current FPS and frame time.
            CollectionAssert.AreEqual(new[] { "GPU", "CPU", "FPS" }, document.Tiles.Select(tile => tile.Label).ToArray());
            void Block(OsdDesignTile block, string color, string nameKey, string[] keys, string memory)
            {
                var header = block.Children[0];
                Assert.AreEqual(nameKey, header.Key);
                Assert.AreEqual(color, header.BackgroundColor, nameKey);
                var rows = block.Children.Skip(1).ToArray();
                CollectionAssert.AreEqual(keys, rows.Select(row => row.Key).ToArray());
                CollectionAssert.AreEqual(new[] { "USAGE", "TEMP", "CLOCK", "POWER", memory }, rows.Select(row => row.Label).ToArray());
                Assert.IsTrue(rows.All(row => row.LabelPosition == "left" && row.ValueColor == color && row.UnitColor == color), nameKey);
            }
            Block(document.Tiles[0], gpuColor, "gpuNameShort", new[] { "gpuLoad", "gpuTemp", "gpuClock", "gpuPower", "vramUsed" }, "VRAM");
            Block(document.Tiles[1], cpuColor, "cpuNameShort", new[] { "cpuLoad", "cpuTemp", "cpuClock", "cpuPower", "ramUsed" }, "RAM");
            Assert.IsTrue(document.Tiles[0].Y + document.Tiles[0].FrameHeight <= document.Tiles[1].Y, "The GPU block sits above the CPU block.");
            CollectionAssert.AreEqual(new[] { "frametimes", "fpsCurrent", "frametimeCurrent" },
                document.Tiles[2].Children.Select(tile => tile.Key).ToArray());
        }

        [TestMethod]
        public void AqualineStarterShowsTheFrameRateTheGpuAndTheCpuOnOutlinedCards()
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "AQUALINE-GeForce-RTX");
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");
            // Three outlined cards below each other: the frame rate, then the GPU and the CPU.
            CollectionAssert.AreEqual(new[] { "Framerate", "GPU", "CPU" }, document.Tiles.Select(tile => tile.Label).ToArray());
            Assert.IsTrue(document.Tiles.All(card => card.Kind == "container" && card.BorderWidth > 0 && card.BorderColor != null
                && card.X == 0 && card.FrameWidth == document.Width), "Every card spans the design and draws its outline.");
            for (int index = 1; index < document.Tiles.Count; index++)
                Assert.IsTrue(document.Tiles[index - 1].Y + document.Tiles[index - 1].FrameHeight < document.Tiles[index].Y, "The cards keep a gap.");
            Assert.AreEqual(document.CanvasHeight, document.Tiles[^1].Y + document.Tiles[^1].FrameHeight);

            // Captions are text tiles, which the renderer draws as heavy as the values; a metric's own label is lighter.
            // Every value is white over its caption in the design's cyan, and both share one frame width.
            void Captioned(OsdDesignTile card, OsdDesignTile value)
            {
                Assert.AreEqual("none", value.LabelPosition, value.Key);
                var caption = card.Children.Single(tile => tile.Kind == "text" && tile.Text == value.Label);
                Assert.AreEqual((value.X, value.FrameWidth), (caption.X, caption.FrameWidth), value.Key + ": the caption is centred below its value.");
                Assert.IsTrue(caption.Y > value.Y, value.Key);
                Assert.AreEqual(document.TextColor, caption.Color, value.Key);
                Assert.AreNotEqual(document.TextColor, value.ValueColor, value.Key);
            }

            // The frame rate card: a speedometer and the heading, the current frame rate large over "FPS", 1% low and
            // average beside it, then the frame time above its graph.
            var framerate = document.Tiles[0];
            Assert.AreEqual("", framerate.Children.Single(tile => tile.Kind == "icon").Glyph);
            var rates = framerate.Children.Where(tile => tile.Kind == "metric").ToArray();
            CollectionAssert.AreEqual(new[] { "fpsCurrent", "fps1pctLow", "fps", "frametimeCurrent" }, rates.Select(tile => tile.Key).ToArray());
            Assert.AreEqual(document.TextColor, rates[0].ValueColor, "The current frame rate has the color of the headings.");
            Assert.IsTrue(rates.Skip(1).All(tile => tile.ValueSize < rates[0].ValueSize), "The current frame rate is the largest value.");
            Captioned(framerate, rates[1]);
            Captioned(framerate, rates[2]);
            var chart = framerate.Children.Single(tile => tile.Kind == "chart");
            Assert.AreEqual("frametimes", chart.Key);
            Assert.IsTrue(chart.Y >= rates[3].Y + rates[3].FrameHeight - 1, "The graph runs below the frame time.");

            // A device card: its mark and the installed model, then usage, temperature and power over clock and
            // memory, separated by thin lines. The GPU's mark is NVIDIA's eye, an image in the design's cyan; the
            // CPU's is a glyph.
            void Device(OsdDesignTile card, string glyph, string nameKey, string[] keys, string[] captions)
            {
                var mark = card.Children[0];
                if (glyph != null)
                    Assert.AreEqual(("icon", glyph), (mark.Kind, mark.Glyph), nameKey);
                else
                    Assert.AreEqual(("image", "NVIDIA logo", "contain"), (mark.Kind, mark.Label, mark.Fit), nameKey);
                var values = card.Children.Where(tile => tile.Kind == "metric").ToArray();
                Assert.AreEqual(nameKey, values[0].Key);
                Assert.IsTrue(mark.X + mark.FrameWidth <= values[0].X, nameKey + ": the mark stands left of the name.");
                CollectionAssert.AreEqual(keys, values.Skip(1).Select(tile => tile.Key).ToArray());
                CollectionAssert.AreEqual(captions, card.Children.Where(tile => tile.Kind == "text").Select(tile => tile.Text).ToArray());
                foreach (var value in values.Skip(1)) Captioned(card, value);
                CollectionAssert.AreEqual(new[] { "%", "°C", "W", "MHz", "GB" }, values.Skip(1).Select(tile => tile.Unit).ToArray());
                Assert.AreEqual(2, values[^1].Digits, "Memory in GB with two decimals.");
                Assert.AreEqual(values[1].Y, values[3].Y, nameKey + ": usage, temperature and power share a row.");
                Assert.AreEqual(values[4].Y, values[5].Y, nameKey + ": clock and memory share the row below.");
                Assert.IsTrue(values[4].Y > values[1].Y, nameKey);
                Assert.AreEqual(3, card.Children.Count(tile => tile.Kind == "image" && tile != mark),
                    nameKey + ": two lines in the upper row, one in the lower.");
            }
            Device(document.Tiles[1], null, "gpuNameShort", new[] { "gpuLoad", "gpuTemp", "gpuPower", "gpuClock", "vramUsed" },
                new[] { "USAGE", "TEMP", "PWR", "CLOCK", "VRAM" });
            Device(document.Tiles[2], "", "cpuNameShort", new[] { "cpuLoad", "cpuTemp", "cpuPower", "cpuClock", "ramUsed" },
                new[] { "USAGE", "TEMP", "PWR", "CLOCK", "RAM" });

            // Version thirty-two: the large frame rate in a frame as high as its font, which cut off the bottom of
            // its digits, and the names in frames that cut off their descenders.
            Assert.IsTrue(rates[0].FrameHeight - rates[0].ValueSize >= 6, "The large frame rate keeps room below its digits.");
            rates[0].Y = 39;
            rates[0].FrameHeight = 58;
            rates[0].ValueSize = 57;
            foreach (var name in document.EnumerateTiles().Where(tile => tile.Key == "gpuNameShort" || tile.Key == "cpuNameShort"))
            {
                Assert.IsTrue(name.FrameHeight - name.ValueSize >= 8, name.Key + " keeps room for descenders.");
                name.FrameHeight = 24;
            }
            Assert.IsTrue(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An unmodified version-thirty-two AQUALINE gets the frames that no longer cut off its texts.");
        }

        [TestMethod]
        public void PantherLakeArcAuroraShowsTheSameReadingsOfTheGpuAndTheCpu()
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "Panther-Lake-Arc-Aurora");
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");

            // Load, temperature, power and clock of the GPU stand above those of the CPU.
            OsdDesignTile Tile(string label) => document.Tiles.Single(tile => tile.Label == label);
            foreach (var (gpu, cpu) in new[] { ("GPU LOAD", "CPU LOAD"), ("GPU TEMP", "CPU TEMP"), ("GPU POWER", "PKG POWER"), ("GPU CLOCK", "MAX CLOCK") })
            {
                Assert.AreEqual((Tile(cpu).X, Tile(cpu).FrameWidth, Tile(cpu).Unit), (Tile(gpu).X, Tile(gpu).FrameWidth, Tile(gpu).Unit), gpu);
                Assert.AreEqual(Tile("GPU LOAD").Y, Tile(gpu).Y, gpu);
            }
            // By its meaning, so the reading of the driver and the one of the telemetry both reach it.
            Assert.AreEqual("gpuTemp", Tile("GPU TEMP").Key);

            // The three memory readings share the last row.
            var memory = new[] { "RAM", "GAME RAM", "SHARED MEM" }.Select(Tile).ToArray();
            Assert.AreEqual(1, memory.Select(tile => (tile.Y, tile.FrameHeight)).Distinct().Count());
            Assert.IsTrue(memory.Zip(memory.Skip(1)).All(pair => pair.First.X + pair.First.FrameWidth + document.Gap == pair.Second.X));
            Assert.AreEqual((0.0, document.Width), (memory[0].X.Value, memory[^1].X.Value + memory[^1].FrameWidth.Value));

            // An unmodified copy of version six, which had no GPU temperature, takes the current one.
            Tile("CPU TEMP").Label = "PACKAGE";
            var clock = Tile("GPU CLOCK");
            document.Tiles.Remove(Tile("GPU TEMP"));
            document.Tiles.Remove(clock);
            clock.X = 122;
            document.Tiles.Insert(document.Tiles.IndexOf(Tile("GPU LOAD")) + 1, clock);
            var power = Tile("GPU POWER");
            var shared = memory[2];
            document.Tiles.Remove(shared);
            (shared.X, shared.Y, shared.FrameWidth, shared.FrameHeight) = (366, power.Y, power.FrameWidth, power.FrameHeight);
            (shared.LabelPosition, shared.ValueSize, shared.Padding) = (power.LabelPosition, power.ValueSize, power.Padding);
            (shared.Color, shared.BackgroundColor) = (power.Color, power.BackgroundColor);
            document.Tiles.Insert(document.Tiles.IndexOf(power) + 1, shared);
            memory[0].FrameWidth = memory[1].FrameWidth = 236;
            memory[1].X = 244;
            Assert.IsTrue(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An unmodified copy gets the GPU temperature.");
            clock.Label = "CLOCK";
            Assert.IsFalse(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An edited copy stays as it is.");
        }

        [TestMethod]
        public void PerformanceStripSpansTheScreenWidth()
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "Performance-Strip");
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");
            // The renderer stretches the design to the screen between the margins and puts it at the bottom
            // edge whatever corner the overlay is anchored to; the renderers read both requests.
            Assert.IsTrue(document.FullWidth);
            Assert.AreEqual("bottom", document.Edge);
            var runtime = OverlayRuntimeDesign.Parse(starter.Id, starter.Name, starter.DesignJson);
            var scene = JObject.Parse(runtime.TemplateJson);
            Assert.AreEqual((true, "bottom"), ((bool?)scene["fullWidth"], (string)scene["edge"]));
            Assert.IsTrue(runtime.NeedsFrametimes, "Both charts draw from the frame feed.");
            Assert.AreEqual(1920.0, document.Width * document.Scale, "Authored at the width of a 1080p screen.");
            Assert.IsTrue(document.Tiles.All(tile => tile.Children.Count == 0), "Plain tiles, so every one stretches on its own.");

            // A frame time chart at the left edge, the frame rate values at the right edge, the middle free for the game,
            // and below them, across the whole width, the frame rate as a frame counter counts it: the frames of the
            // last second, as a smooth curve. Both charts draw labelled grid lines.
            var charts = document.Tiles.Where(tile => tile.Kind == "chart").ToArray();
            CollectionAssert.AreEqual(new[] { "frametimes", "framespersecond" }, charts.Select(chart => chart.Key).ToArray());
            Assert.IsTrue(charts.All(chart => chart.ShowGridLines == true && chart.ShowLabels != false), "Both charts label their grid lines.");
            Assert.AreEqual(0.0, charts[0].X.Value);
            Assert.AreEqual((0.0, document.Width), (charts[1].X.Value, charts[1].FrameWidth.Value));
            var values = document.Tiles.Where(tile => tile.Kind == "metric").ToArray();
            CollectionAssert.AreEqual(new[] { "fps", "fps1pctLow", "fpsCurrent" }, values.Select(value => value.Key).ToArray());
            Assert.AreEqual(document.Width, values[^1].X.Value + values[^1].FrameWidth.Value, "The current frame rate ends at the right edge.");
            Assert.IsTrue(values.All(value => value.Align == "right" && value.LabelPosition == "bottom" && value.Digits == 1),
                "Values keep to the right edge of their tiles, which grow on wider screens.");
            Assert.IsTrue(values[^1].ValueSize > values[0].ValueSize, "The current frame rate is the largest value.");
            Assert.IsTrue(charts[1].Y >= document.Tiles.Where(tile => tile != charts[1]).Max(tile => tile.Y + tile.FrameHeight),
                "The frame rate history runs below every other tile.");
            Assert.AreEqual(document.CanvasHeight, charts[1].Y + charts[1].FrameHeight);

            // Version thirty-four: over bright scenes the one-pixel lines on a 35 % plot were hard to see. Both charts
            // draw a dark plot and outlines and grid lines of 1.5 design units in opaque white, two pixels at 1080p.
            Assert.IsTrue(charts.All(chart => chart.ChartBackgroundColor == "#000000CC" && chart.ChartBorderColor == "#FFFFFFFF"
                && chart.ChartBorderWidth == 1.5), "Both charts draw a dark plot with white lines.");
            Assert.IsTrue(scene.Descendants().OfType<JObject>().Where(widget => (string)widget["type"] == "chart")
                .All(widget => (double?)widget["borderWidth"] == 1.5 * document.Scale), "The renderer receives the line width at the design's scale.");

            // Version thirty-five: both charts draw their lines in green and wider than the one-pixel default, the frame
            // times 1 and the counted frame rate 2 design units, a pixel and a half and three pixels at 1080p.
            Assert.IsTrue(charts.All(chart => chart.Color == "#00FF40FF"), "Both charts draw green lines.");
            CollectionAssert.AreEqual(new double?[] { 1, 2 }, charts.Select(chart => chart.ChartLineWidth).ToArray());
            CollectionAssert.AreEqual(new double?[] { 1.5, 3 }, scene.Descendants().OfType<JObject>()
                .Where(widget => (string)widget["type"] == "chart").Select(widget => (double?)widget["lineWidth"]).ToArray(),
                "The renderer receives the graph line widths at the design's scale.");
            Assert.IsTrue(values.All(value => value.Unit == "" && value.Key.StartsWith("fps", StringComparison.Ordinal)),
                "The values stay semantic keys, bound on every PC, with the unit the binder adds.");

            // Unmodified copies of earlier versions take the current one: version thirty-four had red one-pixel
            // lines, version thirty also its light plot and one-pixel outlines.
            foreach (var chart in charts)
            {
                chart.Color = "#FF3B30FF";
                chart.ChartLineWidth = null;
            }
            Assert.IsTrue(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An unmodified version-thirty-four Performance Strip gets the green and wider lines.");
            foreach (var chart in charts)
            {
                chart.ChartBackgroundColor = "#00000059";
                chart.ChartBorderColor = "#FFFFFFCC";
                chart.ChartBorderWidth = null;
            }
            Assert.IsTrue(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An unmodified version-thirty Performance Strip gets the darker charts and the wider lines.");
            charts[0].Color = "#00FF40FF";
            Assert.IsFalse(starter.CanUpdate(new OverlayDesignProfile(starter.Id, starter.Name, document.ToJson(), DateTime.UtcNow)),
                "An edited copy stays as it is.");
        }

        [TestMethod]
        public void CaptureSessionShowsTheCaptureItsMetricsAndTheRunHistory()
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "Capture-Session");
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");

            // A column of cards a gap apart, each across the design: the CapFrameX header, the capture and its game,
            // the frame rate, timing and latency, the frame pacing and, last, the run history.
            CollectionAssert.AreEqual(new[] { "Header", "Session", "Frame rate", "Timing", "FRAME PACING", "Run History" },
                document.Tiles.Select(tile => tile.Label).ToArray());
            Assert.IsTrue(document.Tiles.All(tile => tile.X == 0 && tile.FrameWidth == document.Width), "Every card spans the design.");
            for (int index = 1; index < document.Tiles.Count; index++)
                Assert.AreEqual(document.Tiles[index - 1].Y + document.Tiles[index - 1].FrameHeight + document.Gap, document.Tiles[index].Y,
                    document.Tiles[index].Label + " keeps the gap to the card above it.");
            Assert.AreEqual(document.CanvasHeight, document.Tiles[^1].Y + document.Tiles[^1].FrameHeight);

            // The CapFrameX banner on the brand blue beside the design's name.
            var header = document.Tiles[0];
            Assert.AreEqual("#0271F9FF", header.BackgroundColor);
            var banner = header.Children.Single(tile => tile.Kind == "image");
            Assert.AreEqual(("contain", 5.0), (banner.Fit, banner.FrameWidth.Value / banner.FrameHeight.Value), "The banner keeps its ratio.");
            Assert.AreEqual("CAPTURE SESSION", header.Children.Single(tile => tile.Kind == "text").Text);

            string[] Keys(OsdDesignTile card) => card.Children.Where(tile => tile.Kind == "metric").Select(tile => tile.Key).ToArray();
            CollectionAssert.AreEqual(new[] { "captureStatus", "captureTimer", "processName", "graphicsApi", "presentMode",
                "frameGenerationFactor", "upscalerVersion" }, Keys(document.Tiles[1]));
            Assert.AreEqual("s", document.Tiles[1].Children.Single(tile => tile.Key == "captureTimer").Unit);
            CollectionAssert.AreEqual(new[] { "fpsCurrent", "frametimeCurrent", "fps", "fps1pctLow", "fps0dot1pctLow", "fpsP1",
                "fpsP0dot2", "frametime" }, Keys(document.Tiles[2]));
            CollectionAssert.AreEqual(new[] { "gpuActiveTime", "cpuActiveTime", "pcLatency", "animationError", "stuttering",
                "gpuActiveDeviation" }, Keys(document.Tiles[3]));
            CollectionAssert.AreEqual(new[] { "ms", "ms", "ms", "ms", "%", "%" }, document.Tiles[3].Children.Select(tile => tile.Unit).ToArray());

            // The current frame rate and frame time are the largest values, the frame rate in the first column and the
            // frame time from the second to the end of the third, under one line of captions and in one size, so their
            // digits and units share a baseline; the cells below them a wider gap away. The statistics are named by
            // their captions: a scale keeps their unit empty when the binder adopts the source's "FPS".
            var rates = document.Tiles[2].Children;
            Assert.IsTrue(rates.Skip(2).All(tile => tile.ValueSize < rates[0].ValueSize), "The current values are the largest.");
            Assert.AreEqual((rates[0].Y, rates[0].FrameHeight, rates[0].LabelSize, rates[0].ValueSize, rates[0].UnitSize),
                (rates[1].Y, rates[1].FrameHeight, rates[1].LabelSize, rates[1].ValueSize, rates[1].UnitSize),
                "Frame rate and frame time share their captions and the baseline of their values.");
            Assert.AreEqual((rates[2].X, rates[2].FrameWidth), (rates[0].X, rates[0].FrameWidth), "The frame rate stands in the first column.");
            Assert.AreEqual((rates[3].X, rates[3].Align), (rates[1].X, rates[1].Align), "The frame time starts in the second column.");
            Assert.AreEqual(rates[4].X + rates[4].FrameWidth, rates[1].X + rates[1].FrameWidth,
                "The frame time takes the third column too, so 16.67 ms keeps the size of the frame rate.");
            Assert.IsTrue(rates[2].Y - (rates[0].Y + rates[0].FrameHeight) > rates[5].Y - (rates[2].Y + rates[2].FrameHeight),
                "The cells below keep more room to the large values than to each other.");
            foreach (var statistic in rates.Where(tile => tile.Key.StartsWith("fps", StringComparison.Ordinal) && tile.Key != "fpsCurrent"))
                Assert.AreEqual(("", (double?)1), (statistic.Unit, statistic.ValueScale), statistic.Key);
            // Every cell of the grids names its value above it, in the captions' color.
            var cells = document.Tiles.Skip(1).Take(3).SelectMany(card => card.Children).Where(tile => tile.LabelPosition == "top").ToArray();
            Assert.AreEqual(17, cells.Length);
            Assert.IsTrue(cells.All(cell => !string.IsNullOrWhiteSpace(cell.Label) && cell.LabelColor == cells[0].LabelColor
                && cell.LabelSize < cell.ValueSize), "Captions are smaller than their values and share one color.");

            // The frame pacing: the frame times and their stutter threshold over labelled grid lines.
            var chart = document.Tiles[4];
            Assert.AreEqual(("chart", "frametimes", true), (chart.Kind, chart.Key, chart.ShowGridLines == true));
            CollectionAssert.AreEqual(new[] { OsdChartLine.ValueKind, OsdChartLine.StutterKind }, chart.ChartLines.Select(line => line.Kind).ToArray());
            Assert.AreEqual(OsdChartLine.DefaultStutterFactor, chart.ChartLines[1].Factor);

            // The run history reserves the three runs the run history setting starts with, so its height never changes
            // during a session; a session of more runs shows the latest ones.
            var runs = document.Tiles[5];
            Assert.IsTrue(runs.IsRunHistory);
            Assert.AreEqual((OsdDesignDocument.RunHistorySourceKey, 3), (runs.Key, runs.RunRows));
            Assert.AreEqual(document.RunHistoryFrameHeight(runs), runs.FrameHeight.Value, 1e-9, "The table reserves the room of every run.");

            var runtime = OverlayRuntimeDesign.Parse(starter.Id, starter.Name, starter.DesignJson);
            Assert.IsTrue(runtime.NeedsFrametimes, "The chart draws from the frame feed.");
            CollectionAssert.Contains(runtime.MetricKeys.ToArray(), OsdDesignDocument.RunHistorySourceKey);
        }

        [TestMethod]
        [DataRow("BLUELINE-Core-Ultra-X9", "Core Ultra X9")]
        [DataRow("BLUELINE-Core-Ultra-X7", "Core Ultra X7")]
        [DataRow("BLUELINE-Core-Ultra-X5", "Core Ultra X5")]
        [DataRow("BLUELINE-Core-9", "Core 9")]
        [DataRow("BLUELINE-Core-7", "Core 7")]
        [DataRow("BLUELINE-Core-5", "Core 5")]
        public void BluelineStarterShowsItsBadgeAndTheLoadAndClockOfEveryCore(string presetId, string model)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            Assert.AreEqual("BLUELINE - " + model, starter.Name);
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");

            // The Series 4 badge of the model stands at the top left at the 8:9 of its artwork.
            // An image is drawn square, so the picture itself carries the rounded corners of the tiles.
            var badge = document.Tiles[0];
            Assert.AreEqual(("image", model + " badge", "contain"), (badge.Kind, badge.Label, badge.Fit));
            Assert.AreEqual((0.0, 0.0, 160.0, 180.0), (badge.X.Value, badge.Y.Value, badge.FrameWidth.Value, badge.FrameHeight.Value));
            var (width, height, pixels) = DecodePng(badge.DataUri);
            Assert.AreEqual((320, 360), (width, height));
            foreach (int corner in new[] { 0, width - 1, (height - 1) * width, height * width - 1 })
                Assert.AreEqual(0, pixels[corner * 4 + 3], "A rounded corner is transparent.");
            Assert.AreEqual(255, pixels[(height / 2 * width + width / 2) * 4 + 3]);
            // The header beside it names the family and the installed processor; the frame rate, its 1% low
            // and the frame time fill the room down to the badge's lower edge.
            var header = document.Tiles[1];
            Assert.AreEqual("container", header.Kind);
            Assert.IsTrue(header.X >= badge.X + badge.FrameWidth && header.X + header.FrameWidth == document.Width);
            CollectionAssert.AreEqual(new[] { "NOVA", "LAKE", null }, header.Children.Select(tile => tile.Kind == "text" ? tile.Text : null).ToArray());
            Assert.AreEqual("cpuNameShort", header.Children[2].Key);
            CollectionAssert.AreEqual(new[] { "fpsCurrent", "fps1pctLow", "frametimeCurrent" }, document.Tiles.Skip(2).Take(3).Select(tile => tile.Key).ToArray());
            foreach (var tile in new[] { document.Tiles[2], document.Tiles[4] })
                Assert.AreEqual(badge.FrameHeight.Value, tile.Y.Value + tile.FrameHeight.Value, tile.Label);

            // The badge sets the colors. A Core Ultra X badge: the blue of the upper rows of its pattern for the
            // P-cores, the violet of the lower rows for the E-cores, the pale blue of "Series 4" for the LP-E
            // cores. A Core badge: the light blue of its brightest rectangles at the upper left, the lavender
            // its numeral ends in and the near-white "Series 4" begins with. Each of them, the header's and the
            // GPU bar's fill and the text color are colors the picture shows.
            string[] types = { "P", "E", "LPE" };
            bool ultra = model.StartsWith("Core Ultra", StringComparison.Ordinal);
            string[] colors = ultra ? new[] { "#3244E3FF", "#9A41D4FF", "#AAE0FEFF" } : new[] { "#3ABDF3FF", "#D0B7FEFF", "#EFFDFEFF" };
            string[] titles = ultra ? new[] { "#777AFFFF", "#D0B7FFFF", "#B7EEFFFF" } : new[] { "#71DBFDFF", "#D0B7FEFF", "#EFFDFEFF" };
            var gpu = document.Tiles.Single(tile => tile.Key == "gpuNameShort");
            foreach (string color in colors.Concat(new[] { header.BackgroundColor, gpu.BackgroundColor, document.TextColor, document.Accent }))
            {
                int red = Convert.ToInt32(color.Substring(1, 2), 16), green = Convert.ToInt32(color.Substring(3, 2), 16), blue = Convert.ToInt32(color.Substring(5, 2), 16);
                Assert.IsTrue(Enumerable.Range(0, width * height).Any(pixel => pixels[pixel * 4 + 3] == 255 && Math.Abs(pixels[pixel * 4] - blue) <= 4
                    && Math.Abs(pixels[pixel * 4 + 1] - green) <= 4 && Math.Abs(pixels[pixel * 4 + 2] - red) <= 4), color + " must be a color of the badge.");
            }
            Assert.AreEqual(colors[0], document.Accent);
            var chart = document.Tiles.Single(tile => tile.Kind == "chart");
            Assert.AreEqual((OsdChartLine.StutterKind, colors[1]), (chart.ChartLines[1].Kind, chart.ChartLines[1].Color), "The stutter threshold in the color of the E-cores.");

            // The loads: a card per core type, as wide as the 8 + 16 + 4 cores of the single compute tile
            // flagship need, side by side in one container across the design, so all tiles below move alike
            // when the bars wrap.
            var cores = document.Tiles.Single(tile => tile.Label == "CPU cores");
            Assert.AreEqual((0.0, document.Width), (cores.X.Value, cores.FrameWidth.Value));
            CollectionAssert.AreEqual(types.Select(type => "role:cpu-loads|" + type).ToArray(), cores.Children.Select(card => card.GroupKey).ToArray());
            CollectionAssert.AreEqual(colors, cores.Children.Select(card => card.Color).ToArray());
            CollectionAssert.AreEqual(titles, cores.Children.Select(card => card.TitleColor).ToArray());
            CollectionAssert.AreEqual(new[] { 8, 16, 4 }, cores.Children.Select(card => card.GroupColumns.Value).ToArray());
            Assert.IsTrue(cores.Children.All(card => card.Key == card.GroupKey && card.IsVerticalGroupBar && card.GroupBarHeight.HasValue
                && card.GroupBarWidth == null && card.GroupShowValues == false && card.GroupShowLabels == false),
                "The bars spread over their card: the layout derives their width from the readings.");
            var widths = cores.Children.Select(card => document.GetGroupBarLayout(card).EffectiveWidth).ToArray();
            Assert.IsTrue(widths.Max() / widths.Min() < 1.25, "The flagship's bars are about as wide on every card: " + string.Join(", ", widths));

            // The clocks as numbers, eight cells to a row and a row per core type under a title in the color of
            // its card's title, in a second container across the design below the loads. A bound group shows
            // its source's unit, so the fixed cell width has room for "5650 MHz".
            var clocks = document.Tiles.Single(tile => tile.Label == "CPU clocks");
            Assert.AreEqual((0.0, document.Width), (clocks.X.Value, clocks.FrameWidth.Value));
            Assert.IsTrue(clocks.Y >= cores.Y + cores.FrameHeight, "The clocks follow the loads.");
            CollectionAssert.AreEqual(types.Select(type => "role:cpu-clocks|" + type).ToArray(), clocks.Children.Select(row => row.GroupKey).ToArray());
            CollectionAssert.AreEqual(titles, clocks.Children.Select(row => row.TitleColor).ToArray());
            for (int index = 0; index < clocks.Children.Count; index++)
            {
                var row = clocks.Children[index];
                Assert.IsTrue(row.Key == row.GroupKey && row.GroupShowValues == true && row.GroupShowLabels == false && row.GroupColumns == 8
                    && row.GroupBarWidth.HasValue && 8 * row.GroupBarWidth.Value + 7 * 4 <= row.FrameWidth, row.GroupKey + ": eight cells to a row.");
                Assert.AreEqual(("MHz", 6000.0), (row.Unit, row.Maximum), row.GroupKey);
                StringAssert.StartsWith(row.TrackColor, colors[index].Substring(0, 7), row.GroupKey + ": the line below the cells in the color of the type.");
                if (index > 0) Assert.IsTrue(row.Y >= clocks.Children[index - 1].Y + clocks.Children[index - 1].FrameHeight, row.GroupKey);
            }
        }

        [TestMethod]
        [DataRow("Core Ultra X")]
        [DataRow("Core ")]
        public void BluelineStartersDifferOnlyInTheirBadgeAndName(string series)
        {
            // One design for the three badges of a series: only the picture and the model in the names change.
            string[] presetIds = series == "Core " ? BluelineCorePresetIds : BluelinePresetIds;
            string Neutral(string presetId)
            {
                var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
                string model = series + presetId.Substring(presetId.Length - 1);
                Assert.AreEqual("BLUELINE - " + model, starter.Name);
                var design = JObject.Parse(starter.DesignJson);
                var badges = design.Descendants().OfType<JProperty>().Where(property => property.Name == "dataUri").ToArray();
                Assert.IsTrue(badges.Length > 0, presetId);
                foreach (var badge in badges) badge.Value = "badge";
                return design.ToString(Formatting.None).Replace(model, "model");
            }
            string flagship = Neutral(presetIds[0]);
            foreach (string presetId in presetIds.Skip(1))
                Assert.AreEqual(flagship, Neutral(presetId), presetId);
            var pictures = presetIds.Select(presetId => OsdDesignDocument.FromJson(
                OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId).DesignJson).Tiles[0].DataUri).ToArray();
            Assert.AreEqual(3, pictures.Distinct().Count());
        }

        [TestMethod]
        public void BluelineSeriesShareTheirLayoutAndDifferInTheirColors()
        {
            // The designs of the Core 9, 7 and 5 are the design of the Core Ultra X badges in other colors:
            // the same tiles in the same places with the same sources.
            static string Layout(OsdDesignDocument document) => string.Join("|", document.EnumerateTiles().Select(tile => string.Join(",",
                tile.Kind, tile.Key, tile.GroupKey, tile.X, tile.Y, tile.FrameWidth, tile.FrameHeight, tile.ValueSize, tile.LabelSize)));
            var ultra = OsdDesignDocument.FromJson(OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == BluelinePresetIds[0]).DesignJson);
            var core = OsdDesignDocument.FromJson(OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == BluelineCorePresetIds[0]).DesignJson);
            Assert.AreEqual(Layout(ultra), Layout(core));
            Assert.AreEqual((ultra.Width, ultra.CanvasHeight, ultra.Scale, ultra.FontFamily), (core.Width, core.CanvasHeight, core.Scale, core.FontFamily));
            Assert.AreNotEqual(ultra.Accent, core.Accent);
            Assert.AreNotEqual(ultra.TileColor, core.TileColor);
        }

        private static (int Width, int Height, byte[] Pixels) DecodePng(string dataUri)
        {
            const string prefix = "data:image/png;base64,";
            StringAssert.StartsWith(dataUri, prefix);
            using var stream = new MemoryStream(Convert.FromBase64String(dataUri.Substring(prefix.Length)));
            var bitmap = new FormatConvertedBitmap(
                BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            return (bitmap.PixelWidth, bitmap.PixelHeight, pixels);
        }

        [TestMethod]
        // The RTX 5090 Founders Edition: four modules above the die, five on each side and two below,
        // partitions A to H counter-clockwise from the bottom right, opposite the pin-1 corner at the top left.
        [DataRow("Blackwell-Thermals-RTX-5090", "right right right right top right top top left top left left left left bottom bottom", -45)]
        // The partner boards of the RTX 5080, 5070 Ti and 5070 turn the package to the right: pin 1 at the
        // top right, partitions from the bottom left, the power stages on the left. A GB205 has no partition D.
        [DataRow("Blackwell-Thermals-RTX-5080", "bottom bottom right right right right top top", -135)]
        [DataRow("Blackwell-Thermals-RTX-5070", "bottom bottom right right right right", -135)]
        // The RTX 5060 board keeps the package upright: partition A on the right, B above.
        [DataRow("Blackwell-Thermals-RTX-5060", "right right top top", -45)]
        public void BlackwellThermalsShowsEveryMemoryModuleAroundTheGpuOnItsBoard(string presetId, string sides, int partitionACorner)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            string[] moduleSides = sides.Split(' ');
            int count = moduleSides.Length;
            var document = OsdDesignDocument.FromJson(starter.DesignJson);
            document.Validate();
            Assert.AreEqual(starter.DesignJson, OverlayRuntimeDesign.Canonicalize(document.ToJson()), "The starter is stored as the editor saves it.");
            CollectionAssert.AreEqual(new[] { "Header", "Board", "Footer" }, document.Tiles.Select(tile => tile.Label).ToArray());

            // The board drawing fills its tile; a reading sits on each memory module and two on the die.
            // PawnIO reports the modules in partition order, so module 2p + m + 1 is partition p's module m.
            var board = document.Tiles[1];
            Assert.AreEqual("image", board.Children[0].Kind);
            Assert.AreEqual((board.FrameWidth, board.FrameHeight), (board.Children[0].FrameWidth, board.Children[0].FrameHeight));
            var modules = board.Children.Where(tile => tile.Key?.StartsWith("vramChipTemp", StringComparison.Ordinal) == true).ToArray();
            CollectionAssert.AreEqual(Enumerable.Range(1, count).Select(module => "vramChipTemp" + module).ToArray(), modules.Select(tile => tile.Key).ToArray());
            var names = Enumerable.Range(0, count).Select(module => $"{(char)('A' + module / 2)}{module % 2}").ToArray();
            CollectionAssert.AreEqual(names, modules.Select(tile => tile.Label).ToArray());
            var die = board.Children.Where(tile => tile.Key is "gpuHotSpot" or "gpuTemp").ToArray();
            Assert.AreEqual(2, die.Length);
            CollectionAssert.AreEqual(new[] { "vramTemp", "vramTempSpread", "gpuPower", "gpuFan" },
                document.Tiles[2].Children.Where(tile => tile.Kind == "metric").Select(tile => tile.Key).ToArray());

            // The modules sit where the board has them, the partitions counter-clockwise from the corner of
            // partition A; no reading covers another.
            (double Left, double Top, double Right, double Bottom) Frame(OsdDesignTile tile)
                => (tile.X.Value, tile.Y.Value, tile.X.Value + tile.FrameWidth.Value, tile.Y.Value + tile.FrameHeight.Value);
            double dieX = die.Average(tile => Frame(tile).Left + tile.FrameWidth.Value / 2);
            double dieY = die.Average(tile => Frame(tile).Top + tile.FrameHeight.Value / 2);
            string Side(OsdDesignTile tile)
            {
                var frame = Frame(tile);
                double dx = (frame.Left + frame.Right) / 2 - dieX, dy = (frame.Top + frame.Bottom) / 2 - dieY;
                return Math.Abs(dx) > Math.Abs(dy) ? (dx < 0 ? "left" : "right") : (dy < 0 ? "top" : "bottom");
            }
            CollectionAssert.AreEqual(moduleSides, modules.Select(Side).ToArray());
            double Angle(OsdDesignTile tile)
            {
                var frame = Frame(tile);
                // Counter-clockwise on screen, starting at the corner of partition A.
                double angle = Math.Atan2(dieY - (frame.Top + frame.Bottom) / 2, (frame.Left + frame.Right) / 2 - dieX) * 180 / Math.PI;
                return (angle - partitionACorner + 720) % 360;
            }
            var counterClockwise = modules.OrderBy(Angle).Select(tile => tile.Label[0]).ToArray();
            CollectionAssert.AreEqual(counterClockwise.OrderBy(partition => partition).ToArray(), counterClockwise);
            var readings = modules.Concat(die).Select(Frame).ToArray();
            for (int i = 0; i < readings.Length; i++)
            for (int j = i + 1; j < readings.Length; j++)
                Assert.IsTrue(readings[i].Right <= readings[j].Left || readings[j].Right <= readings[i].Left
                    || readings[i].Bottom <= readings[j].Top || readings[j].Bottom <= readings[i].Top, $"Readings {i} and {j} overlap.");

            // The modules bind to NVIDIA's per-module temperatures on any machine that reports them.
            var catalog = Enumerable.Range(1, count).Select(module => new OverlayTelemetrySource
            {
                Id = "sensor:GpuNvidia/GPU Memory Temperature #" + module, SemanticKey = "vramChipTemp" + module, Unit = "°C"
            }).Append(new OverlayTelemetrySource
            {
                Id = "sensor:GpuNvidia/GPU Memory Temperature Spread", SemanticKey = "vramTempSpread", Unit = "°C"
            }).ToArray();
            var bound = OverlayRuntimeSourceBinder.Bind(OverlayRuntimeDesign.Parse(starter.Id, starter.Name, starter.DesignJson), catalog);
            var keys = JObject.Parse(bound.TemplateJson).Descendants().OfType<JObject>().Select(node => (string)node["key"]).ToArray();
            CollectionAssert.IsSubsetOf(catalog.Select(source => source.Id).ToArray(), keys);
        }

        [TestMethod]
        [DataRow("NVIDIA-GeForce-RTX-GREENLINE")]
        [DataRow("ICELINE-Vertical")]
        [DataRow("AQUALINE-GeForce-RTX")]
        [DataRow("Slick-Overlay-Vertical-Panel")]
        [DataRow("Slick-Overlay-Wide-3-Rows")]
        [DataRow("Slick-Overlay-Compact-2x2")]
        [DataRow("Slick-Overlay-Single-Line")]
        public void GenericStarterKeepsItsFramerateReadoutsUnitlessWhenBound(string presetId)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var catalog = new[] { ("fpsCurrent", "Framerate"), ("fps1pctLow", "Online1PercentLow"), ("fps", "OnlineAverage") }
                .Select(source => new OverlayTelemetrySource { Id = "metric/" + source.Item2, SemanticKey = source.Item1, Unit = "FPS" })
                .ToArray();
            var bound = OverlayRuntimeSourceBinder.Bind(OverlayRuntimeDesign.Parse(starter.Id, starter.Name, starter.DesignJson), catalog);
            var readouts = JObject.Parse(bound.TemplateJson).Descendants().OfType<JObject>()
                .Where(node => ((string)node["key"])?.StartsWith("metric/", StringComparison.Ordinal) == true).ToArray();
            Assert.AreEqual(3, readouts.Length, "Every framerate readout must bind to its source.");
            // Binding adopts the source unit unless a scale is set. The captions below the values
            // already name them, and a bound "FPS" unit would crowd the large readout.
            Assert.IsTrue(readouts.All(node => (string)node["unit"] == ""), string.Join(", ", readouts.Select(node => (string)node["unit"])));
        }

        [TestMethod]
        public void AdaptedStartersDescribeThemselvesAndCreditTheirAuthorsThroughRenamesAndEdits()
        {
            foreach (var starter in OverlayDesignStarterCatalog.Profiles)
            {
                bool adapted = SlickPresetIds.Contains(starter.PresetId) || starter.PresetId == "NVIDIA-GeForce-RTX-GREENLINE";
                Assert.AreEqual(adapted, starter.Description.Count > 0, starter.PresetId);
                Assert.AreEqual(adapted, starter.Links.Count > 0, starter.PresetId);
                Assert.IsTrue(starter.Links.All(link => link.Uri.IsAbsoluteUri && link.Uri.Scheme == Uri.UriSchemeHttps), starter.PresetId);
            }

            var store = Open();
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(store));
            var panel = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "Slick-Overlay-Vertical-Panel");
            store.Rename(panel.Id, "My corner panel");
            store.Save(panel.Id, Design("minimal", 400));

            var info = OverlayDesignStarterCatalog.Describe(store.Get(panel.Id));
            Assert.AreEqual("My corner panel", info.Name);
            Assert.IsTrue(info.HasDescription);
            Assert.AreEqual(3, info.Description.Count, "Layout, credit and notes.");
            Assert.IsTrue(info.Description.All(paragraph => !paragraph.StartsWith("OverlayDesignStarter_", StringComparison.Ordinal)),
                "Every paragraph resolves to catalog text.");
            StringAssert.Contains(info.Description[1], "HeyOkay");
            CollectionAssert.Contains(info.Links.Select(link => link.Uri.AbsoluteUri).ToArray(), "https://github.com/HeyOkay/Slick-Overlay-for-RTSS");

            var greenline = OverlayDesignStarterCatalog.Describe(store.Get(
                OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "NVIDIA-GeForce-RTX-GREENLINE").Id));
            Assert.AreEqual(2, greenline.Description.Count, "Layout and credit.");
            StringAssert.Contains(greenline.Description[1], "Geralt Benchmarks");
            CollectionAssert.AreEqual(new[] { "https://www.youtube.com/@GeraltBenchmarks" }, greenline.Links.Select(link => link.Uri.AbsoluteUri).ToArray());

            var copy = store.Duplicate(panel.Id, "My copy");
            Assert.IsFalse(OverlayDesignStarterCatalog.Describe(copy).HasDescription, "A copy is the user's own design.");
            var benchmark = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == "benchmark");
            Assert.IsFalse(OverlayDesignStarterCatalog.Describe(store.Get(benchmark.Id)).HasDescription);
        }

        [TestMethod]
        [DataRow("core-types-overview")]
        [DataRow("core-types-compact")]
        [DataRow("core-types-thermal")]
        public void CoreTypeStarterMatchesTheCanonicalGalleryExport(string presetId)
        {
            var starter = OverlayDesignStarterCatalog.Profiles.Single(profile => profile.PresetId == presetId);
            var gallery = OsdDesignPresets.Find(presetId).CreateDocument();
            Assert.AreEqual(3, starter.IntroducedInVersion);
            Assert.IsTrue(gallery.IsCanvas, "Core-type starters must be immediately editable in the tile placement grid.");
            Assert.AreEqual(gallery.Name, starter.Name);
            Assert.IsTrue(JToken.DeepEquals(JToken.Parse(gallery.ToJson()), JToken.Parse(starter.DesignJson)),
                "The embedded starter must be exported from the same gallery document without binding example hardware.");
            var reopened = OsdDesignDocument.FromJson(starter.DesignJson);
            Assert.IsTrue(JToken.DeepEquals(JToken.Parse(gallery.ToJson()), JToken.Parse(reopened.ToJson())),
                "The saved starter must retain the gallery document when reopened.");
        }

        [TestMethod]
        public void FreshLibraryContainsEditableSavedDesignsWithoutOpeningTheDesigner()
        {
            var store = Open();
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(store));
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count, store.Profiles.Count);
            Assert.AreEqual("Benchmark", store.Get(store.ActiveProfileId).Name);
            Assert.IsNull(store.StarterInitializationWarning);
            CollectionAssert.AreEqual(OverlayDesignStarterCatalog.Profiles.Select(p => p.Id).ToArray(), store.Profiles.Select(p => p.Id).ToArray());
            foreach (var profile in store.Profiles)
            {
                var document = OsdDesignDocument.FromJson(profile.DesignJson);
                Assert.IsTrue(document.IsCanvas, profile.Name + " must support immediate tile placement.");
                Assert.AreEqual(profile.Name, document.Name);
                Assert.IsTrue(OverlayDesignStarterCatalog.IsUnmodifiedStarter(profile));
                var runtime = OverlayRuntimeDesign.Parse(profile.Id, profile.Name, profile.DesignJson);
                Assert.IsNotNull(runtime.TemplateJson);
            }
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count, Open().Profiles.Count);
            Assert.AreEqual(OverlayDesignStarterCatalog.Version, (int)JObject.Parse(File.ReadAllText(LibraryPath))["StarterCatalogVersion"]);
        }

        [TestMethod]
        public void MigratingExistingLibraryPreservesCustomSameNameContentsAndSelection()
        {
            var store = Open();
            var benchmark = store.Create("Benchmark", Design("compact", 900));
            var custom = store.Create("My capture", Design("minimal", 720));
            string original = benchmark.DesignJson;
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(store));
            Assert.AreEqual(custom.Id, store.ActiveProfileId);
            Assert.AreEqual(original, store.Get(benchmark.Id).DesignJson);
            Assert.AreEqual(1, store.Profiles.Count(p => p.Name == "Benchmark"));
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count + 1, store.Profiles.Count);
            Assert.IsFalse(OverlayDesignStarterCatalog.IsUnmodifiedStarter(benchmark));
        }

        [TestMethod]
        public void DeletedRenamedAndEditedStartersStayThatWayAfterReopening()
        {
            var store = Open();
            OverlayDesignStarterCatalog.EnsureProfiles(store);
            var compact = store.Profiles.Single(p => p.Name == "Compact");
            store.Delete(compact.Id);
            var benchmark = store.Profiles.Single(p => p.Name == "Benchmark");
            store.Rename(benchmark.Id, "My benchmark");
            store.Save(benchmark.Id, Design("benchmark", 920));
            store.SetActive(benchmark.Id);
            string bytesBefore = File.ReadAllText(LibraryPath);

            var reopened = Open();
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(reopened));
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count - 1, reopened.Profiles.Count);
            Assert.IsFalse(reopened.Profiles.Any(p => p.Id == compact.Id || p.Name == "Benchmark"));
            Assert.AreEqual(920, OsdDesignDocument.FromJson(reopened.Get(benchmark.Id).DesignJson).Width);
            Assert.AreEqual(benchmark.Id, reopened.ActiveProfileId);
            Assert.AreEqual(bytesBefore, File.ReadAllText(LibraryPath), "An initialized library must not be rewritten on startup.");
        }

        [TestMethod]
        public void ConcurrentServiceAndEditorBootstrapCreateOneCatalogAndBothSeeIt()
        {
            var serviceStore = Open();
            var editorStore = Open();
            Task.WaitAll(Task.Run(() => Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(serviceStore))),
                Task.Run(() => Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(editorStore))));
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count, serviceStore.Profiles.Count);
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count, editorStore.Profiles.Count);
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count, Open().Profiles.Count);
            CollectionAssert.AreEqual(serviceStore.Profiles.Select(p => p.Id).ToArray(), editorStore.Profiles.Select(p => p.Id).ToArray());
        }

        [TestMethod]
        public void ReadOnlyLibraryStillLoadsItsExistingProfilesAndCanRetryBootstrapLater()
        {
            var store = Open();
            var custom = store.Create("My rows and tiles", Design("hybrid-compact", 480));
            string original = File.ReadAllText(LibraryPath);
            File.SetAttributes(LibraryPath, FileAttributes.ReadOnly);
            try
            {
                Assert.IsFalse(OverlayDesignStarterCatalog.EnsureProfiles(store));
                Assert.IsNotNull(store.StarterInitializationWarning);
                Assert.AreEqual(custom.Id, store.ActiveProfileId);
                Assert.AreEqual(1, store.Profiles.Count);
                Assert.AreEqual(original, File.ReadAllText(LibraryPath));
            }
            finally { File.SetAttributes(LibraryPath, FileAttributes.Normal); }
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(store));
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count + 1, store.Profiles.Count);
            Assert.IsNull(store.StarterInitializationWarning);
        }

        [TestMethod]
        public void CorruptLibraryAndRecoveryBackupAreNeverReplacedByAutomaticStarters()
        {
            var store = Open();
            var custom = store.Create("Custom", Design("minimal", 400));
            store.Save(custom.Id, Design("minimal", 440));
            File.WriteAllText(LibraryPath, "broken primary");
            var recovered = Open();
            Assert.IsFalse(OverlayDesignStarterCatalog.EnsureProfiles(recovered));
            Assert.IsNotNull(recovered.RecoveryWarning);
            Assert.IsNotNull(recovered.StarterInitializationWarning);
            Assert.AreEqual("broken primary", File.ReadAllText(LibraryPath));
            Assert.AreEqual(400, OsdDesignDocument.FromJson(recovered.Get(custom.Id).DesignJson).Width);
            recovered.Save(custom.Id, recovered.Get(custom.Id).DesignJson);
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(recovered));
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count + 1, recovered.Profiles.Count);
            Assert.AreEqual(1, Directory.GetFiles(Path.GetDirectoryName(LibraryPath), "profiles.corrupt-*.json").Length);
        }

        [TestMethod]
        public void FailedCatalogValidationDoesNotPartiallyInstallProfilesOrAdvanceMarker()
        {
            bool rejectCompact = false;
            string Validate(string json)
            {
                var document = JObject.Parse(json);
                if (rejectCompact && (string)document["name"] == "Compact") throw new InvalidDataException("Fixture invalid starter.");
                return OverlayRuntimeDesign.Canonicalize(json);
            }
            var store = new OverlayDesignProfileStore(_folder, Validate);
            var original = store.Create("Custom", Design("minimal", 400));
            string originalBytes = File.ReadAllText(LibraryPath);
            rejectCompact = true;
            Assert.IsFalse(OverlayDesignStarterCatalog.EnsureProfiles(store));
            Assert.AreEqual(originalBytes, File.ReadAllText(LibraryPath));
            Assert.AreEqual(1, store.Profiles.Count);
            Assert.AreEqual(original.Id, store.ActiveProfileId);
            rejectCompact = false;
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(store));
            Assert.AreEqual(OverlayDesignStarterCatalog.Profiles.Count + 1, store.Profiles.Count);
        }

        [TestMethod]
        public void FullMigratedLibraryDoesNotExceedCapacityOrFillLaterUserDeletions()
        {
            var store = Open();
            store.Create("Custom 0", Design("minimal", 400));
            var library = JObject.Parse(File.ReadAllText(LibraryPath));
            var first = (JObject)library["Profiles"][0];
            var profiles = (JArray)library["Profiles"];
            for (int i = 1; i < OverlayDesignProfileStore.MaximumProfiles; i++)
            {
                var profile = (JObject)first.DeepClone();
                profile["Id"] = Guid.NewGuid().ToString("N"); profile["Name"] = "Custom " + i;
                profiles.Add(profile);
            }
            File.WriteAllText(LibraryPath, library.ToString(Formatting.None));
            store = Open();
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(store));
            Assert.AreEqual(128, store.Profiles.Count);
            store.Delete(store.Profiles.Last().Id);
            var reopened = Open();
            Assert.IsTrue(OverlayDesignStarterCatalog.EnsureProfiles(reopened));
            Assert.AreEqual(127, reopened.Profiles.Count);
            Assert.IsTrue(reopened.Profiles.All(p => p.Name.StartsWith("Custom ")));
        }

        private OverlayDesignProfileStore Open() => new OverlayDesignProfileStore(_folder, OverlayRuntimeDesign.Canonicalize);
        private static string Design(string preset, double width)
        {
            var document = OsdDesignDocument.CreatePreset(preset); document.Width = width; return document.ToJson();
        }
        private static string WithName(string json, string name)
        {
            var document = OsdDesignDocument.FromJson(json); document.Name = name; return document.ToJson();
        }
    }
}
