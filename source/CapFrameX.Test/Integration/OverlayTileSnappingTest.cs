using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CapFrameX.OSD.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    // The tile editor's magnet: a moved or resized tile snaps to the other tiles of its level before the
    // grid rounds it, guides show what it aligns with, and the arrow keys move by one design unit.
    [STATestClass]
    [DoNotParallelize]
    public class OverlayTileSnappingTest
    {
        private static readonly Size Canvas = new Size(480, 400);
        private const double Gap = 8, Reach = 6;

        [TestMethod]
        // Left edge to left edge, right to right, left to the other's right edge, centre to centre.
        [DataRow(103.0, 100.0)]
        [DataRow(137.0, 140.0)]
        [DataRow(224.0, 220.0)]
        [DataRow(118.0, 120.0)]
        public void AMovedTileSnapsWithItsEdgesAndItsCentreToAnotherTile(double x, double expected)
        {
            var other = new[] { new Rect(100, 200, 120, 60) };

            Assert.AreEqual(expected, OsdTileSnapping.SnapX(new Rect(x, 20, 80, 40), other, Canvas, Gap, Reach, Canvas.Width));
            // The same along the other axis.
            Assert.AreEqual(expected, OsdTileSnapping.SnapY(new Rect(20, x, 40, 80), new[] { new Rect(200, 100, 60, 120) }, new Size(400, 480), Gap, Reach, 480));
        }

        [TestMethod]
        public void NothingWithinReachLeavesTheTileToTheGrid()
        {
            var other = new[] { new Rect(100, 200, 120, 60) };

            Assert.IsNull(OsdTileSnapping.SnapX(new Rect(300, 20, 80, 40), other, Canvas, Gap, Reach, Canvas.Width));
            Assert.IsNull(OsdTileSnapping.SnapX(new Rect(103, 20, 80, 40), other, Canvas, Gap, 2, Canvas.Width), "Three units away with a reach of two.");
            Assert.IsNull(OsdTileSnapping.SnapX(new Rect(103, 20, 80, 40), Array.Empty<Rect>(), Canvas, Gap, 0, Canvas.Width));
        }

        [TestMethod]
        public void TheNearestOfSeveralMatchesWins()
        {
            // The left edge is 5 from one tile and 2 from the other.
            var others = new[] { new Rect(100, 200, 120, 60), new Rect(107, 300, 30, 30) };

            Assert.AreEqual(107.0, OsdTileSnapping.SnapX(new Rect(105, 20, 80, 40), others, Canvas, Gap, Reach, Canvas.Width));
        }

        [TestMethod]
        public void ATileBesideAnotherSnapsAtTheGapOfTheDesign()
        {
            var left = new[] { new Rect(0, 0, 100, 60) };
            var right = new[] { new Rect(200, 0, 100, 60) };

            Assert.AreEqual(108.0, OsdTileSnapping.SnapX(new Rect(110, 10, 80, 40), left, Canvas, Gap, Reach, Canvas.Width), "Right of its neighbour.");
            Assert.AreEqual(112.0, OsdTileSnapping.SnapX(new Rect(109, 10, 80, 40), right, Canvas, Gap, Reach, Canvas.Width), "Left of its neighbour.");
            Assert.IsNull(OsdTileSnapping.SnapX(new Rect(110, 100, 80, 40), left, Canvas, Gap, 3, Canvas.Width), "A tile in another row is no neighbour.");
            Assert.AreEqual(68.0, OsdTileSnapping.SnapY(new Rect(10, 70, 80, 40), left, Canvas, Gap, Reach, Canvas.Height), "Below its neighbour.");
        }

        [TestMethod]
        public void ATileContinuesTheDistanceTwoNeighboursKeepAndCentresBetweenTwo()
        {
            // Two tiles 20 apart: the third stands 20 behind the second.
            var pair = new[] { new Rect(0, 0, 40, 40), new Rect(60, 0, 40, 40) };
            Assert.AreEqual(120.0, OsdTileSnapping.SnapX(new Rect(123, 0, 40, 40), pair, Canvas, Gap, Reach, Canvas.Width));

            // Two tiles 160 apart: a 40 wide one between them is 60 from each.
            var apart = new[] { new Rect(0, 0, 40, 40), new Rect(200, 0, 40, 40) };
            Assert.AreEqual(100.0, OsdTileSnapping.SnapX(new Rect(97, 0, 40, 40), apart, Canvas, Gap, Reach, Canvas.Width));
        }

        [TestMethod]
        public void ATileSnapsToTheCentreOfTheCanvasAndStaysOnIt()
        {
            Assert.AreEqual(190.0, OsdTileSnapping.SnapX(new Rect(188, 10, 100, 40), Array.Empty<Rect>(), Canvas, Gap, Reach, Canvas.Width));

            // Its left edge is 5 from another tile, which would push it over the right edge: the edge of
            // the canvas, 1 away, takes it. Where even that is too far, nothing does.
            var other = new[] { new Rect(384, 200, 80, 40) };
            Assert.AreEqual(380.0, OsdTileSnapping.SnapX(new Rect(379, 0, 100, 40), other, Canvas, Gap, Reach, 480));
            Assert.IsNull(OsdTileSnapping.SnapX(new Rect(379, 0, 100, 40), other, Canvas, Gap, Reach, 470));
        }

        [TestMethod]
        public void AResizedTileSnapsWithTheMovedEdgeAndToTheSizeOfAnotherTile()
        {
            Assert.AreEqual(203.0, OsdTileSnapping.SnapWidth(new Rect(0, 0, 205, 80), new[] { new Rect(0, 100, 203, 80) }, Canvas, Gap, Reach, 64, 480),
                "The right edge of the tile below.");
            Assert.AreEqual(120.0, OsdTileSnapping.SnapWidth(new Rect(0, 0, 117, 80), new[] { new Rect(300, 100, 120, 80) }, Canvas, Gap, Reach, 64, 480),
                "As wide as a tile elsewhere.");
            Assert.AreEqual(192.0, OsdTileSnapping.SnapWidth(new Rect(0, 0, 195, 80), new[] { new Rect(200, 20, 100, 40) }, Canvas, Gap, Reach, 64, 480),
                "The design's gap before the tile to its right.");
            Assert.AreEqual(123.0, OsdTileSnapping.SnapHeight(new Rect(0, 0, 100, 120), new[] { new Rect(200, 0, 100, 123) }, Canvas, Gap, Reach, 24, 400));
            Assert.IsNull(OsdTileSnapping.SnapWidth(new Rect(0, 0, 70, 80), new[] { new Rect(300, 100, 66, 80) }, Canvas, Gap, Reach, 68, 480),
                "A size below the smallest the tile may have.");
        }

        [TestMethod]
        public void AGuideRunsThroughTheEdgesThatAlign()
        {
            var other = new[] { new Rect(100, 200, 120, 60) };

            var guides = OsdTileSnapping.MoveGuides(new Rect(100, 20, 80, 40), other, Canvas, Gap);

            CollectionAssert.AreEqual(new[] { Line(100, 20, 100, 260) }, guides.ToArray(), "From the top of the upper tile to the bottom of the lower one.");
            Assert.IsTrue(guides[0].IsVertical);

            // Both edges on a line: the centres need none of their own.
            CollectionAssert.AreEqual(new[] { Line(100, 20, 100, 260), Line(220, 20, 220, 260) },
                OsdTileSnapping.MoveGuides(new Rect(100, 20, 120, 40), other, Canvas, Gap).ToArray());
            // The centre of the canvas spans it.
            CollectionAssert.AreEqual(new[] { Line(240, 0, 240, 400) },
                OsdTileSnapping.MoveGuides(new Rect(190, 10, 100, 40), Array.Empty<Rect>(), Canvas, Gap).ToArray());
            Assert.AreEqual(0, OsdTileSnapping.MoveGuides(new Rect(300, 20, 80, 44), other, Canvas, Gap).Count, "Nothing aligns.");
        }

        [TestMethod]
        public void EqualDistancesAndSizesAreMarked()
        {
            // The gap of the design between two neighbours, where both overlap.
            CollectionAssert.AreEqual(new[] { Distance(100, 32, 108, 32) },
                OsdTileSnapping.MoveGuides(new Rect(108, 12, 80, 40), new[] { new Rect(0, 0, 100, 60) }, Canvas, Gap).ToArray());

            // The distance two neighbours keep, and the same one behind them.
            var series = OsdTileSnapping.MoveGuides(new Rect(120, 0, 40, 40), new[] { new Rect(0, 0, 40, 40), new Rect(60, 0, 40, 40) }, Canvas, Gap);
            CollectionAssert.AreEqual(new[] { Distance(40, 20, 60, 20), Distance(100, 20, 120, 20) },
                series.Where(guide => guide.Kind == OsdSnapGuideKind.Distance).ToArray());

            // A resized tile: the edge it reached, its width and the tile of the same width.
            CollectionAssert.AreEqual(new[] { Line(203, 0, 203, 180), Distance(0, 40, 203, 40), Distance(0, 140, 203, 140) },
                OsdTileSnapping.ResizeGuides(new Rect(0, 0, 203, 80), true, new[] { new Rect(0, 100, 203, 80) }, Canvas, Gap).ToArray());
        }

        [TestMethod]
        public void ADraggedTileIsCaughtByAnotherTileBeforeTheGridAndGuidesShowWhy()
        {
            using var host = new EditorHost(Desk());
            var editor = host.Editor;
            var tile = editor.Document.Tiles[0];
            var item = DragItem(editor, tile);
            var guides = (OsdSnapGuideLayer)editor.FindName("SnapGuides");

            // 2 units right of the tile below, whose left edge is not on the grid.
            var pointer = PointerFor(editor, item, tile, new Point(205, 240));
            InvokeEditor(editor, "ShowCanvasDrop", item, pointer, false);

            CollectionAssert.AreEqual(new[] { Line(203, 104, 203, 320), Line(363, 104, 363, 320) }, guides.Guides.ToArray(),
                "Both edges align with the tile above.");

            InvokeEditor(editor, "PlaceCanvasItem", item, pointer, false);
            InvokeEditor(editor, "ClearDropFeedback");
            Settle();

            Assert.IsTrue(editor.TryCommitEdits());
            Assert.AreEqual(new Point(203, 240), new Point(tile.X.Value, tile.Y.Value), "The tile snaps to the other tile across, to the grid down.");
            Assert.AreEqual(0, guides.Guides.Count, "The guides leave with the gesture.");
        }

        [TestMethod]
        public void AltAndTheLayoutSwitchLeaveATileToTheGrid()
        {
            using var host = new EditorHost(Desk());
            var editor = host.Editor;
            var tile = editor.Document.Tiles[0];
            var item = DragItem(editor, tile);
            var guides = (OsdSnapGuideLayer)editor.FindName("SnapGuides");
            var suspended = typeof(OsdEditorControl).GetField("_snapSuspended", BindingFlags.Instance | BindingFlags.NonPublic);

            suspended.SetValue(editor, true);
            var pointer = PointerFor(editor, item, tile, new Point(205, 240));
            InvokeEditor(editor, "ShowCanvasDrop", item, pointer, false);
            Assert.AreEqual(0, guides.Guides.Count, "Alt shows no guides.");
            InvokeEditor(editor, "PlaceCanvasItem", item, pointer, false);
            Settle();
            Assert.AreEqual(new Point(208, 240), new Point(tile.X.Value, tile.Y.Value), "Alt places by the grid alone.");
            suspended.SetValue(editor, false);

            var box = (CheckBox)editor.FindName("SnapToTilesBox");
            Assert.IsTrue(box.IsChecked == true, "Tiles snap to each other unless the user switches it off.");
            box.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            Settle();
            pointer = PointerFor(editor, item, tile, new Point(205, 16));
            InvokeEditor(editor, "ShowCanvasDrop", item, pointer, false);
            Assert.AreEqual(0, guides.Guides.Count);
            InvokeEditor(editor, "PlaceCanvasItem", item, pointer, false);
            Settle();
            Assert.AreEqual(new Point(208, 16), new Point(tile.X.Value, tile.Y.Value));
            StringAssert.Contains(editor.GetTemplateJson(), "\"snapToGrid\"", "The grid is a setting of the design.");
            Assert.IsFalse(editor.GetTemplateJson().Contains("snapToTiles", StringComparison.OrdinalIgnoreCase), "The magnet is a choice of the editor and is not saved.");
        }

        [TestMethod]
        public void ACopyAlignsWithItsOriginalAndAMovedTileNotWithItself()
        {
            using var host = new EditorHost(Desk());
            var editor = host.Editor;
            var tile = editor.Document.Tiles[0];
            var item = DragItem(editor, tile);
            var guides = (OsdSnapGuideLayer)editor.FindName("SnapGuides");

            // Moved a little: its own frame is no target, the grid places it.
            var pointer = PointerFor(editor, item, tile, new Point(3, 93));
            InvokeEditor(editor, "PlaceCanvasItem", item, pointer, false);
            Settle();
            Assert.AreEqual(new Point(0, 96), new Point(tile.X.Value, tile.Y.Value));

            // A copy dragged below the original: under it, at the design's gap of 10.
            InvokeEditor(editor, "PlaceCanvasItem", item, PointerFor(editor, item, tile, new Point(0, 0)), false);
            Settle();
            Assert.AreEqual(new Point(0, 0), new Point(tile.X.Value, tile.Y.Value));
            pointer = PointerFor(editor, item, tile, new Point(3, 93));
            InvokeEditor(editor, "ShowCanvasDrop", item, pointer, true);
            CollectionAssert.Contains(guides.Guides.ToArray(), Distance(80, 80, 80, 90), "The gap between the original and its copy.");
            InvokeEditor(editor, "PlaceCanvasItem", item, pointer, true);
            Settle();

            Assert.IsTrue(editor.TryCommitEdits());
            Assert.AreEqual(3, editor.Document.Tiles.Count);
            var copy = editor.Document.Tiles[2];
            Assert.AreEqual(new Rect(0, 90, 160, 80), editor.Document.TileFrame(copy));
        }

        [TestMethod]
        public void AResizedTileIsCaughtByTheEdgeOfAnotherTile()
        {
            var document = Desk();
            document.Tiles[1].X = 0; document.Tiles[1].FrameWidth = 203;
            document.Validate();
            using var host = new EditorHost(document);
            var editor = host.Editor;
            var tile = editor.Document.Tiles[0];
            Assert.IsTrue(editor.SelectElement(tile));
            Settle();
            var guides = (OsdSnapGuideLayer)editor.FindName("SnapGuides");
            var handle = (Thumb)editor.FindName("WidthHandle");

            InvokeEditor(editor, "BeginResize", handle, new Point(0, 0));
            var gesture = typeof(OsdEditorControl).GetField("_resize", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor);
            double scale = (double)gesture.GetType().GetField("Scale").GetValue(gesture);
            // 205 wide by the pointer: the grid would make it 208, the tile below is 203 wide.
            InvokeEditor(editor, "UpdateResize", new Point(45 * scale, 0));

            Assert.AreEqual(203.0, ((Rect)gesture.GetType().GetField("CandidateFrame").GetValue(gesture)).Width, 1e-9);
            CollectionAssert.AreEqual(new[] { Line(203, 0, 203, 184), Distance(0, 40, 203, 40), Distance(0, 144, 203, 144) }, guides.Guides.ToArray());

            handle.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Settle();
            Assert.IsTrue(editor.TryCommitEdits());
            Assert.AreEqual(203.0, tile.FrameWidth.Value, 1e-9);
            Assert.AreEqual(0, guides.Guides.Count);
        }

        [TestMethod]
        public void ArrowKeysMoveTheSelectedTilesByOneUnitAsOneUndoStep()
        {
            using var host = new EditorHost(Desk());
            var editor = host.Editor;
            var tiles = editor.Document.Tiles.ToArray();
            Assert.IsTrue(editor.SelectElement(tiles[1]));
            Settle();
            string before = editor.GetTemplateJson();
            var undo = (Button)editor.FindName("UndoButton");

            InvokeEditor(editor, "Nudge", new Vector(1, 0));
            InvokeEditor(editor, "Nudge", new Vector(1, 0));
            InvokeEditor(editor, "Nudge", new Vector(0, -8));
            Settle();

            Assert.AreEqual(new Point(205, 96), new Point(tiles[1].X.Value, tiles[1].Y.Value));
            Assert.AreEqual(new Point(0, 0), new Point(tiles[0].X.Value, tiles[0].Y.Value), "Only the selected tile moves.");
            undo.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            Assert.AreEqual(before, editor.GetTemplateJson(), "A series of key presses is one move.");
            Assert.IsFalse(undo.IsEnabled);

            // A tile at the edge of the canvas stays on it.
            Assert.IsTrue(editor.SelectElement(editor.Document.Tiles[0]));
            InvokeEditor(editor, "Nudge", new Vector(-1, -1));
            Settle();
            Assert.AreEqual(before, editor.GetTemplateJson());
            Assert.IsFalse(undo.IsEnabled, "A move that changes nothing is no edit.");
        }

        // A 640 x 480 canvas, grid 8, gap 10: a metric at the origin and one below it whose left edge, 203,
        // is on no grid line.
        private static OsdDesignDocument Desk()
        {
            var document = new OsdDesignDocument { Name = "Desk", Width = 640, CanvasHeight = 480, IsCanvas = true, Padding = 12, Gap = 10, GridSize = 8 };
            document.Tiles.Add(Metric("FPS", "fps", 0, 0));
            document.Tiles.Add(Metric("1% LOW", "fps1pctLow", 203, 104));
            document.Validate();
            return document;
        }

        private static OsdDesignTile Metric(string label, string key, double x, double y) => new OsdDesignTile
        {
            Kind = "metric", Label = label, Key = key, Unit = "FPS", X = x, Y = y, FrameWidth = 160, FrameHeight = 80
        };

        private static OsdSnapGuide Line(double x1, double y1, double x2, double y2) => new OsdSnapGuide(OsdSnapGuideKind.Alignment, new Point(x1, y1), new Point(x2, y2));
        private static OsdSnapGuide Distance(double x1, double y1, double x2, double y2) => new OsdSnapGuide(OsdSnapGuideKind.Distance, new Point(x1, y1), new Point(x2, y2));

        // A drag that started in the tile list: the pointer carries the tile at its centre.
        private static object DragItem(OsdEditorControl editor, OsdDesignTile tile)
        {
            var type = typeof(OsdEditorControl).GetNestedType("DragItem", BindingFlags.NonPublic);
            object item = Activator.CreateInstance(type);
            type.GetField("Owner").SetValue(item, editor);
            type.GetField("Tile").SetValue(item, tile);
            return item;
        }

        // The pointer in the preview that would put the tile's top left corner at a place of the canvas.
        private static Point PointerFor(OsdEditorControl editor, object item, OsdDesignTile tile, Point place)
        {
            InvokeEditor(editor, "CaptureCanvasGeometry");
            InvokeEditor(editor, "CaptureGrabOffset", item, new Point());
            double scale = (double)Field(editor, "_canvasGestureScale");
            var origin = (Point)Field(editor, "_canvasGestureOrigin");
            var frame = editor.Document.TileFrame(tile);
            return new Point(origin.X + (place.X + frame.Width / 2) * scale, origin.Y + (place.Y + frame.Height / 2) * scale);
        }

        private static object Field(OsdEditorControl editor, string name) =>
            typeof(OsdEditorControl).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor);

        private static object InvokeEditor(OsdEditorControl editor, string method, params object[] arguments) =>
            typeof(OsdEditorControl).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(editor, arguments);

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

            public EditorHost(OsdDesignDocument document)
            {
                Editor = new OsdEditorControl();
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

            public void Dispose()
            {
                Window.Close();
                Editor.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                Window.Content = null;
            }
        }
    }
}
