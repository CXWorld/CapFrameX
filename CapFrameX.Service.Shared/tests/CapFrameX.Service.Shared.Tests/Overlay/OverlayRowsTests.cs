using System.Text.Json.Nodes;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Overlay.Rows;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>A design as rows of text. What is asked of it holds for any design, so most of it is asked of every shipped one.</summary>
public sealed class OverlayRowsTests
{
    private static readonly string Repository = FindRepository();

    public static TheoryData<string> Shipped =>
    [
        .. Directory.GetFiles(Path.Combine(Repository, "CapFrameX.Service.Shared", "overlay-designs"), "*.json")
            .Concat(Directory.GetFiles(Path.Combine(Repository, "CapFrameX.Service.Linux", "overlay-designs"), "*.json"))
            .Concat(Directory.GetFiles(Path.Combine(Repository, "overlay-templates"), "*.json").Where(file => !Path.GetFileName(file).StartsWith("OverlayEntry", StringComparison.Ordinal)))
            .Select(file => Path.GetRelativePath(Repository, file)),
    ];

    private static OverlayDesign Design(string file) => OverlayDesign.Parse("design", File.ReadAllText(Path.Combine(Repository, file)));

    [Theory]
    [MemberData(nameof(Shipped))]
    public void Every_reading_of_a_design_is_in_its_rows_and_nothing_else(string file)
    {
        var design = Design(file);
        var rows = OverlayRows.Of(design.TemplateJson);

        Assert.Equal(design.Keys, rows.Keys.Order(StringComparer.Ordinal));

        // Charts too: as many as there are widgets for them.
        Assert.Equal(CountOf(design.TemplateJson, "chart"), Parts(rows).OfType<OverlayRowChart>().Count());
    }

    [Theory]
    [MemberData(nameof(Shipped))]
    public void A_reading_is_never_there_without_saying_what_it_is(string file)
    {
        foreach (var group in OverlayRows.Of(Design(file).TemplateJson).Groups)
        {
            var parts = group.SelectMany(row => row.Parts).ToArray();
            var hasName = parts.Any(part => part is OverlayRowText or OverlayRowReading { Label: not null } or OverlayRowReading { IsText: true });

            foreach (var reading in parts.OfType<OverlayRowReading>().Where(reading => reading is { Label: null, IsText: false }))
            {
                Assert.NotEmpty(reading.Number.Unit);
                Assert.True(hasName, reading.Number.Key);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Shipped))]
    public void Everything_can_be_read_over_a_game(string file)
    {
        foreach (var color in Parts(OverlayRows.Of(Design(file).TemplateJson)).SelectMany(ColorsOf))
        {
            Assert.Equal(color, color.Readable());
        }
    }

    [Theory]
    [MemberData(nameof(Shipped))]
    public void The_picture_of_the_rows_is_a_design_with_the_same_readings(string file)
    {
        var design = Design(file);
        var picture = OverlayDesign.Parse("rows", OverlayRowsPicture.Of(OverlayRows.Of(design.TemplateJson)));

        Assert.Equal(design.Keys, picture.Keys);
        Assert.DoesNotContain("\"image\"", picture.TemplateJson, StringComparison.Ordinal);
    }

    [Fact]
    public void The_rows_are_those_a_person_reads_off_the_design()
    {
        // Names above, beside and in the same tile; a badge and a brand that are no names; a large number beside two small ones.
        Assert.Equal(
            """
            FPS fpsCurrent | 1% LOW fps1pctLow
            AVG fps

            FRAME TIME frametime ms
            ~frametimes

            - gpuNameShort
            LOAD gpuLoad % | TEMP gpuTemp °C | CLOCK gpuClock GHz | POWER gpuPower W

            - cpuNameShort
            LOAD cpuLoad % | TEMP cpuTemp °C | CLOCK cpuClock GHz | POWER cpuPower W

            VRAM vramUsed GB | RAM ramUsed GB
            """.ReplaceLineEndings("\n"),
            Written(OverlayRows.Of(Design("CapFrameX.Service.Shared/overlay-designs/RTX-50-Ryzen-3D-APEX.json").TemplateJson)));
    }

    [Fact]
    public void A_number_has_its_name_before_a_chart_that_is_as_near()
    {
        Assert.StartsWith(
            "FRAMERATE fpsCurrent FPS | 1% LOW fps1pctLow\nAVG fps\n- frametime ms\n~frametimes\n",
            Written(OverlayRows.Of(Design("CapFrameX.Service.Shared/overlay-designs/AQUALINE-GeForce-RTX.json").TemplateJson)));
    }

    [Fact]
    public void Cores_are_columns_and_not_numbers()
    {
        var rows = Written(OverlayRows.Of(Design("CapFrameX.Service.Shared/overlay-designs/BLUELINE-Core-9.json").TemplateJson));

        Assert.Contains("P-CORES #8\nE-CORES #16\nLP-E #4", rows);
        Assert.StartsWith("FPS fpsCurrent\n1% LOW fps1pctLow | AVG fps", rows);
    }

