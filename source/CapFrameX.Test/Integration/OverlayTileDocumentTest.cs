using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using CapFrameX.View.OverlayDesignAuthoring;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Test.Integration
{
    [STATestClass]
    public class OverlayTileDocumentTest
    {
        private static readonly OsdTelemetrySource[] NoSources = Array.Empty<OsdTelemetrySource>();

        [TestMethod]
        public void EveryStarterProfileSurvivesTheTileDocumentRoundTrip()
        {
            foreach (var starter in OverlayDesignStarterCatalog.Profiles)
            {
                var original = OsdDesignDocument.FromJson(starter.DesignJson);
                var exchanged = JObject.Parse(OverlayTileDocument.ToJson(original).ToString());

                var rebuilt = OverlayTileDocument.FromJson(exchanged, original.Name, NoSources);

                // Colors a starter kept without drawing them (saved before tiles had styles) are no
                // part of the exchange; everything else, and all it draws, has to come back.
                foreach (var tile in original.EnumerateTiles())
                    foreach (string field in OsdTileStyle.Fields)
                        if (OsdTileStyle.DrawnColor(tile, field) == null) OsdTileStyle.SetColor(tile, field, null);
                Assert.AreEqual(original.ToJson(), rebuilt.ToJson(), $"Starter '{starter.PresetId}' changed in the tile document.");
                Assert.IsTrue(JToken.DeepEquals(Drawn(JObject.Parse(starter.DesignJson)), Drawn(JObject.Parse(rebuilt.ToJson()))),
                    $"Starter '{starter.PresetId}' draws differently after the tile document.");
            }
        }

        [TestMethod]
        public void EveryGalleryTemplateSurvivesTheTileDocumentRoundTrip()
        {
            foreach (var template in OsdDesignPresets.All)
            {
                var original = template.CreateDocument();
                var rebuilt = OverlayTileDocument.FromJson(OverlayTileDocument.ToJson(original), original.Name, NoSources);
                Assert.AreEqual(original.ToJson(), rebuilt.ToJson(), $"Template '{template.Id}' changed in the tile document.");
            }
        }

        [TestMethod]
        public void TilesWithoutFramesAreLaidOutInColumnsAndTheCanvasFitsThem()
        {
            var document = OverlayTileDocument.FromJson(JObject.Parse(@"{
                ""width"": 320,
                ""tiles"": [
                    { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"", ""valueSize"": 36 },
                    { ""kind"": ""metric"", ""key"": ""frametime"", ""label"": ""Frame time"", ""unit"": ""ms"", ""digits"": 1 },
                    { ""kind"": ""chart"", ""columnSpan"": 2, ""frameHeight"": 120 }
                ]}"), "Layout", NoSources);

            Assert.IsTrue(document.IsCanvas, "A tile document defaults to the canvas layout.");
            var (fps, frametime, chart) = (document.Tiles[0], document.Tiles[1], document.Tiles[2]);
            Assert.AreEqual(0, fps.X); Assert.AreEqual(0, fps.Y);
            Assert.AreEqual(156, fps.FrameWidth, "Two columns of 320 px with an 8 px gap are 156 px wide.");
            Assert.AreEqual(164, frametime.X, "The second half-width tile fits beside the first.");
            Assert.AreEqual(0, frametime.Y);
            Assert.AreEqual(0, chart.X);
            Assert.AreEqual(Math.Max(fps.FrameHeight.Value, frametime.FrameHeight.Value) + 8, chart.Y);
            Assert.AreEqual(320, chart.FrameWidth);
            Assert.AreEqual("frametimes", chart.Key, "A chart defaults to the frame time series.");
            Assert.AreEqual("ms", chart.Unit);
            Assert.AreEqual(Math.Ceiling((chart.Y.Value + 120) / 8) * 8, document.CanvasHeight, "An omitted canvas height fits the tiles.");
            string json = document.ToJson();
            Assert.AreEqual(json, OsdDesignDocument.FromJson(json).ToJson(), "The result must open in the editor unchanged.");
        }

        [TestMethod]
        public void EveryColumnIsUsedWhenAColumnIsNoRoundNumberOfUnitsWide()
        {
            // (480 - 2 * 8) / 3 = 154.667 rounded up: three columns and their gaps were 0.001 wider than
            // the canvas, so nothing was placed in the last column.
            var warnings = new List<string>();
            var document = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 480, ""columns"": 3, ""gap"": 8, ""tiles"": [
                { ""kind"": ""text"", ""text"": ""A"" }, { ""kind"": ""text"", ""text"": ""B"" }, { ""kind"": ""text"", ""text"": ""C"" },
                { ""kind"": ""text"", ""text"": ""D"", ""columnSpan"": 2 }, { ""kind"": ""text"", ""text"": ""E"" },
                { ""kind"": ""text"", ""text"": ""F"" }, { ""kind"": ""text"", ""text"": ""G"", ""columnSpan"": 2 } ] }"), "Columns", NoSources, warnings);

            double column = (480 - 2 * 8) / 3.0;
            var tiles = document.Tiles;
            foreach (var tile in tiles)
                Assert.IsTrue(tile.X.Value + tile.FrameWidth.Value <= 480, $"'{tile.Text}' ends at {tile.X + tile.FrameWidth}, past the canvas.");
            for (int index = 0; index < 3; index++)
            {
                Assert.AreEqual(0, tiles[index].Y, $"'{tiles[index].Text}' belongs to the first row.");
                Assert.AreEqual(index * (column + 8), tiles[index].X.Value, .01, $"'{tiles[index].Text}' takes column {index + 1}.");
                Assert.AreEqual(column, tiles[index].FrameWidth.Value, .01);
            }
            Assert.AreEqual(0, tiles[3].X); Assert.AreEqual(2 * column + 8, tiles[3].FrameWidth.Value, .01, "Two columns and their gap.");
            Assert.AreEqual(tiles[3].Y, tiles[4].Y, "A single tile fits beside one of two columns.");
            Assert.AreEqual(2 * (column + 8), tiles[4].X.Value, .01);
            Assert.AreEqual(0, tiles[5].X); Assert.AreEqual(tiles[5].Y, tiles[6].Y, "And one of two columns beside a single tile.");
            Assert.AreEqual(column + 8, tiles[6].X.Value, .01);
            Assert.AreEqual(480, document.Width, "The given canvas width holds its columns.");
            Assert.AreEqual(0, warnings.Count, string.Join(" ", warnings));
            string json = document.ToJson();
            Assert.AreEqual(json, OsdDesignDocument.FromJson(json).ToJson(), "The result must open in the editor unchanged.");
        }

        [TestMethod]
        public void ARunHistoryKeepsItsHeightAndTheTilesBelowFollowOnlyItsRows()
        {
            var start = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""tiles"": [
                { ""kind"": ""runHistory"", ""columnSpan"": 2 },
                { ""kind"": ""metric"", ""key"": ""fps"", ""columnSpan"": 2 } ] }"), "Runs", NoSources);
            double height = start.Tiles[0].FrameHeight.Value, below = start.Tiles[1].Y.Value;
            Assert.AreEqual(start.RunHistoryFrameHeight(start.Tiles[0]), height, "A run history is as tall as its rows.");
            Assert.AreEqual(height + start.Gap, below, 1e-6, "The next tile stands a gap below it.");
            static string Number(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

            // Another height is no change of the rows: before, 60 left the tile as tall as it was and
            // moved every tile below it down by the difference.
            foreach (double other in new[] { 60, height + 92 })
            {
                var error = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.ApplyOperations(
                    OverlayTileDocument.ToJson(start),
                    JArray.Parse(@"[ { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""frameHeight"": " + Number(other) + " } } ]")));
                StringAssert.Contains(error.Message, "Operation 0 (updateTile)");
                StringAssert.Contains(error.Message, "frameHeight");
            }

            // The height the tile has and a height to recompute change nothing.
            foreach (string same in new[] { Number(height), "null" })
            {
                var unchanged = Edit(start, @"[ { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""label"": ""Runs"", ""frameHeight"": " + same + " } } ]");
                Assert.AreEqual("Runs", unchanged.Tiles[0].Label);
                Assert.AreEqual(height, unchanged.Tiles[0].FrameHeight.Value, 1e-6, $"frameHeight {same} keeps the height.");
                Assert.AreEqual(below, unchanged.Tiles[1].Y.Value, 1e-6, $"frameHeight {same} moves nothing.");
            }

            // More runs make the tile taller, and the tile below follows its lower edge, also when the
            // client sends the old height along or asks for a new one.
            foreach (string sent in new[] { "", @", ""frameHeight"": " + Number(height), @", ""frameHeight"": null" })
            {
                var grown = Edit(start, @"[ { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""runs"": 5" + sent + " } } ]");
                double taller = grown.RunHistoryFrameHeight(grown.Tiles[0]);
                Assert.IsTrue(taller > height, "Five runs need more room than three.");
                Assert.AreEqual(taller, grown.Tiles[0].FrameHeight.Value, 1e-6, $"Five runs{sent}.");
                Assert.AreEqual(below + taller - height, grown.Tiles[1].Y.Value, 1e-6, $"The tile below follows{sent}.");
            }
        }

        [TestMethod]
        public void FullWidthIsADocumentFieldTheRendererReads()
        {
            const string tiles = @"""tiles"": [ { ""kind"": ""chart"", ""key"": ""framerates"", ""unit"": ""FPS"" } ]";
            var document = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 1280, ""scale"": 1.5, ""fullWidth"": true, " + tiles + " }"),
                "Strip", NoSources);
            Assert.IsTrue(document.FullWidth);
            Assert.AreEqual(true, (bool?)OverlayTileDocument.ToJson(document)["fullWidth"]);
            var scene = JObject.Parse(document.ToJson());
            Assert.AreEqual(true, (bool?)scene["fullWidth"], "The scene carries the request to the renderers.");
            Assert.IsTrue(OsdDesignDocument.FromJson(document.ToJson()).FullWidth, "The editor opens it unchanged.");

            var fixedWidth = OverlayTileDocument.FromJson(JObject.Parse("{ " + tiles + " }"), "Panel", NoSources);
            Assert.IsFalse(fixedWidth.FullWidth);
            Assert.IsNull(OverlayTileDocument.ToJson(fixedWidth)["fullWidth"], "Designs without it neither exchange nor export it.");
            Assert.IsNull(JObject.Parse(fixedWidth.ToJson())["fullWidth"]);
            var error = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""fullWidth"": ""yes"", " + tiles + " }"), "Strip", NoSources));
            StringAssert.Contains(error.Message, "'fullWidth'");

            // The edge a full-width design sits at goes with it; other designs follow the overlay placement.
            var bottom = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""fullWidth"": true, ""edge"": ""bottom"", " + tiles + " }"),
                "Strip", NoSources);
            Assert.AreEqual("bottom", bottom.Edge);
            Assert.AreEqual("bottom", (string)OverlayTileDocument.ToJson(bottom)["edge"]);
            Assert.AreEqual("bottom", (string)JObject.Parse(bottom.ToJson())["edge"], "The scene carries the edge to the renderers.");
            Assert.AreEqual("bottom", OsdDesignDocument.FromJson(bottom.ToJson()).Edge, "The editor opens it unchanged.");
            Assert.AreEqual("anchor", document.Edge);
            Assert.IsNull(JObject.Parse(document.ToJson())["edge"], "Without an edge the overlay placement decides.");
            bottom.FullWidth = false;
            Assert.IsNull(JObject.Parse(bottom.ToJson())["edge"], "Only a full-width design names its edge.");
            Assert.IsNull(OverlayTileDocument.ToJson(bottom)["edge"]);
            error = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""fullWidth"": true, ""edge"": ""left"", " + tiles + " }"), "Strip", NoSources));
            StringAssert.Contains(error.Message, "'edge'");
        }

        [TestMethod]
        public void AChartLineWidthIsATileFieldTheRendererDraws()
        {
            // The lines of a chart ("Graph line width") have a width of their own, apart from the outline and
            // the grid lines, in design units like every size.
            const string chart = @"""kind"": ""chart"", ""key"": ""frametimes"", ""frameWidth"": 300, ""frameHeight"": 120,
                ""showLabels"": false, ""showBorder"": false, ""color"": ""#FF0000FF"", ""chartBackgroundColor"": ""#000000FF""";
            OsdDesignDocument Document(string width) => OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""width"": 320, ""scale"": 1.5, ""tiles"": [ { " + chart + width + " } ] }"), "Lines", NoSources);
            var thick = Document(@", ""chartLineWidth"": 2, ""chartBorderWidth"": 1");
            Assert.AreEqual(2.0, thick.Tiles[0].ChartLineWidth);
            Assert.AreEqual(2.0, (double?)OverlayTileDocument.ToJson(thick)["tiles"][0]["chartLineWidth"], "The tile document exchanges it.");
            string json = thick.ToJson();
            var widget = JObject.Parse(json).Descendants().OfType<JObject>().Single(item => (string)item["type"] == "chart");
            Assert.AreEqual((3.0, 1.5), ((double)widget["lineWidth"], (double)widget["borderWidth"]),
                "The renderer receives both widths at the design's scale.");
            Assert.AreEqual(json, OsdDesignDocument.FromJson(json).ToJson(), "The editor opens it unchanged.");
            var thin = Document("");
            Assert.IsNull(thin.Tiles[0].ChartLineWidth);
            Assert.IsFalse(thin.ToJson().Contains("lineWidth"), "A chart without its own width exports none.");
            Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Document(@", ""chartLineWidth"": 9"));

            // A steady 10 ms stream draws a flat line, three pixels wide at 100 % instead of one.
            int thinRows = Rows(thin), thickRows = Rows(thick);
            Assert.IsTrue(thinRows is 1 or 2, $"Without its own width the line stays one pixel wide, not {thinRows}.");
            Assert.IsTrue(thickRows is 3 or 4, $"2 design units at scale 1.5 draw a line three pixels wide, not {thickRows}.");

            static int Rows(OsdDesignDocument document)
            {
                const int width = 640, height = 320, stride = width * 4;
                using var preview = new CapFrameX.OSD.Interop.OsdPreview();
                Assert.IsTrue(preview.CreateBitmap(width, height));
                Assert.IsTrue(preview.LoadTemplateJson(document.ToJson()));
                Assert.IsTrue(preview.SetMetricsJson("{}"));
                preview.PushSamples(Enumerable.Range(0, 601).Select(i => new CapFrameX.OSD.Interop.OsdStreamSample(1000 + i * 10.0, 10, 0)).ToArray());
                var tiles = new CapFrameX.OSD.Interop.OsdPreviewTileRect[1];
                Assert.AreEqual(1, preview.GetLayout(out var layout, tiles));
                Assert.AreEqual(1, layout.Scale, .001, "The scene must fit the bitmap unscaled.");
                var pixels = new byte[stride * height];
                var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
                try { Assert.IsTrue(preview.RenderBitmap(handle.AddrOfPinnedObject(), pixels.Length, stride, .05)); }
                finally { handle.Free(); }
                int x = (int)(tiles[0].X + tiles[0].Width / 2), rows = 0;
                for (int y = (int)tiles[0].Y; y < (int)(tiles[0].Y + tiles[0].Height); y++)
                    if (pixels[y * stride + x * 4 + 2] > 128 && pixels[y * stride + x * 4 + 1] < 64) rows++; // BGRA: red
                return rows;
            }
        }

        [TestMethod]
        public void AGaugeValueHasASizeOfItsOwnAndAGridGaugeGrowsPastAChartsHeight()
        {
            // A gauge draws its value in the design's text size unless it names one of its own ("Value size"
            // under "Gauge arc"). In a grid its height is its diameter: up to 512 design units, the renderer's
            // 1024 at the largest scale, where every other kind but a row block stops at 240.
            OsdDesignDocument Document(string fields) => OverlayTileDocument.FromJson(JObject.Parse(
                @"{ ""layout"": ""grid"", ""width"": 600, ""columns"": 1, ""scale"": 1.5, ""tiles"": [ { ""kind"": ""gauge"", ""key"": ""gpuLoad"",
                ""label"": ""GPU"", ""unit"": ""%""" + fields + " } ] }"), "Gauge", NoSources);
            static JObject Gauge(OsdDesignDocument document) =>
                JObject.Parse(document.ToJson()).Descendants().OfType<JObject>().Single(item => (string)item["type"] == "gauge");

            var sized = Document(@", ""gaugeValueSize"": 48, ""height"": 360");
            Assert.AreEqual(48.0, sized.Tiles[0].GaugeValueSize);
            Assert.AreEqual(48.0, (double?)OverlayTileDocument.ToJson(sized)["tiles"][0]["gaugeValueSize"], "The tile document exchanges it.");
            Assert.AreEqual((72.0, 540.0), ((double)Gauge(sized)["valueSize"], (double)Gauge(sized)["diameter"]),
                "The renderer receives the value size and the diameter at the design's scale.");
            string json = sized.ToJson();
            Assert.AreEqual(json, OsdDesignDocument.FromJson(json).ToJson(), "The editor opens it unchanged.");
            using (var preview = new CapFrameX.OSD.Interop.OsdPreview())
            {
                Assert.IsTrue(preview.CreateBitmap(640, 640));
                Assert.IsTrue(preview.LoadTemplateJson(json), "The renderer accepts a gauge value size.");
            }

            var plain = Document("");
            Assert.IsNull(plain.Tiles[0].GaugeValueSize);
            Assert.IsFalse(Gauge(plain).ContainsKey("valueSize"), "A gauge without a size of its own exports none, as before.");
            Assert.AreEqual(512.0, Document(@", ""height"": 512").Tiles[0].Height);
            Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Document(@", ""height"": 513"));
            Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Document(@", ""gaugeValueSize"": 129"));
            Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(JObject.Parse(
                @"{ ""layout"": ""grid"", ""width"": 600, ""tiles"": [ { ""kind"": ""chart"", ""key"": ""frametimes"", ""height"": 241 } ] }"), "Chart", NoSources));
        }

        [TestMethod]
        public void ContainerChildrenAreSizedToTheContainerAndTheContainerGrows()
        {
            var document = OverlayTileDocument.FromJson(JObject.Parse(@"{
                ""width"": 400, ""columns"": 1,
                ""tiles"": [ { ""kind"": ""container"", ""padding"": 10, ""children"": [
                    { ""kind"": ""text"", ""text"": ""GPU"" },
                    { ""kind"": ""metric"", ""key"": ""gpuTemp"", ""label"": ""Temp"" }
                ] } ]}"), "Card", NoSources);

            var card = document.Tiles[0];
            Assert.AreEqual(400, card.FrameWidth);
            foreach (var child in card.Children)
                Assert.IsTrue(child.X + child.FrameWidth <= 380 + 1e-7, "Children stay inside the container's inner width.");
            double childrenBottom = card.Children.Max(child => child.Y.Value + child.FrameHeight.Value);
            Assert.IsTrue(card.FrameHeight >= childrenBottom + 20, "The container's height includes its children and padding.");
            Assert.AreEqual("Text", card.Children[0].Label);
        }

        [TestMethod]
        public void UnknownFieldsAndKindsNameTheTileAndSuggestTheField()
        {
            var typo = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""tiles"": [ { ""kind"": ""metric"" }, { ""kind"": ""metric"", ""lable"": ""FPS"" } ] }"), "Typo", NoSources));
            StringAssert.Contains(typo.Message, "Tile 1");
            StringAssert.Contains(typo.Message, "'label'");

            var kind = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""tiles"": [ { ""kind"": ""sparkline"" } ] }"), "Kind", NoSources));
            StringAssert.Contains(kind.Message, "unknown kind 'sparkline'");

            var document = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""colour"": ""#FFFFFFFF"", ""tiles"": [ { ""kind"": ""metric"" } ] }"), "Field", NoSources));
            StringAssert.Contains(document.Message, "'colour'");
        }

        [TestMethod]
        public void EditorValidationErrorsNameTheDeepestFailingTile()
        {
            var top = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(JObject.Parse(@"{
                ""tiles"": [ { ""kind"": ""metric"" }, { ""kind"": ""metric"", ""label"": ""Huge"", ""valueSize"": 200 } ] }"), "Range", NoSources));
            StringAssert.Contains(top.Message, "Tile 1 (metric 'Huge')");

            var nested = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(JObject.Parse(@"{
                ""tiles"": [ { ""kind"": ""container"", ""children"": [
                    { ""kind"": ""text"", ""text"": ""ok"" },
                    { ""kind"": ""metric"", ""label"": ""Precise"", ""digits"": 9 } ] } ] }"), "Nested", NoSources));
            StringAssert.Contains(nested.Message, "Tile 0/1 (metric 'Precise')");
        }

        [TestMethod]
        public void SemanticKeysBindToThisMachinesReadingAndGroupKeysFillTheMembers()
        {
            var sources = new List<OsdTelemetrySource>
            {
                new OsdTelemetrySource { Key = "sensor:gpu%2Ftemp", Name = "GPU Core", Unit = "°C", Category = "Graphics", SemanticKey = "gpuTemp" }
            };
            for (int core = 0; core < 4; core++)
                sources.Add(new OsdTelemetrySource
                {
                    Key = "sensor:cpu%2Fclock%2F" + core, Name = "Core #" + core, Unit = "MHz", Category = "Processor",
                    DeviceName = "Test CPU", DeviceKey = "device:cpu", GroupKey = "core-clocks", GroupName = "Core clocks", GroupOrder = core
                });
            string family = OsdSourceGroup.Build(sources).Single().Key;

            var document = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""gpuTemp"" },
                { ""kind"": ""group"", ""groupKey"": """ + family + @""", ""columnSpan"": 2 } ] }"), "Bound", sources);

            Assert.AreEqual("sensor:gpu%2Ftemp", document.Tiles[0].Key, "A portable role binds to the unambiguous reading.");
            Assert.AreEqual("°C", document.Tiles[0].Unit);
            Assert.AreEqual("GPU Core", document.Tiles[0].Label, "An omitted label comes from the reading.");
            var group = document.Tiles[1];
            Assert.AreEqual(4, group.GroupMembers.Count);
            Assert.AreEqual("metric", group.GroupDisplay);
            Assert.IsTrue(group.FrameHeight > 24, "The group is sized for its members.");
            CollectionAssert.AreEqual(Array.Empty<string>(), OverlayTileDocument.FindUnboundKeys(document, sources).ToArray());
        }

        [TestMethod]
        public void UnboundKeysAreReportedPerTile()
        {
            var sources = new[] { new OsdTelemetrySource { Key = "fps-key", Name = "FPS", SemanticKey = "fps" } };
            var document = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""fps"" }, { ""kind"": ""bar"", ""key"": ""missing"", ""label"": ""Nothing"" } ] }"), "Keys", sources);

            var findings = OverlayTileDocument.FindUnboundKeys(document, sources);

            Assert.AreEqual(1, findings.Count);
            StringAssert.Contains(findings[0], "Tile 1 ('Nothing')");
            StringAssert.Contains(findings[0], "'missing'");
        }

        [TestMethod]
        public void EditOperationsApplyInOrderOnTheTileDocument()
        {
            var start = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"" },
                { ""kind"": ""metric"", ""key"": ""frametime"", ""label"": ""Frame time"" },
                { ""kind"": ""container"", ""columnSpan"": 2, ""children"": [ { ""kind"": ""text"", ""text"": ""A"" } ] } ] }"), "Edit", NoSources);

            var edited = OverlayTileDocument.ApplyOperations(OverlayTileDocument.ToJson(start), JArray.Parse(@"[
                { ""op"": ""setDocument"", ""values"": { ""accent"": ""#FF6A00FF"" } },
                { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""valueSize"": 40, ""frameWidth"": null, ""frameHeight"": null } },
                { ""op"": ""addTile"", ""parent"": ""2"", ""tile"": { ""kind"": ""text"", ""text"": ""B"" } },
                { ""op"": ""moveTile"", ""path"": ""1"", ""index"": 0 },
                { ""op"": ""remove_tile"", ""path"": ""2/0"" }
            ]"));
            var document = OverlayTileDocument.FromJson(edited, "Edit", NoSources);

            Assert.AreEqual("#FF6A00FF", document.Accent);
            Assert.AreEqual("Frame time", document.Tiles[0].Label, "moveTile changed the layer order.");
            Assert.AreEqual(40, document.Tiles[1].ValueSize);
            Assert.IsTrue(document.Tiles[1].FrameHeight > start.Tiles[0].FrameHeight, "A null frame is recomputed for the larger value.");
            Assert.AreEqual(1, document.Tiles[2].Children.Count);
            Assert.AreEqual("B", document.Tiles[2].Children[0].Text);
        }

        [TestMethod]
        public void InvalidOperationsNameTheirIndex()
        {
            var document = OverlayTileDocument.ToJson(OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""tiles"": [ { ""kind"": ""metric"" } ] }"), "Ops", NoSources));

            var path = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.ApplyOperations(document,
                JArray.Parse(@"[ { ""op"": ""setDocument"", ""values"": { ""gap"": 4 } }, { ""op"": ""removeTile"", ""path"": ""5"" } ]")));
            StringAssert.Contains(path.Message, "Operation 1 (removeTile)");
            StringAssert.Contains(path.Message, "'5'");

            var parent = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.ApplyOperations(document,
                JArray.Parse(@"[ { ""op"": ""addTile"", ""parent"": ""0"", ""tile"": { ""kind"": ""text"" } } ]")));
            StringAssert.Contains(parent.Message, "not a container");

            var name = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.ApplyOperations(document,
                JArray.Parse(@"[ { ""op"": ""setDocument"", ""values"": { ""name"": ""Other"" } } ]")));
            StringAssert.Contains(name.Message, "cfx_rename_tile_profile");
        }

        [TestMethod]
        public void TilesMoveIntoAContainerWhereTheyStandAndACopyTakesAFreeSpot()
        {
            var start = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"" },
                { ""kind"": ""metric"", ""key"": ""frametime"", ""label"": ""Frame time"" },
                { ""kind"": ""chart"", ""columnSpan"": 2, ""frameHeight"": 120 } ] }"), "Card", NoSources);
            var frames = start.Tiles.Select(start.AbsoluteTileFrame).ToArray();

            var placed = Edit(start, @"[ { ""op"": ""placeIntoContainer"", ""paths"": [""0"", ""1""], ""label"": ""Readings"" } ]");

            Assert.AreEqual(2, placed.Tiles.Count, "The container takes the layer of the topmost tile it holds.");
            var card = placed.Tiles[0];
            Assert.AreEqual(("container", "Readings", 2), (card.Kind, card.Label, card.Children.Count));
            AssertFrame(System.Windows.Rect.Union(frames[0], frames[1]), placed.TileFrame(card), "The container is the bounding box of its tiles.");
            AssertFrame(frames[0], placed.AbsoluteTileFrame(card.Children[0]), "A placed tile stays where it was.");
            AssertFrame(frames[1], placed.AbsoluteTileFrame(card.Children[1]), "A placed tile stays where it was.");
            AssertFrame(frames[2], placed.AbsoluteTileFrame(placed.Tiles[1]), "The other tiles do not move.");

            var copied = Edit(start, @"[ { ""op"": ""duplicateTile"", ""path"": ""0"" } ]");
            Assert.AreEqual(4, copied.Tiles.Count);
            Assert.AreEqual("FPS", copied.Tiles[1].Label, "The copy is the layer above its original.");
            var copy = copied.TileFrame(copied.Tiles[1]);
            copy.Inflate(-.1, -.1);
            Assert.IsFalse(copied.Tiles.Where((_, index) => index != 1).Any(tile => copied.TileFrame(tile).IntersectsWith(copy)),
                "The copy takes a free spot.");

            var level = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Edit(placed,
                @"[ { ""op"": ""placeIntoContainer"", ""paths"": [""0/0"", ""1""] } ]"));
            StringAssert.Contains(level.Message, "Operation 0 (placeIntoContainer)");
        }

        [TestMethod]
        public void AContainerIsTrimmedAndResizedAsInTheEditor()
        {
            var start = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""canvasHeight"": 240, ""tiles"": [
                { ""kind"": ""container"", ""x"": 0, ""y"": 0, ""frameWidth"": 300, ""frameHeight"": 200, ""padding"": 10, ""children"": [
                    { ""kind"": ""text"", ""text"": ""A"", ""x"": 20, ""y"": 30, ""frameWidth"": 100, ""frameHeight"": 80 } ] } ] }"), "Box", NoSources);
            var child = start.AbsoluteTileFrame(start.Tiles[0].Children[0]);

            var trimmed = Edit(start, @"[ { ""op"": ""trimContainer"", ""path"": ""0"" } ]");
            AssertFrame(new System.Windows.Rect(20, 30, 120, 100), trimmed.TileFrame(trimmed.Tiles[0]), "The frame is the child plus the padding.");
            AssertFrame(child, trimmed.AbsoluteTileFrame(trimmed.Tiles[0].Children[0]), "The child keeps its place on the screen.");

            // One side given: the other follows, so the contents scale evenly.
            var scaled = Edit(start, @"[ { ""op"": ""resizeContainer"", ""path"": ""0"", ""width"": 160 } ]");
            AssertFrame(new System.Windows.Rect(0, 0, 160, 110), scaled.TileFrame(scaled.Tiles[0]), "Half the inner width takes half the inner height.");
            AssertFrame(new System.Windows.Rect(10, 15, 50, 40), scaled.TileFrame(scaled.Tiles[0].Children[0]), "The child scales with its container.");
            Assert.AreEqual(14, scaled.Tiles[0].Children[0].ValueSize, "The text scales too.");

            var framed = Edit(start, @"[ { ""op"": ""resizeContainer"", ""path"": ""0"", ""width"": 200, ""scaleContents"": false } ]");
            AssertFrame(new System.Windows.Rect(0, 0, 200, 200), framed.TileFrame(framed.Tiles[0]), "Without scaling only the given side changes.");
            AssertFrame(new System.Windows.Rect(20, 30, 100, 80), framed.TileFrame(framed.Tiles[0].Children[0]), "The child stays as it is.");
            var cut = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Edit(start,
                @"[ { ""op"": ""resizeContainer"", ""path"": ""0"", ""width"": 100, ""scaleContents"": false } ]"));
            StringAssert.Contains(cut.Message, "Operation 0 (resizeContainer)");
        }

        [TestMethod]
        public void AnotherProfilesTilesAreMergedBelowWithTheirLook()
        {
            var start = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""accent"": ""#00FF00FF"", ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"" } ] }"), "Base", NoSources);
            var other = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 240, ""accent"": ""#FF0000FF"", ""tiles"": [
                { ""kind"": ""text"", ""text"": ""Other"" }, { ""kind"": ""metric"", ""key"": ""frametime"", ""label"": ""Second"" } ] }"), "Other", NoSources);
            var context = new OverlayTileEditContext
            {
                LoadProfile = name => name == "Other" ? OsdDesignDocument.FromJson(other.ToJson())
                    : throw new OverlayDesignAuthoringException($"There is no tile profile '{name}'.")
            };
            double bottom = start.TileFrame(start.Tiles[0]).Bottom;

            var all = Edit(start, @"[ { ""op"": ""mergeProfile"", ""profile"": ""Other"" } ]", context);
            Assert.AreEqual(3, all.Tiles.Count);
            Assert.AreEqual("Other", all.Tiles[1].Text);
            Assert.IsTrue(all.Tiles.Skip(1).All(tile => tile.Y >= bottom), "The added tiles stand below the design's own.");
            Assert.AreEqual("#FF0000FF", OsdTileStyle.Resolve(all, all.Tiles[1], OsdTileStyle.Primary), true,
                "A color the tile left to its profile's accent becomes its own.");
            Assert.AreEqual("#00FF00FF", all.Accent, "The design keeps its own defaults.");

            var one = Edit(start, @"[ { ""op"": ""mergeProfile"", ""profile"": ""Other"", ""tiles"": [1] } ]", context);
            Assert.AreEqual(2, one.Tiles.Count);
            Assert.AreEqual("Second", one.Tiles[1].Label);

            var missing = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Edit(start,
                @"[ { ""op"": ""mergeProfile"", ""profile"": ""Nowhere"" } ]", context));
            StringAssert.Contains(missing.Message, "Operation 0 (mergeProfile)");
            StringAssert.Contains(missing.Message, "'Nowhere'");
            var index = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Edit(start,
                @"[ { ""op"": ""mergeProfile"", ""profile"": ""Other"", ""tiles"": [2] } ]", context));
            StringAssert.Contains(index.Message, "no top-level tile");
        }

        [TestMethod]
        public void AGroupTakesTheReadingsOfOneCoreTypeAndItsMembersAreRelabelled()
        {
            var sources = new List<OsdTelemetrySource>();
            for (int thread = 0; thread < 8; thread++)
                sources.Add(new OsdTelemetrySource
                {
                    Key = "sensor:cpu%2Fload%2F" + thread, Name = "CPU Core #" + (thread + 1), Unit = "%", Category = "Processor",
                    DeviceName = "Test CPU", DeviceKey = "device:cpu", GroupKey = "thread-loads", GroupName = "Thread loads",
                    GroupOrder = thread, CoreType = thread < 4 ? "P" : "E", CoreIndex = thread
                });
            string family = OsdSourceGroup.Build(sources).Single().Key;
            var context = new OverlayTileEditContext { Sources = sources };
            string[] Keys(OsdDesignTile tile) => tile.GroupMembers.Select(member => member.Key).ToArray();
            string[] Labels(OsdDesignTile tile) => tile.GroupMembers.Select(member => member.Label).ToArray();
            var performance = sources.Take(4).Select(source => source.Key).ToArray();
            var efficiency = sources.Skip(4).Select(source => source.Key).ToArray();

            // A new group of one core type: the family's key with the type, as the editor stores it.
            var start = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""tiles"": [
                { ""kind"": ""group"", ""groupKey"": """ + family + @"|P"", ""columnSpan"": 2 } ] }"), "Cores", sources);
            Assert.AreEqual(family + "|P", start.Tiles[0].GroupKey);
            CollectionAssert.AreEqual(performance, Keys(start.Tiles[0]));
            var defaults = Labels(start.Tiles[0]);

            var swapped = Edit(start, @"[ { ""op"": ""setGroupReadings"", ""path"": ""0"", ""groupKey"": """ + family + @"|E"" },
                { ""op"": ""numberGroupMembers"", ""path"": ""0"" } ]", context);
            Assert.AreEqual(family + "|E", swapped.Tiles[0].GroupKey);
            CollectionAssert.AreEqual(efficiency, Keys(swapped.Tiles[0]));
            CollectionAssert.AreEqual(new[] { "1", "2", "3", "4" }, Labels(swapped.Tiles[0]));

            var back = Edit(swapped, @"[ { ""op"": ""setGroupReadings"", ""path"": ""0"", ""groupKey"": """ + family + @""", ""coreType"": ""p"" } ]", context);
            CollectionAssert.AreEqual(performance, Keys(back.Tiles[0]));
            CollectionAssert.AreEqual(new[] { "1", "2", "3", "4" }, Labels(back.Tiles[0]), "Numbered members stay numbered.");

            var named = Edit(back, @"[ { ""op"": ""resetGroupMemberLabels"", ""path"": ""0"" } ]", context);
            CollectionAssert.AreEqual(defaults, Labels(named.Tiles[0]), "Every member has the short name of its reading again.");

            var whole = Edit(back, @"[ { ""op"": ""setGroupReadings"", ""path"": ""0"", ""groupKey"": """ + family + @""" } ]", context);
            Assert.AreEqual(8, whole.Tiles[0].GroupMembers.Count);
            Assert.IsTrue(whole.TileFrame(whole.Tiles[0]).Height >= back.TileFrame(back.Tiles[0]).Height, "The tile holds every member.");

            var unknown = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Edit(start,
                @"[ { ""op"": ""setGroupReadings"", ""path"": ""0"", ""groupKey"": ""device:gpu|fans|RPM"" } ]", context));
            StringAssert.Contains(unknown.Message, "cfx_list_tile_sources");
            var empty = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.FromJson(JObject.Parse(
                @"{ ""tiles"": [ { ""kind"": ""group"", ""groupKey"": """ + family + @"|LPE"" } ] }"), "Cores", sources));
            StringAssert.Contains(empty.Message, "core type LPE");
        }

        [TestMethod]
        public void ATilesStyleIsCopiedToItsKindAndReset()
        {
            var start = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"", ""valueColor"": ""#FF0000FF"", ""backgroundColor"": ""#101010FF"", ""borderWidth"": 2 },
                { ""kind"": ""metric"", ""key"": ""frametime"", ""label"": ""Frame time"" },
                { ""kind"": ""text"", ""text"": ""Title"" } ] }"), "Style", NoSources);

            var copied = Edit(start, @"[ { ""op"": ""copyStyle"", ""path"": ""0"" } ]");
            Assert.AreEqual(("#FF0000FF", "#101010FF"), (copied.Tiles[1].ValueColor, copied.Tiles[1].BackgroundColor));
            Assert.AreEqual(2.0, copied.Tiles[1].BorderWidth, "The border goes along with the colors.");
            Assert.IsNull(copied.Tiles[2].BackgroundColor, "Only tiles of the same kind take the style.");

            var reset = Edit(copied, @"[ { ""op"": ""resetColors"", ""path"": ""0"" } ]");
            Assert.IsNull(reset.Tiles[0].ValueColor);
            Assert.IsNull(reset.Tiles[0].BackgroundColor);
            Assert.AreEqual("#FF0000FF", reset.Tiles[1].ValueColor, "The other tiles keep their colors.");
        }

        [TestMethod]
        public void PalettePresetsAreAddedAndAFlowDesignBecomesACanvas()
        {
            var canvas = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 320, ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"" },
                { ""kind"": ""bar"", ""key"": ""gpuLoad"", ""label"": ""GPU"", ""frameWidth"": 200 } ] }"), "Presets", NoSources);

            var added = Edit(canvas, @"[ { ""op"": ""addPreset"", ""preset"": ""stutterCharts"" },
                { ""op"": ""addPreset"", ""preset"": ""cfxBanner"", ""index"": 0 } ]");
            Assert.AreEqual(4, added.Tiles.Count);
            var banner = added.Tiles[0];
            Assert.AreEqual("image", banner.Kind);
            StringAssert.StartsWith(banner.DataUri, "data:image/png;base64,");
            Assert.AreEqual(320.0, banner.FrameWidth, "The banner spans the canvas.");
            Assert.AreEqual(64.0, banner.FrameHeight, "The banner keeps its ratio of 5:1.");
            var charts = added.Tiles[3];
            Assert.AreEqual(("container", 2), (charts.Kind, charts.Children.Count));
            Assert.IsTrue(charts.Children.All(chart => chart.Kind == "chart" && chart.ChartLines.Count == 2 && chart.ChartLines[1].IsStutter));
            CollectionAssert.AreEqual(new[] { "frametimes", "displaytimes" }, charts.Children.Select(chart => chart.Key).ToArray());
            var frames = added.Tiles.Select(added.TileFrame).ToArray();
            for (int first = 0; first < frames.Length; first++)
                for (int second = first + 1; second < frames.Length; second++)
                {
                    var inner = frames[second];
                    inner.Inflate(-.1, -.1);
                    Assert.IsFalse(frames[first].IntersectsWith(inner), $"Tiles {first} and {second} overlap.");
                }

            // A bar turns with its frame: as tall as it was long.
            var bar = canvas.TileFrame(canvas.Tiles[1]);
            var turned = Edit(canvas, @"[ { ""op"": ""setBarOrientation"", ""path"": ""1"", ""orientation"": ""vertical"" } ]");
            Assert.IsTrue(turned.Tiles[1].IsVerticalBar);
            Assert.AreEqual(bar.Width, turned.Tiles[1].FrameHeight);
            Assert.IsTrue(turned.Tiles[1].FrameWidth < bar.Width);

            var grid = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""layout"": ""grid"", ""columns"": 2, ""tiles"": [
                { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"" },
                { ""kind"": ""metric"", ""key"": ""frametime"", ""label"": ""Frame time"" } ] }"), "Flow", NoSources);
            var flowing = Edit(grid, @"[ { ""op"": ""addPreset"", ""preset"": ""stutterCharts"" } ]");
            Assert.IsFalse(flowing.IsCanvas, "A flow design gets the two charts as tiles and stays one.");
            Assert.AreEqual(4, flowing.Tiles.Count);
            Assert.IsTrue(flowing.Tiles.Skip(2).All(chart => chart.Kind == "chart" && chart.ColumnSpan == 2));

            var frozen = Edit(grid, @"[ { ""op"": ""enableCanvas"" } ]");
            Assert.IsTrue(frozen.IsCanvas);
            Assert.AreEqual(frozen.Tiles[0].Y, frozen.Tiles[1].Y, "Two tiles of a two-column flow stay side by side.");
            Assert.IsTrue(frozen.Tiles[1].X >= frozen.TileFrame(frozen.Tiles[0]).Right);

            var preset = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => Edit(canvas, @"[ { ""op"": ""addPreset"", ""preset"": ""ryzen9Badge"" } ]"));
            StringAssert.Contains(preset.Message, "cfxBanner");
        }

        [TestMethod]
        public void EditorCommandsNeedAValidDesignAndTheGuideNamesEveryOperation()
        {
            var document = OverlayTileDocument.ToJson(OverlayTileDocument.FromJson(
                JObject.Parse(@"{ ""tiles"": [ { ""kind"": ""metric"" } ] }"), "Ops", NoSources));

            var invalid = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.ApplyOperations(document, JArray.Parse(
                @"[ { ""op"": ""updateTile"", ""path"": ""0"", ""values"": { ""digits"": 9 } }, { ""op"": ""enableCanvas"" } ]")));
            StringAssert.Contains(invalid.Message, "Operation 1 (enableCanvas)");
            StringAssert.Contains(invalid.Message, "valid before this operation");

            var kind = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.ApplyOperations(document,
                JArray.Parse(@"[ { ""op"": ""trimContainer"", ""path"": ""0"" } ]")));
            StringAssert.Contains(kind.Message, "needs a container tile");

            var unknown = Assert.ThrowsExactly<OverlayDesignAuthoringException>(() => OverlayTileDocument.ApplyOperations(document,
                JArray.Parse(@"[ { ""op"": ""alignTiles"" } ]")));
            foreach (string name in OverlayTileDocument.OperationNames)
            {
                StringAssert.Contains(unknown.Message, name);
                StringAssert.Contains(OverlayTileDesignGuide.Text, "- " + name + ":", $"The guide has to describe {name}.");
            }
        }

        // Applies the operations and checks that the editor opens the result unchanged.
        private static OsdDesignDocument Edit(OsdDesignDocument document, string operations, OverlayTileEditContext context = null)
        {
            var edited = OverlayTileDocument.ApplyOperations(OverlayTileDocument.ToJson(document), JArray.Parse(operations), context);
            var result = OverlayTileDocument.FromJson(edited, document.Name, context?.Sources ?? NoSources);
            string json = result.ToJson();
            Assert.AreEqual(json, OsdDesignDocument.FromJson(json).ToJson(), "The result must open in the editor unchanged.");
            return result;
        }

        private static void AssertFrame(System.Windows.Rect expected, System.Windows.Rect actual, string message)
        {
            Assert.AreEqual(expected.X, actual.X, 1e-6, message);
            Assert.AreEqual(expected.Y, actual.Y, 1e-6, message);
            Assert.AreEqual(expected.Width, actual.Width, 1e-6, message);
            Assert.AreEqual(expected.Height, actual.Height, 1e-6, message);
        }

        [TestMethod]
        public void ExplicitFramesBeyondTheCanvasGrowItWithAWarning()
        {
            var warnings = new List<string>();
            var document = OverlayTileDocument.FromJson(JObject.Parse(@"{ ""width"": 300, ""canvasHeight"": 100, ""tiles"": [
                { ""kind"": ""metric"", ""x"": 0, ""y"": 96, ""frameWidth"": 200, ""frameHeight"": 80 } ] }"), "Grow", NoSources, warnings);

            Assert.AreEqual(176, document.CanvasHeight);
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "canvas height grew");
        }

        // The scene as the renderer reads it: every widget without the editor metadata.
        private static JToken Drawn(JToken scene)
        {
            var copy = scene.DeepClone();
            foreach (var metadata in copy.SelectTokens("$..editor").ToArray()) metadata.Parent.Remove();
            return copy;
        }
    }
}
