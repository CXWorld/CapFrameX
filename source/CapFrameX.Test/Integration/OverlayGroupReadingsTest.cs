using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CapFrameX.OSD.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    // A group tile of a design made for another CPU takes the readings of this PC in the inspector, and
    // every member of a group can be renamed there: both were only possible in the design file before.
    [STATestClass]
    [DoNotParallelize]
    public class OverlayGroupReadingsTest
    {
        private const string GroupKey = "cpu0|cpu-loads|%";

        [TestMethod]
        public void AGroupOfAnotherCpuTakesTheCoresOfThisOne()
        {
            var document = Foreign("1", "2", "3", "4");
            var tile = document.Tiles[0];
            var below = document.Tiles[1];
            var sources = RaptorLake();
            var group = OsdSourceGroup.Build(sources).Single();

            document.ReplaceGroupReadings(tile, group, "P");

            Assert.AreEqual(GroupKey + "|P", tile.GroupKey, "The key names the core type, so a refresh adds P-cores only.");
            Assert.AreEqual(tile.GroupKey, tile.Key);
            CollectionAssert.AreEqual(sources.Where(source => source.CoreType == "P").Select(source => source.Key).ToArray(),
                tile.GroupMembers.Select(member => member.Key).ToArray(), "Every P-core thread of this PC, in its order.");
            CollectionAssert.AreEqual(Enumerable.Range(1, 16).Select(number => number.ToString()).ToArray(),
                tile.GroupMembers.Select(member => member.Label).ToArray(), "Numbered members stay numbered.");
            Assert.IsTrue(tile.GroupMembers.All(member => member.IsEnabled));

            // Sixteen bars in the one row of the four would be 2.5 units wide, and eight in a row too narrow
            // for the label "16": four rows of four, as wide as the bars were.
            var layout = document.GetGroupBarLayout(tile);
            Assert.AreEqual(4, layout.Rows);
            Assert.AreEqual(4, layout.Columns);
            Assert.AreEqual(22.0, layout.EffectiveWidth, 1e-9);
            Assert.AreEqual(38.0, layout.TrackHeight, "The bars keep their height.");
            var frame = document.TileFrame(tile);
            Assert.AreEqual(120.0, frame.Width, "The tile keeps its width.");
            Assert.IsTrue(frame.Height > 104, "The tile grows to hold its rows.");
            Assert.AreEqual(112 + frame.Height - 104, below.Y.Value, 1e-9, "The tile below moves down by as much.");
            AssertRoundTrip(document);
        }

        [TestMethod]
        public void MembersWithNamesGetTheLabelsOfANewGroup()
        {
            var document = Foreign("P1", "P2", "P3", "P4");
            var tile = document.Tiles[0];
            var group = OsdSourceGroup.Build(RaptorLake()).Single();

            document.ReplaceGroupReadings(tile, group, "E");

            Assert.AreEqual(GroupKey + "|E", tile.GroupKey);
            Assert.AreEqual(16, tile.GroupMembers.Count);
            Assert.AreEqual("E C9", tile.GroupMembers[0].Label);
            Assert.AreEqual("CPU Core #9", tile.GroupMembers[0].SourceName);
            Assert.IsTrue(tile.GroupMembers.All(member => member.CoreType == "E"));

            document.ReplaceGroupReadings(tile, group);
            Assert.AreEqual(GroupKey, tile.GroupKey, "Without a core type the group takes every reading.");
            Assert.AreEqual(32, tile.GroupMembers.Count);
            Assert.AreEqual("P C1 T1", tile.GroupMembers[0].Label);
            AssertRoundTrip(document);
        }

        [TestMethod]
        public void ReadingsThisPcDoesNotHaveLeaveTheGroupAsItWas()
        {
            var document = Foreign("1", "2", "3", "4");
            string before = document.ToJson();
            var group = OsdSourceGroup.Build(RaptorLake()).Single();

            Assert.Throws<FormatException>(() => document.ReplaceGroupReadings(document.Tiles[0], group, "LPE"), "A Raptor Lake CPU has no LP-E cores.");
            Assert.Throws<ArgumentException>(() => document.ReplaceGroupReadings(document.Tiles[0], group, "X"));
            Assert.Throws<ArgumentException>(() => document.ReplaceGroupReadings(document.Tiles[1], group));

            Assert.AreEqual(before, document.ToJson());
        }

        [TestMethod]
        public void MembersAreNumberedAndTakeTheirDefaultLabelsAgain()
        {
            var document = Foreign("P1", "P2", "P3", "P4");
            var tile = document.Tiles[0];
            var sources = RaptorLake();
            Assert.AreEqual(0, document.ResetGroupMemberLabels(tile, sources), "Readings of another PC keep their labels.");
            CollectionAssert.AreEqual(new[] { "P1", "P2", "P3", "P4" }, tile.GroupMembers.Select(member => member.Label).ToArray());

            document.ReplaceGroupReadings(tile, OsdSourceGroup.Build(sources).Single(), "P");
            tile.GroupMembers[2].IsEnabled = false;

            document.NumberGroupMembers(tile);

            Assert.AreEqual("P C2 T1", tile.GroupMembers[2].Label, "A member the group does not show keeps its label.");
            CollectionAssert.AreEqual(Enumerable.Range(1, 15).Select(number => number.ToString()).ToArray(),
                tile.GroupMembers.Where(member => member.IsEnabled).Select(member => member.Label).ToArray());

            Assert.AreEqual(15, document.ResetGroupMemberLabels(tile, sources));
            Assert.AreEqual("P C1 T2", tile.GroupMembers[1].Label);
            Assert.AreEqual("P C8 T2", tile.GroupMembers[15].Label);
            AssertRoundTrip(document);
        }

        [TestMethod]
        public void TheInspectorOffersTheCoresOfThisPcToAGroupOfAnotherCpu()
        {
            using var host = new EditorHost(Foreign("1", "2", "3", "4"), RaptorLake());
            var editor = host.Editor;
            Assert.IsTrue(editor.SelectElement(editor.Document.Tiles[0]));
            var expander = host.ExpandMembers();
            var picker = (ComboBox)editor.FindName("GroupReadingsPicker");

            CollectionAssert.AreEqual(new[] { "CPU core / thread loads", "CPU core / thread loads · P cores", "CPU core / thread loads · E cores" },
                picker.Items.Cast<object>().Select(Name).ToArray(), "The group of this PC, and each of its core types.");
            Assert.IsNull(picker.SelectedItem, "The group shows readings of another PC.");

            // There is nothing to refresh; the message names the way out.
            Descendants<Button>(expander).Single(button => (button.Content as string) == "Refresh").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            Assert.IsTrue(Descendants<TextBlock>(editor).Any(text => text.Text.Contains("are not on this PC")), "The status says why nothing was added.");
            Assert.AreEqual(4, editor.Document.Tiles[0].GroupMembers.Count);

            picker.SelectedItem = picker.Items.Cast<object>().Single(choice => Name(choice).EndsWith("P cores"));
            Settle();

            Assert.IsTrue(editor.TryCommitEdits());
            var tile = editor.Document.Tiles[0];
            Assert.AreEqual(GroupKey + "|P", tile.GroupKey);
            Assert.AreEqual(16, tile.GroupMembers.Count);
            Assert.AreEqual("16", tile.GroupMembers[15].Label);
            Assert.AreEqual("CPU core / thread loads · P cores", Name(picker.SelectedItem), "The picker shows what the group reads now.");
            StringAssert.Contains(editor.GetTemplateJson(), "Core%20%238%20Thread%20%232", "The design reads this PC's last P-core thread.");

            ((Button)editor.FindName("UndoButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            Assert.AreEqual(4, editor.Document.Tiles[0].GroupMembers.Count, "One undo brings the former members back.");
            Assert.IsNull(picker.SelectedItem);
        }

        [TestMethod]
        public void AMemberOfAGroupIsRenamedThroughItsPencil()
        {
            var document = Foreign("P1", "P2", "P3", "P4");
            var sources = RaptorLake();
            document.ReplaceGroupReadings(document.Tiles[0], OsdSourceGroup.Build(sources).Single(), "P");
            using var host = new EditorHost(document, sources);
            var editor = host.Editor;
            Assert.IsTrue(editor.SelectElement(editor.Document.Tiles[0]));
            host.ExpandMembers();
            var list = (ItemsControl)editor.FindName("GroupMemberList");
            var field = (TextBox)editor.FindName("GroupMemberLabelField");
            var pencils = Descendants<Button>(list).ToArray();
            Assert.AreEqual(16, pencils.Length, "Every member has a pencil.");

            pencils[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();

            Assert.AreEqual("P C1 T2", field.Text);
            StringAssert.Contains(((TextBlock)editor.FindName("GroupMemberLabelCaption")).Text, "CPU Core #1 Thread #2", "The field names the reading it renames.");

            field.Text = "Core 1b";
            Assert.IsTrue(editor.HasPendingTextEdits, "A typed label is a draft like every text of the inspector.");
            Assert.IsTrue(editor.TryCommitEdits());
            Settle();

            var members = editor.Document.Tiles[0].GroupMembers;
            Assert.AreEqual("Core 1b", members[1].Label);
            Assert.AreEqual("P C1 T1", members[0].Label, "The other members keep their labels.");
            StringAssert.Contains(editor.GetTemplateJson(), "Core 1b", "The renderer draws the new label.");
            Assert.AreEqual("Core 1b", Descendants<CheckBox>(list).ElementAt(1).Content);

            ((Button)editor.FindName("UndoButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            Assert.AreEqual("P C1 T2", editor.Document.Tiles[0].GroupMembers[1].Label);
            Assert.AreEqual("P C1 T2", field.Text, "The field follows the member through an undo.");

            ((Button)editor.FindName("NumberGroupMembersButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            CollectionAssert.AreEqual(Enumerable.Range(1, 16).Select(number => number.ToString()).ToArray(),
                editor.Document.Tiles[0].GroupMembers.Select(member => member.Label).ToArray());
            Assert.AreEqual("2", field.Text);

            ((Button)editor.FindName("ResetGroupMemberLabelsButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            Assert.AreEqual("P C8 T2", editor.Document.Tiles[0].GroupMembers[15].Label);
        }

        // A canvas with the P-core loads of another CPU as its Panther Lake design draws them: four
        // vertical bars of 22 units in one row, in a tile 120 wide. A text tile stands below it.
        private static OsdDesignDocument Foreign(params string[] labels)
        {
            var document = new OsdDesignDocument { Name = "Foreign", Width = 480, CanvasHeight = 400, IsCanvas = true, Padding = 10, Gap = 8, GridSize = 4 };
            document.Tiles.Add(new OsdDesignTile
            {
                Kind = "group", Label = "P-CORES", Key = "panther-lake/p/cpu-loads", GroupKey = "panther-lake/p/cpu-loads", Unit = "%",
                GroupDisplay = "bar", GroupBarOrientation = "vertical", GroupColumns = 4, GroupShowValues = false,
                GroupBarWidth = 22, GroupBarHeight = 38, Height = 38, Minimum = 0, Maximum = 100,
                X = 0, Y = 0, FrameWidth = 120, FrameHeight = 104,
                GroupMembers = labels.Select((label, index) => new OsdGroupMember
                {
                    Key = "sensor:Other%20CPU%2Fload%2FCore%20%23" + (index + 1), Label = label,
                    SourceName = "CPU Core #" + (index + 1), CoreType = "P", CoreIndex = index + 1
                }).ToList()
            });
            document.Tiles.Add(new OsdDesignTile { Kind = "text", Label = "Below", Text = "BELOW", X = 0, Y = 112, FrameWidth = 120, FrameHeight = 40 });
            document.Validate();
            return document;
        }

        // This PC: eight P-cores with two threads each and sixteen E-cores, as a Core i9-13900K reports them.
        private static List<OsdTelemetrySource> RaptorLake()
        {
            var sources = new List<OsdTelemetrySource>();
            for (int core = 1; core <= 8; core++)
                for (int thread = 1; thread <= 2; thread++)
                    sources.Add(Load("CPU Core #" + core + " Thread #" + thread, "P", core, thread, sources.Count));
            for (int core = 9; core <= 24; core++) sources.Add(Load("CPU Core #" + core, "E", core, 1, sources.Count));
            sources.Add(new OsdTelemetrySource { Key = "metric/fps", Name = "FPS", Category = "Performance", Unit = "FPS", SemanticKey = "fps" });
            return sources;
        }

        private static OsdTelemetrySource Load(string name, string type, int core, int thread, int order) => new OsdTelemetrySource
        {
            Key = "sensor:i9%2Fload%2F" + Uri.EscapeDataString(name), Name = name, Category = "Processor", Subcategory = "Loads",
            DeviceName = "Intel Core i9-13900K", DeviceKey = "cpu0", GroupKey = "cpu-loads", GroupName = "CPU core / thread loads",
            Unit = "%", GroupOrder = order, CoreType = type, CoreIndex = core, ThreadIndex = thread
        };

        private static string Name(object choice) => (string)choice.GetType().GetProperty("DisplayName").GetValue(choice);

        private static void AssertRoundTrip(OsdDesignDocument document)
        {
            string json = document.ToJson();
            Assert.AreEqual(json, OsdDesignDocument.FromJson(json).ToJson());
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) yield return match;
                foreach (var descendant in Descendants<T>(child)) yield return descendant;
            }
        }

        private static void Settle(int milliseconds = 1)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        private sealed class EditorHost : IDisposable
        {
            public OsdEditorControl Editor { get; }
            public Window Window { get; }

            public EditorHost(OsdDesignDocument document, IEnumerable<OsdTelemetrySource> sources)
            {
                Editor = new OsdEditorControl { Sources = sources.ToArray() };
                Editor.SetTemplateJson(document.ToJson());
                Window = new Window
                {
                    Content = Editor, Width = 1280, Height = 960,
                    WindowStyle = WindowStyle.None, ShowActivated = false,
                    ShowInTaskbar = false, Left = -10000, Top = -10000
                };
                Window.Show();
                Settle();
                Window.UpdateLayout();
                Editor.ResetHistory();
            }

            // The member list is built once its expander is open.
            public Expander ExpandMembers()
            {
                var expander = (Expander)Editor.FindName("GroupMembersExpander");
                expander.IsExpanded = true;
                Settle(50);
                Window.UpdateLayout();
                return expander;
            }

            public void Dispose()
            {
                Window.Close();
                Editor.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                Window.Content = null;
            }
        }
    }
}