    [Fact]
    public void An_outline_that_is_drawn_as_copies_is_one_text()
    {
        Assert.Equal(
            "AVERAGE fps FPS | 1% LOW fps1pctLow FPS | FRAME RATE fpsCurrent FPS\nFRAME TIME (ms) ~frametimes\nFRAME RATE (FPS) ~framespersecond",
            Written(OverlayRows.Of(Design("CapFrameX.Service.Shared/overlay-designs/Performance-Strip.json").TemplateJson)));
    }

    [Theory]
    [InlineData("""{"type":"panel","children":[{"type":"metric","key":"gpuLoad","label":"Load","unit":"%"},{"type":"metric","key":"fps","label":"Average"}]}""", "Load gpuLoad %\nAverage fps")]
    [InlineData("""{"type":"grid","columns":2,"children":[{"type":"metric","key":"gpuLoad","label":"a"},{"type":"metric","key":"cpuLoad","label":"b"},{"type":"metric","key":"fps","label":"c"}]}""", "a gpuLoad | b cpuLoad\nc fps")]
    [InlineData("""{"type":"hstack","children":[{"type":"text","text":"GPU"},{"type":"metric","key":"gpuLoad","unit":"%"},{"type":"metric","key":"gpuTemp","unit":"°C"}]}""", "GPU gpuLoad % | - gpuTemp °C")]
    public void It_knows_every_way_to_arrange_tiles(string root, string rows) => Assert.Equal(rows, Written(OverlayRows.Of($$"""{"version":1,"root":{{root}}}""")));

    [Fact]
    public void A_gauge_or_a_bar_is_its_number_unless_that_is_there_already()
    {
        const string design = """
            {"version":1,"root":{"type":"panel","children":[
              {"type":"gauge","key":"gpuLoad","label":"GPU","unit":"%","digits":1},
              {"type":"bar","key":"cpuLoad","label":"CPU","unit":"%"},
              {"type":"metric","key":"cpuLoad","label":"Load","unit":"%"}]}}
            """;

        Assert.Equal("GPU gpuLoad %\nLoad cpuLoad %", Written(OverlayRows.Of(design)));
    }

    [Fact]
    public void What_a_reading_is_called_is_known_where_the_design_does_not_say()
    {
        const string design = """{"version":1,"root":{"type":"panel","children":[{"type":"metric","key":"fps"},{"type":"metric","key":"captureStatus"},{"type":"metric","key":"graphicsApi"}]}}""";

        Assert.Equal("Average frame rate fps\nCapture status captureStatus\n- graphicsApi", Written(OverlayRows.Of(design)));
    }

    [Fact]
    public void What_a_design_hides_is_not_shown()
    {
        const string design = """
            {"version":1,"root":{"type":"panel","children":[
              {"type":"text","text":"secret","color":"#FFFFFF00"},
              {"type":"metric","key":"fps","label":"fps","valueColor":"#FFFFFF08"},
              {"type":"metric","key":"cpuLoad","label":"CPU","unit":"%"}]}}
            """;

        Assert.Equal("CPU cpuLoad %", Written(OverlayRows.Of(design)));
    }

    [Fact]
    public void Limits_two_numbers_and_durations_come_along()
    {
        const string design = """
            {"version":1,"theme":{"good":"#00FF00FF","bad":"#FF0000FF"},"root":{"type":"panel","children":[
              {"type":"metric","key":"gpuTemp","label":"GPU","unit":"°C","format":"%.1f","thresholds":{"warn":70,"bad":80,"higherIsBetter":false}},
              {"type":"metric","key":"vramUsed","label":"VRAM","unit":"GB","valueColor":"#FFFFFFFF","thresholds":{"warn":1,"bad":2},"secondaryKey":"vramTotal","secondaryUnit":"GB","secondaryDigits":1,"valueScale":0.5},
              {"type":"metric","key":"captureTimer","label":"Time","valueFormat":"duration"}]}}
            """;
        var parts = Parts(OverlayRows.Of(design)).Cast<OverlayRowReading>().ToArray();
        var values = OverlayRowValues.Of("""{"gpuTemp":75.26,"vramUsed":9.4,"vramTotal":16,"captureTimer":3725.9}""");

        Assert.Equal("75.3", values.Write(parts[0].Number, out var hasUnit));
        Assert.True(hasUnit);
        Assert.Equal(parts[0].Limits!.WarnColor, values.Color(parts[0]));
        Assert.Equal("00FF00", OverlayRowValues.Of("""{"gpuTemp":70}""").Color(parts[0]).Hex);
        Assert.Equal(new OverlayRowColor(255, 0, 0).Readable(), OverlayRowValues.Of("""{"gpuTemp":80.1}""").Color(parts[0]));

        // A colour of the design's own wins over the limits, as in the renderer.
        Assert.Null(parts[1].Limits);
        Assert.Equal(("5", "16.0"), (values.Write(parts[1].Number, out _), values.Write(parts[1].Second!, out _)));
        Assert.Equal("1:02:05", values.Write(parts[2].Number, out _));
        Assert.Equal("-", OverlayRowValues.Empty.Write(parts[2].Number, out hasUnit));
        Assert.False(hasUnit);
    }

