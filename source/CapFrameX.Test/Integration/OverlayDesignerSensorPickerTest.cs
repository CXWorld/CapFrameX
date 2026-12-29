using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using CapFrameX.Contracts.Localization;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using CapFrameX.View.OverlayDesignAuthoring;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    /// <summary>
    /// The sensor of a tile: one field that searches all sensors, what the tile takes over from another sensor and what
    /// stays the user's own. The searches run through the names and words CapFrameX gives the editor.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class OverlayDesignerSensorPickerTest
    {
        private const string GpuTemperature = "GPU Core/Temperature";
        private const string GpuClock = "GPU Core/Clock";
        private const string CpuClock = "CPU Max/Clock";
        private const string Vrm = "Mainboard VRM (est.)/Temperature";
        private const string Rail = "Mainboard +12V/Voltage";
        private const string Vcore = "Mainboard Vcore/Voltage";
        private const string Fan = "Mainboard CPU Fan/Fan";
        private const string Battery = "Mainboard CMOS Battery/Voltage";
        private const string Standby = "Mainboard AVSB/Voltage";
        private const string StandbyRail = "Mainboard +5VSB/Voltage";

        private string _uiLanguage;

        [TestInitialize]
        public void Initialize()
        {
            _uiLanguage = CxLang.Instance.UiLanguage;
            SetLanguage("en");
        }

        [TestCleanup]
        public void Cleanup() => SetLanguage(_uiLanguage);

        [TestMethod]
        public void TheFieldSaysWhatTheTileShows()
        {
            using var host = new Host(Metric(GpuTemperature));
            Assert.AreEqual("GPU Core", host.Picker.FieldName);
            Assert.AreEqual("NVIDIA GeForce RTX 5090  ·  Temperatures", host.Picker.FieldDetailsText);
            Assert.AreEqual(Key(GpuTemperature), host.Picker.FieldToolTip, "The key is for those who look for it.");
            Assert.IsFalse(host.State<bool>("HasSourceProblem"));

            host.Editor.SelectedElement.Key = OverlaySensorSources.SensorId("AMD Ryzen 7 8840HS w/ Radeon 780M/temperature/CPU Package (Tctl/Tdie)");
            Settle();
            Assert.AreEqual("CPU Package (Tctl/Tdie)", host.Picker.FieldName, "The sensor of another PC keeps its name.");
            Assert.AreEqual("Not on this PC", host.Picker.FieldDetailsText);
            Assert.IsTrue(host.State<bool>("HasSourceProblem"));
        }

        /// <summary>
        /// Templates name sensors by meaning, so that they fit every PC. The overlay looks the sensor up, so the editor must not
        /// say that the PC has none ("gpuLoad · Not on this PC", the owner's laptop, 2026-12-29).
        /// </summary>
        [TestMethod]
        public void AGeneralKeyShowsTheSensorOfThisPcAndStaysGeneral()
        {
            var tile = Metric(GpuTemperature, "GPU TEMP");
            tile.Key = "gpuTemp"; tile.SecondaryKey = "gpuClock"; tile.SecondaryUnit = "MHz";
            using var host = new Host(tile);
            string before = host.Editor.GetTemplateJson();

            Assert.AreEqual("GPU Core", host.Picker.FieldName);
            Assert.AreEqual("Automatic  ·  NVIDIA GeForce RTX 5090  ·  Temperatures", host.Picker.FieldDetailsText);
            Assert.Contains("gpuTemp", host.Picker.FieldToolTip);
            Assert.IsFalse(host.State<bool>("HasSourceProblem"));
            Assert.AreEqual("Automatic  ·  NVIDIA GeForce RTX 5090  ·  Clocks & speed", ((OsdReadingPicker)host.Editor.FindName("SecondarySourcePicker")).FieldDetailsText);

            host.Open();
            Assert.AreEqual(Key(GpuTemperature), host.Marked);
            host.Press(System.Windows.Input.Key.Escape);
            Assert.AreEqual(before, host.Editor.GetTemplateJson(), "Looking at a template does not tie it to this PC.");
            Assert.Contains("\"gpuTemp\"", before);
        }

        /// <summary>
        /// Opened while the button of the double-click was still down, the list did not notice clicks beside it: it stayed open,
        /// and Escape no longer closed it either. A click on the field opens it with the release, and that always worked.
        /// </summary>
        [TestMethod]
        public void ADoubleClickOpensTheListWithTheReleaseOfTheButton()
        {
            using var host = new Host(Metric(GpuTemperature));
            var item = FirstListedTile(host);

            Press(item, 2);
            Settle(50);
            Assert.IsFalse(host.Picker.IsOpen, "The button is still down.");

            Release(item);
            Settle(50);
            Assert.IsTrue(host.Picker.IsOpen);

            host.Picker.IsOpen = false;
            Press(item, 1);
            Release(item);
            Settle(50);
            Assert.IsFalse(host.Picker.IsOpen, "A single click only selects the tile.");
        }

        /// <summary>
        /// The release can miss the editor, on another window. The next click must not open the list then.
        /// </summary>
        [TestMethod]
        public void ALostReleaseOpensNothingLater()
        {
            using var host = new Host(Metric(GpuTemperature));
            var item = FirstListedTile(host);
            var undo = (UIElement)host.Editor.FindName("UndoButton");

            Press(item, 2);
            Press(undo, 1);
            Release(undo);
            Settle(50);
            Assert.IsFalse(host.Picker.IsOpen);
        }

        private static ListBoxItem FirstListedTile(Host host)
        {
            ((TabControl)host.Editor.FindName("PaletteTabs")).SelectedIndex = 1;
            Settle(20);
            return (ListBoxItem)((ListBox)host.Editor.FindName("TileList")).ItemContainerGenerator.ContainerFromIndex(0);
        }

        private static void Press(UIElement element, int clicks)
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            typeof(MouseButtonEventArgs).GetField("_count", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(e, clicks);
            element.RaiseEvent(e);
        }

        private static void Release(UIElement element)
            => element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });

        /// <summary>
        /// Shipped designs show clocks in GHz with a general key. As a bar such a tile said "4500.00" without a unit, with a
        /// range up to 100.
        /// </summary>
        [TestMethod]
        [DataRow("gpuClock")]
        [DataRow("sensor:test/" + GpuClock)]
        public void AClockInGigahertzBecomesABarOfItsSensor(string key)
        {
            var tile = Metric(GpuClock);
            tile.Key = key; tile.Unit = "GHz"; tile.ValueScale = 0.001; tile.Digits = 2;
            using var host = new Host(tile);

            host.Editor.SelectedElement.Kind = "bar";
            Settle();

            var bar = host.Editor.SelectedElement;
            Assert.AreEqual(("MHz", 0, (double?)null), (bar.Unit, bar.Digits, bar.ValueScale));
            Assert.AreEqual((0d, 6000d), (bar.Minimum, bar.Maximum));
        }

        [TestMethod]
        public void ARangeOfAFormerSensorDoesNotComeBack()
        {
            using var host = new Host(Metric(GpuClock));
            host.Editor.SelectedElement.Kind = "bar";
            Settle();
            host.Editor.SelectedElement.Kind = "metric";
            Settle();
            host.Pick(GpuTemperature);
            host.Editor.SelectedElement.Kind = "bar";
            Settle();
            Assert.AreEqual(("°C", 0d, 100d), (host.Editor.SelectedElement.Unit, host.Editor.SelectedElement.Minimum, host.Editor.SelectedElement.Maximum));
        }

        [TestMethod]
        public void ARangeOfTheUserSurvivesAnotherKindOfTile()
        {
            var tile = Metric(GpuTemperature);
            tile.Minimum = 30; tile.Maximum = 95;
            using var host = new Host(tile);

            host.Editor.SelectedElement.Kind = "gauge";
            Settle();
            Assert.AreEqual((30d, 95d), (host.Editor.SelectedElement.Minimum, host.Editor.SelectedElement.Maximum));
        }

        /// <summary>
        /// All voltages have the same unit, but 12 V in a range up to 2 V is a full bar.
        /// </summary>
        [TestMethod]
        [DataRow(Rail, 15d)]
        [DataRow(StandbyRail, 6d)]
        [DataRow(Battery, 4d)]
        [DataRow(Standby, 4d)]
        [DataRow(Vcore, 2d)]
        public void TheRangeOfABarFollowsTheVoltage(string sensor, double maximum)
        {
            var tile = Metric(Vcore);
            tile.Kind = "bar"; tile.Minimum = 0; tile.Maximum = 2;
            using var host = new Host(tile);

            host.Pick(sensor);
            Assert.AreEqual((0d, maximum), (host.Editor.SelectedElement.Minimum, host.Editor.SelectedElement.Maximum));

            host.Editor.SelectedElement.Maximum = 7;
            host.Pick(GpuTemperature);
            host.Editor.SelectedElement.Maximum = 95;
            host.Pick(Vrm);
            Assert.AreEqual(95d, host.Editor.SelectedElement.Maximum, "A range of the user stays with sensors of the same unit.");
        }

        [TestMethod]
        public void AGeneralKeyHasALiveValueInThePreview()
        {
            var tile = Metric(GpuTemperature);
            tile.Key = "gpuTemp"; tile.SecondaryKey = "gpuHotSpot";
            using var host = new Host(tile);
            host.Editor.IsLivePreview = true;
            string snapshot = Newtonsoft.Json.JsonConvert.SerializeObject(new Dictionary<string, object> { [Key(GpuTemperature)] = 67.4 });
            host.Editor.SetMetricsJson(snapshot);
            Settle();
            Assert.AreEqual("67 °C", ((TextBlock)host.Picker.FindName("FieldValue")).Text);

            var values = new Dictionary<string, object> { [Key(GpuTemperature)] = 67.4 };
            var sent = Newtonsoft.Json.Linq.JObject.Parse((string)typeof(OsdEditorControl).GetMethod("AddGeneralKeys", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(host.Editor, new object[] { snapshot, values }));
            Assert.AreEqual(67.4, (double)sent["gpuTemp"]);
            Assert.AreEqual(67.4, (double)sent[Key(GpuTemperature)]);
            Assert.IsFalse(sent.ContainsKey("gpuHotSpot"), "A sensor this PC does not have stays without a value.");
        }

        [TestMethod]
        public void ChoosingTheSensorOfAGeneralKeyFixesIt()
        {
            var tile = Metric(GpuClock);
            tile.Key = "gpuClock"; tile.Unit = "GHz"; tile.ValueScale = 0.001; tile.Digits = 2;
            using var host = new Host(tile);

            host.Pick(GpuClock);
            var element = host.Editor.SelectedElement;
            Assert.AreEqual((Key(GpuClock), "GHz", 0.001, 2), (element.Key, element.Unit, element.ValueScale, element.Digits));
            Assert.DoesNotContain("Automatic", host.Picker.FieldDetailsText);
        }

        [TestMethod]
        public void AGeneralKeyWithoutAClearMatchSaysSoInWords()
        {
            var tile = Metric(GpuTemperature);
            tile.Key = "gpuHotSpot";
            using var host = new Host(tile);
            Assert.AreEqual("GPU hot spot", host.Picker.FieldName);
            Assert.AreEqual("No clear match on this PC", host.Picker.FieldDetailsText);
            Assert.IsTrue(host.State<bool>("HasSourceProblem"));
        }

        /// <summary>Editor and overlay look the sensors up in two places; both have to come to the same result on every PC.</summary>
        [TestMethod]
        public void EditorAndOverlayFindTheSameSensorsOnEveryPc()
        {
            using var host = new Host(Metric(GpuTemperature));
            var sourceOf = host.StateMethod("SourceOf");
            int found = 0;
            foreach (var machine in SimHardware.Machines)
            {
                host.Editor.Sources = OverlayDesignSources.ToEditorSources(machine.Catalog);
                foreach (string key in OverlaySemanticKeys.Rules.Select(rule => rule.Key).Concat(new[] { "fps", "frametime", "runCount", "nothing" }))
                {
                    var matches = machine.Catalog.Where(source => source.SemanticKey == key && source.IsAvailable).ToArray();
                    string expected = matches.Length == 1 ? matches[0].Id : null;
                    Assert.AreEqual(expected, ((OsdTelemetrySource)sourceOf(key))?.Key, $"{machine.Id}: {key}");
                    if (expected != null) found++;
                }
            }
            Assert.IsGreaterThan(100, found);
        }

        [TestMethod]
        public void TypingFindsASensorAndEnterTakesIt()
        {
            using var host = new Host(Metric(GpuTemperature));
            host.Open();
            Assert.AreEqual(Key(GpuTemperature), host.Marked, "The list opens at the sensor of the tile.");

            host.Search("mainboard temp");
            CollectionAssert.AreEqual(new[] { Key(Vrm) }, host.Listed);
            Assert.AreEqual(Key(GpuTemperature), host.Editor.SelectedElement.Key, "Searching changes nothing.");
            Assert.IsFalse(host.Editor.HasPendingTextEdits);

            host.Press(System.Windows.Input.Key.Enter);
            Assert.IsFalse(host.Picker.IsOpen);
            Assert.AreEqual(Key(Vrm), host.Editor.SelectedElement.Key);

            host.Click("UndoButton");
            Assert.AreEqual(Key(GpuTemperature), host.Editor.SelectedElement.Key, "One step.");
        }

        [TestMethod]
        public void TheArrowKeysMoveAndEscapeKeepsTheSensor()
        {
            using var host = new Host(Metric(GpuTemperature));
            host.Open();
            host.Search("mainboard");
            string first = host.Marked;
            host.Press(System.Windows.Input.Key.Down);
            Assert.AreEqual(host.Listed[1], host.Marked);
            host.Press(System.Windows.Input.Key.Up);
            host.Press(System.Windows.Input.Key.Up);
            Assert.AreEqual(first, host.Marked);

            host.Press(System.Windows.Input.Key.Escape);
            Assert.IsFalse(host.Picker.IsOpen);
            Assert.AreEqual(Key(GpuTemperature), host.Editor.SelectedElement.Key);

            host.Open();
            Assert.AreEqual(Sources().Length, host.Listed.Length, "The last search is over.");
        }

        [TestMethod]
        public void ASearchWithoutAResultSaysSoAndTakesNothing()
        {
            using var host = new Host(Metric(GpuTemperature));
            host.Open();
            host.Search("bicycle");
            Assert.IsEmpty(host.Listed);
            Assert.AreEqual(Visibility.Visible, ((FrameworkElement)host.Picker.FindName("EmptyPanel")).Visibility);
            host.Press(System.Windows.Input.Key.Enter);
            Assert.AreEqual(Key(GpuTemperature), host.Editor.SelectedElement.Key);
        }

        [TestMethod]
        public void ACategoryNarrowsTheListOfThePickerOnly()
        {
            using var host = new Host(Metric(GpuTemperature));
            host.Open();
            host.Set("PickerCategory", "Mainboard");
            CollectionAssert.AreEquivalent(new[] { Vrm, Rail, Vcore, Battery, Standby, StandbyRail, Fan }.Select(Key).ToArray(), host.Listed);
            Assert.AreEqual("All sources", host.State<string>("SourceCategory"), "The Sensors tab has filters of its own.");
            host.Search("volt");
            CollectionAssert.AreEquivalent(new[] { Rail, Vcore, Battery, Standby, StandbyRail }.Select(Key).ToArray(), host.Listed);
        }

        [TestMethod]
        [DataRow("en", "cpu fan", Fan)]
        [DataRow("en", "motherboard fan", Fan)]
        [DataRow("de", "lüfter mainboard", Fan)]
        [DataRow("de", "gpu temperatur", GpuTemperature)]
        [DataRow("es", "placa base ventilador", Fan)]
        [DataRow("pt", "placa-mãe ventoinha", Fan)]
        [DataRow("ru", "материнская вентилятор", Fan)]
        [DataRow("ru", "gpu температура", GpuTemperature)]
        [DataRow("ko", "메인보드 팬", Fan)]
        [DataRow("zh", "主板 风扇", Fan)]
        [DataRow("zh", "mainboard fan", Fan)]
        public void BothSearchesKnowTheLanguageOfThePageAndEnglish(string language, string text, string expected)
        {
            SetLanguage(language);
            using var host = new Host(Metric(GpuClock));
            host.Open();
            host.Search(text);
            CollectionAssert.AreEqual(new[] { Key(expected) }, host.Listed);

            host.Set("Search", text);
            var list = (ListBox)host.Editor.FindName("SourceList");
            CollectionAssert.AreEqual(new[] { Key(expected) }, list.Items.Cast<OsdTelemetrySource>().Select(source => source.Key).ToArray());
        }

        /// <summary>A factor made for MHz is wrong for °C, and 1.25 V is no "1 V".</summary>
        [TestMethod]
        public void AnotherKindOfSensorBringsItsOwnNumberFormat()
        {
            var tile = Metric(GpuClock);
            tile.Unit = "GHz"; tile.ValueScale = 0.001; tile.Digits = 2;
            using var host = new Host(tile);

            host.Pick(CpuClock);
            AssertFormat("GHz", 0.001, 2);
            host.Pick(Vrm);
            AssertFormat("°C", null, 0);
            host.Pick(Vcore);
            AssertFormat("V", null, 2);

            void AssertFormat(string unit, double? scale, int digits)
            {
                var element = host.Editor.SelectedElement;
                Assert.AreEqual((unit, scale, digits), (element.Unit, element.ValueScale, element.Digits));
            }
        }

        [TestMethod]
        [DataRow(CpuClock, 6000)]
        [DataRow(Fan, 3000)]
        [DataRow(Rail, 15)]
        [DataRow(Vcore, 2)]
        public void ABarGetsARangeForItsSensor(string sensor, double maximum)
        {
            var tile = Metric(GpuTemperature);
            tile.Kind = "bar"; tile.Minimum = 30; tile.Maximum = 95;
            using var host = new Host(tile);

            host.Pick(Vrm);
            Assert.AreEqual((30d, 95d), (host.Editor.SelectedElement.Minimum, host.Editor.SelectedElement.Maximum), "Both are temperatures.");
            host.Pick(sensor);
            Assert.AreEqual((0d, maximum), (host.Editor.SelectedElement.Minimum, host.Editor.SelectedElement.Maximum));
        }

        [TestMethod]
        public void ABarIsOfferedNoTexts()
        {
            using var metric = new Host(Metric(GpuTemperature));
            metric.Open();
            Assert.Contains("metric/CustomGPU", metric.Listed);

            var tile = Metric(GpuTemperature);
            tile.Kind = "bar";
            using var bar = new Host(tile);
            bar.Open();
            Assert.DoesNotContain("metric/CustomGPU", bar.Listed);
        }

        [TestMethod]
        [DataRow("GPU Core")]
        [DataRow("Metric")]
        [DataRow("")]
        public void ALabelNobodyWroteFollowsTheSensor(string label)
        {
            using var host = new Host(Metric(GpuTemperature, label));
            host.Pick(Vrm);
            Assert.AreEqual("VRM", host.Editor.SelectedElement.Label, "The short name of a mainboard sensor, as in the row overlay.");
            Assert.IsFalse(host.State<bool>("HasLabelSuggestion"));
            host.Pick(GpuClock);
            Assert.AreEqual("GPU Core", host.Editor.SelectedElement.Label);
        }

        [TestMethod]
        public void AnOwnLabelStaysAndTheNameOfTheSensorIsOffered()
        {
            using var host = new Host(Metric(GpuTemperature, "GPU TEMP"));
            Assert.IsFalse(host.State<bool>("HasLabelSuggestion"), "Nothing to offer before a change.");

            host.Pick(Vrm);
            Assert.AreEqual("GPU TEMP", host.Editor.SelectedElement.Label);
            Assert.AreEqual("Use “VRM” as the label", host.State<string>("LabelSuggestion"));

            host.Click("UseSensorNameButton");
            Assert.AreEqual("VRM", host.Editor.SelectedElement.Label);
            Assert.IsFalse(host.State<bool>("HasLabelSuggestion"));
            host.Click("UndoButton");
            Assert.AreEqual("GPU TEMP", host.Editor.SelectedElement.Label);
        }

        [TestMethod]
        public void ASecondSensorStandsBesideTheFirst()
        {
            using var host = new Host(Metric(GpuTemperature));
            var second = (OsdReadingPicker)host.Editor.FindName("SecondarySourcePicker");
            var format = (FrameworkElement)host.Editor.FindName("SecondSensorFormat");
            Assert.AreEqual("Add a second sensor (optional)", second.FieldName);
            Assert.AreEqual(Visibility.Collapsed, format.Visibility);

            host.Pick(Vcore, "OnSecondSourcePicked");
            var tile = host.Editor.SelectedElement;
            Assert.AreEqual((Key(GpuTemperature), Key(Vcore), "V", 2), (tile.Key, tile.SecondaryKey, tile.SecondaryUnit, tile.SecondaryDigits));
            Assert.AreEqual("Mainboard Vcore", second.FieldName);
            Assert.AreEqual(Visibility.Visible, format.Visibility);

            host.Click("RemoveSecondSourceButton");
            tile = host.Editor.SelectedElement;
            Assert.IsNull(tile.SecondaryKey);
            Assert.AreEqual("Add a second sensor (optional)", second.FieldName);
        }

        [TestMethod]
        public void LiveValuesTellSensorsOfOneNameApart()
        {
            using var host = new Host(Metric(GpuTemperature));
            var field = (TextBlock)host.Picker.FindName("FieldValue");
            Assert.AreEqual("°C", field.Text, "Without live values the unit.");

            host.Editor.IsLivePreview = true;
            host.Editor.SetMetricsJson(Newtonsoft.Json.JsonConvert.SerializeObject(new Dictionary<string, object> { [Key(GpuTemperature)] = 67.4, [Key(GpuClock)] = null, ["unknown"] = 1 }));
            Settle();
            Assert.AreEqual("67 °C", field.Text);
            Assert.AreEqual("MHz", host.Editor.Sources.Single(source => source.Key == Key(GpuClock)).ValueOrUnit, "A sensor without a value.");

            host.Editor.IsLivePreview = false;
            Settle();
            Assert.AreEqual("°C", field.Text, "An old value must not look current.");
        }

        [TestMethod]
        public void ADoubleClickOnATileOpensItsSensors()
        {
            var locked = Metric(GpuClock);
            locked.Locked = true; locked.X = 260;
            using var host = new Host(Metric(GpuTemperature), locked, new OsdDesignTile { Kind = "text", Label = "Note", Text = "Note", X = 0, Y = 120, FrameWidth = 240, FrameHeight = 100 });

            Assert.IsTrue(host.Editor.OpenSensorPicker());
            Settle(50);
            Assert.IsTrue(host.Picker.IsOpen);
            host.Picker.IsOpen = false;

            foreach (int index in new[] { 1, 2 })
            {
                host.Editor.SelectElement(host.Editor.Document.Tiles[index]);
                Assert.IsFalse(host.Editor.OpenSensorPicker(), "Neither a locked tile nor a text has a sensor to choose.");
            }
        }

        [TestMethod]
        public void TheSensorsTabHasOneGroupPerDeviceAndAddsWithPlus()
        {
            using var host = new Host(Metric(GpuTemperature));
            ((TabItem)host.Editor.FindName("SourcesTab")).IsSelected = true;
            Settle();
            var view = host.State<System.ComponentModel.ICollectionView>("PaletteSourceView");
            Assert.HasCount(1, view.GroupDescriptions);
            Assert.IsFalse(host.State<bool>("ExpandSourceGroups"), "The whole list starts closed.");
            host.Set("SourceCategory", "Mainboard");
            Assert.IsTrue(host.State<bool>("ExpandSourceGroups"), "What a filter leaves over is shown.");

            var fan = host.Editor.Sources.Single(source => source.Key == Key(Fan));
            typeof(OsdEditorControl).GetMethod("OnAddSource", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(host.Editor, new object[] { new Button { DataContext = fan }, new RoutedEventArgs() });
            Assert.HasCount(2, host.Editor.Document.Tiles);
            Assert.AreEqual(("CPU Fan", "RPM", 0), (host.Editor.SelectedElement.Label, host.Editor.SelectedElement.Unit, host.Editor.SelectedElement.Digits));
        }

        // The catalog as CapFrameX hands it to the editor; "name/type" stands for a sensor in the tests.
        private static OverlayTelemetrySource[] Catalog() => new[]
        {
            Create(GpuTemperature, "NVIDIA GeForce RTX 5090", "GpuNvidia", "Graphics", "Temperatures", "°C", "gpuTemp"),
            Create(GpuClock, "NVIDIA GeForce RTX 5090", "GpuNvidia", "Graphics", "Clocks & speed", "MHz", "gpuClock"),
            Create(CpuClock, "AMD Ryzen 9 9950X3D", "Cpu", "Processor", "Clocks & speed", "MHz"),
            Create(Vrm, "Nuvoton NCT6798D", "SuperIO", "Mainboard", "Temperatures", "°C"),
            Create(Fan, "Nuvoton NCT6798D", "SuperIO", "Mainboard", "Cooling", "RPM"),
            Create(Rail, "Nuvoton NCT6798D", "SuperIO", "Mainboard", "Power & voltage", "V"),
            Create(Vcore, "Nuvoton NCT6798D", "SuperIO", "Mainboard", "Power & voltage", "V"),
            Create(Battery, "Nuvoton NCT6798D", "SuperIO", "Mainboard", "Power & voltage", "V"),
            Create(Standby, "Nuvoton NCT6798D", "SuperIO", "Mainboard", "Power & voltage", "V"),
            Create(StandbyRail, "Nuvoton NCT6798D", "SuperIO", "Mainboard", "Power & voltage", "V"),
            new OverlayTelemetrySource { Id = "metric/CustomGPU", Identifier = "CustomGPU", Name = "GPU Name", HardwareName = "CapFrameX", Category = "Graphics", Subcategory = "Information", SensorType = "Text", Unit = "", IsText = true }
        };

        private static OverlayTelemetrySource Create(string sensor, string hardware, string hardwareType, string category, string family, string unit, string semanticKey = null) => new()
        {
            Id = Key(sensor), Identifier = sensor, Name = sensor.Substring(0, sensor.LastIndexOf('/')), SensorType = sensor.Substring(sensor.LastIndexOf('/') + 1),
            HardwareName = hardware, HardwareType = hardwareType, Category = category, Subcategory = family, Unit = unit, IsHardwareSensor = true, SemanticKey = semanticKey
        };

        private static OsdTelemetrySource[] Sources() => OverlayDesignSources.ToEditorSources(Catalog());

        private static string Key(string sensor) => "sensor:test/" + sensor;

        private static OsdDesignTile Metric(string sensor, string label = "Mine")
        {
            string unit = Catalog().Single(source => source.Id == Key(sensor)).Unit;
            return new OsdDesignTile { Kind = "metric", Label = label, Key = Key(sensor), Unit = unit, X = 0, Y = 0, FrameWidth = 240, FrameHeight = 100 };
        }

        private static void SetLanguage(string language)
        {
            CxLang.Instance.SetUiLanguage(language);
            OsdLocalization.SetLanguage(language);
        }

        private static void Settle(int milliseconds = 1)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        private sealed class Host : IDisposable
        {
            private readonly Window _window;
            private readonly object _state;

            public Host(params OsdDesignTile[] tiles)
            {
                Editor = new OsdEditorControl { Sources = Sources() };
                var document = new OsdDesignDocument { Name = "Sensors", Width = 640, CanvasHeight = 480, IsCanvas = true };
                foreach (var tile in tiles) document.Tiles.Add(tile);
                Editor.SetTemplateJson(document.ToJson());
                _state = typeof(OsdEditorControl).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Editor);
                _window = new Window
                {
                    Content = Editor, Width = 1280, Height = 820, WindowStyle = WindowStyle.None,
                    ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000
                };
                _window.Show();
                Settle();
                Editor.ResetHistory();
                // Windows moves a popup onto the screen, even that of a window outside of it.
                ((UIElement)Picker.FindName("Surface")).Opacity = 0;
            }

            public OsdEditorControl Editor { get; }
            public OsdReadingPicker Picker => (OsdReadingPicker)Editor.FindName("InspectorSourcePicker");
            private ListBox List => (ListBox)Picker.FindName("ReadingList");
            public string[] Listed => List.Items.Cast<OsdTelemetrySource>().Select(source => source.Key).ToArray();
            public string Marked => (List.SelectedItem as OsdTelemetrySource)?.Key;

            public T State<T>(string property) => (T)_state.GetType().GetProperty(property).GetValue(_state);
            public void Set(string property, object value) { _state.GetType().GetProperty(property).SetValue(_state, value); Settle(); }

            public Func<string, object> StateMethod(string name)
            {
                var method = _state.GetType().GetMethod(name);
                return argument => method.Invoke(_state, new object[] { argument });
            }

            public void Open()
            {
                Picker.IsOpen = true;
                Settle(20);
                Assert.IsTrue(((Popup)Picker.FindName("ListPopup")).IsOpen);
            }

            public void Search(string text)
            {
                ((TextBox)Picker.FindName("SearchField")).SetCurrentValue(TextBox.TextProperty, text);
                Settle();
            }

            public void Press(Key key)
            {
                var field = (TextBox)Picker.FindName("SearchField");
                field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(field), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                Settle();
            }

            public void Pick(string sensor, string handler = "OnSourcePicked")
            {
                var source = Editor.Sources.Single(candidate => candidate.Key == Key(sensor));
                typeof(OsdEditorControl).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Editor, new object[] { Picker, source });
                Settle();
            }

            public void Click(string button)
            {
                ((Button)Editor.FindName(button)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Settle();
            }

            public void Dispose()
            {
                Picker.IsOpen = false;
                _window.Close();
                Editor.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                _window.Content = null;
            }
        }
    }
}