    [Theory]
    [InlineData("%.0f", 97.5, "98")]
    [InlineData("%.2f", 2.754, "2.75")]
    [InlineData("%5.1f ", 7, "7.0 ")]
    [InlineData("%+.1f", 1.26, "+1.3")]
    [InlineData("%+.1f", -1.26, "-1.3")]
    [InlineData("%.0f", -0.2, "0")]
    [InlineData("%d x", 3, "3 x")]
    [InlineData("%.0f%%", 12, "12%")]
    [InlineData("no number", 12, "no number")]
    public void Formats_are_those_of_the_renderer(string format, double value, string written) =>
        Assert.Equal(written, OverlayRowValues.Of($$"""{"key":{{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}""").Write(new OverlayRowNumber("key", string.Empty, format), out _));

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"root":[]}""")]
    public void What_is_no_design_is_refused(string design) => Assert.Throws<OverlaySceneException>(() => OverlayRows.Of(design));

    [Theory]
    [InlineData("""{"type":"panel"}""")]
    [InlineData("""{"type":"panel","layout":"canvas","children":[{"type":"panel","frameWidth":-5,"children":[{}]},{"type":"image"},{"type":"chart","width":"wide"}]}""")]
    [InlineData("""{"type":"grid","columns":0,"children":[{"type":"text","text":7},{"type":"metric","key":""},{"type":"heatmap","keys":[1,""]},{"type":"text","text":"x","size":-4}]}""")]
    [InlineData("""{"type":"metric","key":"fps","format":"%s%n","valueScale":1e308}""")]
    public void A_strange_design_does_no_harm(string root)
    {
        var rows = OverlayRows.Of($$"""{"root":{{root}}}""");

        Assert.NotNull(OverlayDesign.Parse("rows", OverlayRowsPicture.Of(rows)));
    }

    [Fact]
    public void A_dark_colour_keeps_its_hue_and_a_bright_one_everything()
    {
        Assert.Equal("FF6A5C", new OverlayRowColor(0xFF, 0x6A, 0x5C).Readable().Hex);
        Assert.Equal("FFFFFF", new OverlayRowColor(255, 255, 255).Readable().Hex);

        var green = new OverlayRowColor(0x0F, 0x23, 0x00).Readable();
        Assert.True(green.Green > green.Red && green.Red > green.Blue, green.Hex);

        var grey = new OverlayRowColor(0, 0, 0).Readable();
        Assert.True(grey.Red == grey.Green && grey.Green == grey.Blue && grey.Red > 0x80, grey.Hex);
    }

    private static IEnumerable<OverlayRowPart> Parts(OverlayRows rows) => rows.Groups.SelectMany(group => group).SelectMany(row => row.Parts);

    private static IEnumerable<OverlayRowColor> ColorsOf(OverlayRowPart part) => part switch
    {
        OverlayRowText text => [text.Color],
        OverlayRowReading reading => [reading.LabelColor, reading.Color, reading.UnitColor],
        OverlayRowChart chart => [chart.LabelColor, chart.Color],
        OverlayRowCells cells => [cells.LabelColor, cells.Color],
        OverlayRowRuns runs => [runs.TitleColor, runs.LabelColor, runs.Color, runs.OutlierColor],
        _ => [],
    };

    private static string Written(OverlayRows rows) =>
        string.Join("\n\n", rows.Groups.Select(group => string.Join('\n', group.Select(row => string.Join(" | ", row.Parts.Select(part => part switch
        {
            OverlayRowText text => $"\"{text.Text}\"",
            OverlayRowReading reading => $"{reading.Label ?? "-"} {reading.Number.Key} {reading.Number.Unit}".TrimEnd(),
            OverlayRowChart chart => $"{chart.Label} ~{chart.Series}".TrimStart(),
            OverlayRowCells cells => $"{cells.Label} #{cells.Keys.Count}",
            _ => part.GetType().Name,
        }))))));

    private static int CountOf(string design, string type)
    {
        return Count(JsonNode.Parse(design)!["root"]!);

        int Count(JsonNode widget) => ((string?)widget["type"] == type ? 1 : 0) + ((widget["children"] as JsonArray)?.Sum(child => Count(child!)) ?? 0);
    }

    private static string FindRepository()
    {
        var folder = AppContext.BaseDirectory;

        while (!File.Exists(Path.Combine(folder, "CapFrameX.sln")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("The repository.");
        }

        return folder;
    }
}
