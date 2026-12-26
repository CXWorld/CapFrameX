using System.Text;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Overlay.Rows;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Overlay.Rtss;

namespace CapFrameX.Service.Windows.Overlay.Tests.Rtss;

public sealed class RtssTextTests
{
    private static readonly OverlayRowColor White = new(255, 255, 255);
    private static readonly OverlayRowColor Green = new(0, 255, 0);

    private static readonly OverlayOptions Options = new();

    private static OverlayRowReading Reading(string? label, string key, string unit = "", string format = "%.0f") =>
        new(label, new OverlayRowNumber(key, unit, format), null, " / ", OverlaySources.IsText(key), White, Green, White, null);

    private static OverlayRows Rows(params OverlayRowPart[][] rows) => new([[.. rows.Select(parts => new OverlayRow(parts))]]);

    private static string Text(OverlayRows rows, string values = "{}", OverlayOptions? options = null, int height = 0, IReadOnlyList<float>? times = null) =>
        Encoding.Latin1.GetString(RtssText.Compose(rows, OverlayRowValues.Of(values), options ?? Options, height, times ?? []).Text);

    [Fact]
    public void A_row_has_its_name_in_a_column_and_its_numbers()
    {
        Assert.Equal(
            "<P0><M=30,30,-30,-30><L0><S=100>"
            + "<C=FFFFFF><A=4>GPU<A><C><C=00FF00><A=-3>97<A><C><C=FFFFFF><S=-50> %<S=100><C>  <C=FFFFFF>Clock<C> <C=00FF00><A=-4>2.75<A><C><C=FFFFFF><S=-50> GHz<S=100><C>\n"
            + "<C=00FF00>RTX 5080<C>"
            + "<S><C>",
            Text(
                Rows([Reading("GPU", "gpuLoad", "%"), Reading("Clock", "gpuClock", "GHz", "%.2f")], [Reading(null, "gpuNameShort")]),
                """{"gpuLoad":97.2,"gpuClock":2.752,"gpuNameShort":"RTX 5080"}"""));
    }

    [Fact]
    public void A_reading_that_is_not_there_is_a_dash_without_a_unit() =>
        Assert.Contains("<C=00FF00><A=-3>-<A><C><S>", Text(Rows([Reading("GPU", "gpuLoad", "%")])));

    // RTSS measures its columns from the edge of the layer without the margin: with a tab, no two of them stood below each other in the lower left corner.
    [Fact]
    public void The_numbers_of_all_rows_begin_behind_the_longest_name_and_no_tab_says_where()
    {
        var text = Text(new OverlayRows([
            [new OverlayRow([Reading("FPS", "fps")]), new OverlayRow([Reading("Frame time", "frametime", "ms", "%.1f"), Reading("Clock", "gpuClock")])],
            [new OverlayRow([new OverlayRowCells("Cores", ["a"], 0, 100, White, Green)])]]));

        Assert.Contains("<A=11>FPS<A><C><C=00FF00><A=-3>", text);
        Assert.Contains("<A=11>Frame time<A><C><C=00FF00><A=-4>", text);
        Assert.Contains("  <C=FFFFFF>Clock<C> ", text);
        Assert.Contains("<A=11>Cores<A><C><C=00FF00><OBJ=", text);
        Assert.DoesNotContain("\t", text);
    }

    // What RTSS itself or another program shows goes on below, and an empty line would lift the rows from the lower edge.
    [Fact]
    public void The_last_row_ends_without_a_line_break() => Assert.EndsWith("<C><S><C>", Text(Rows([Reading("a", "fps")], [Reading("b", "fps")])));

    // Measured with RTSS 7.3.5. The left and the upper margin move what is in the layer, so that one from the right or from below has to be negative; the other
    // two take the background along.
    [Theory]
    [InlineData(OverlayAnchor.TopLeft, "<P0><M=10,20,-10,-20><L0>")]
    [InlineData(OverlayAnchor.TopCenter, "<P1><M=0,20,0,-20><L0>")]
    [InlineData(OverlayAnchor.TopRight, "<P2><M=-10,20,10,-20><L0>")]
    [InlineData(OverlayAnchor.BottomLeft, "<P6><M=10,-20,-10,20><L0>")]
    [InlineData(OverlayAnchor.BottomRight, "<P8><M=-10,-20,10,20><L0>")]
    public void It_is_in_the_corner_of_the_user(OverlayAnchor anchor, string begin) =>
        Assert.StartsWith(begin + "<S=100>", Text(Rows([Reading("a", "fps")]), options: Options with { Anchor = anchor, MarginX = 10, MarginY = 20 }));

    [Fact]
    public void Size_and_margins_follow_the_settings_and_the_picture()
    {
        var options = Options with { ZoomPercent = 150, ScaleWithResolution = true, MarginX = 30, MarginY = 15 };

        Assert.StartsWith("<P0><M=60,30,-60,-30><L0><S=300>", Text(Rows([Reading("a", "fps", "FPS")]), """{"fps":1}""", options, 2160));
        Assert.Contains("<S=-150> FPS<S=300>", Text(Rows([Reading("a", "fps", "FPS")]), """{"fps":1}""", options, 2160));
        Assert.StartsWith("<P0><M=30,15,-30,-15><L0><S=150>", Text(Rows([Reading("a", "fps")]), options: options));
        Assert.StartsWith("<P0><M=30,15,-30,-15><L0><S=150>", Text(Rows([Reading("a", "fps")]), options: options with { ScaleWithResolution = false }, height: 2160));
    }

    [Fact]
    public void Nothing_a_design_or_a_game_says_is_a_tag()
    {
        var text = Text(
            Rows([new OverlayRowText("<C=000000>a\tb\n\u2013 \u201Cc\u201D\u2026", White), Reading("<P0>", "processName")]),
            """{"processName":"<S=9999><OBJ=00000000>game\u0008.exe"}""");

        Assert.Equal(["P0", "M", "L0", "S=100", "C=FFFFFF", "C", "C=FFFFFF", "C", "C=00FF00", "C", "S", "C"], text.Split('<')[1..].Select(tag => tag.Split('>')[0]).Select(tag => tag.StartsWith("M=") ? "M" : tag));
        Assert.Contains("C=000000a b - \"c\"...", text);
        Assert.Contains("S=9999OBJ=00000000game.exe", text);
    }

    [Fact]
    public void The_groups_have_a_little_room_between_them() =>
        Assert.Contains("<C>\n<S=50> <S=100>\n<C=", Text(new OverlayRows([[new OverlayRow([new OverlayRowText("a", White)])], [new OverlayRow([new OverlayRowText("b", White)])]])));

    [Fact]
    public void What_the_user_has_behind_the_texts_is_as_large_as_the_rows_with_a_little_room_around_them()
    {
        var rows = new OverlayRows([[new OverlayRow([new OverlayRowText("a", White)]), new OverlayRow([new OverlayRowText("b", White)])], [new OverlayRow([new OverlayRowText("c", White)])]]);
        var text = Encoding.Latin1.GetString(RtssText.Compose(rows, OverlayRowValues.Empty, Options with { ZoomPercent = 200 }, 0, [], "80102030").Text);

        Assert.Equal(
            "<P0><M=30,30,-30,-30><L0><C=80102030><B=0,0>\b<C><S=50> \n<S=200>"
            + "<S=100> <S=200><C=FFFFFF>a<C><S=100> <S=200>\n"
            + "<S=100> <S=200><C=FFFFFF>b<C><S=100> <S=200>\n<S=100> <S=200>\n"
            + "<S=100> <S=200><C=FFFFFF>c<C><S=100> <S=200>\n"
            + "<S=50> <S><C>",
            text);
    }

    [Fact]
    public void Every_line_of_the_run_history_has_that_room()
    {
        var rows = Rows([new OverlayRowRuns("runHistoryTable", "Runs", Green, White, White, new(255, 0, 0))]);
        var text = Encoding.Latin1.GetString(RtssText.Compose(
            rows, OverlayRowValues.Of("""{"runHistoryTable":"RH1\t1\t5\t1\t0\nC\tAvg\nR\t142.1\t-\t0\nA\t142.1\nT\tResult\tOff"}"""), Options, 0, [], "80000000").Text);

        Assert.All(text.Split('\n')[1..^1], line => Assert.True(line.StartsWith("<S=100><S=50> <S=100>") || line.StartsWith("<S=50> <S=100>"), line));
        Assert.All(text.Split('\n')[1..^1], line => Assert.EndsWith("<C><S=50> <S=100>", line));
    }

    [Fact]
    public void Charts_of_the_frames_are_rtss_own()
    {
        var picture = RtssText.Compose(
            Rows([new OverlayRowChart("Frame time", "frametimes", White, Green)], [new OverlayRowChart(null, "framespersecond", White, Green)], [new OverlayRowChart(null, "displaytimes", White, Green)]),
            OverlayRowValues.Empty, Options, 0, [8, 9.5f, float.NaN]);
        var text = Encoding.Latin1.GetString(picture.Text);

        Assert.Contains("<C=FFFFFF><A=11>Frame time<A><C><C=00FF00><OBJ=00000000><C>\n<C=00FF00><OBJ=00000024><C>\n<C=00FF00><OBJ=00000048><C><S>", text);
        Assert.Equal(new Graph(36, -32, -2, 4, 0, 50000, []), Read(picture.Objects, 0), Graphs);
        Assert.Equal(new Graph(36, -32, -2, 2, 0, 200, []), Read(picture.Objects, 36), Graphs);

        // When a frame reached the display only the service knows.
        Assert.Equal(new Graph(48, -32, -2, 0, 0, 50, [8, 9.5f, 0]), Read(picture.Objects, 72), Graphs);
    }

    [Fact]
    public void A_chart_without_its_frames_is_left_out() =>
        Assert.DoesNotContain("OBJ", Text(Rows([new OverlayRowChart(null, "displaytimes", White, Green)])));

    [Fact]
    public void Every_core_is_a_column()
    {
        var picture = RtssText.Compose(Rows([new OverlayRowCells("Cores", ["a", "b"], 0, 100, White, Green)]), OverlayRowValues.Of("""{"b":40}"""), Options, 0, []);

        Assert.Contains("<A=6>Cores<A><C><C=00FF00><OBJ=00000000><C><C=00FF00><OBJ=00000028><C><S>", Encoding.Latin1.GetString(picture.Text));
        Assert.Equal(new Graph(40, -1, -2, 8 | 16 | 32, 0, 100, [0]), Read(picture.Objects, 0), Graphs);
        Assert.Equal(new Graph(40, -1, -2, 8 | 16 | 32, 0, 100, [40]), Read(picture.Objects, 40), Graphs);
    }

    [Fact]
    public void The_run_history_is_a_table()
    {
        var text = Text(
            Rows([new OverlayRowRuns("runHistoryTable", "Runs", Green, White, White, new(255, 0, 0))]),
            """{"runHistoryTable":"RH1\t1\t5\t1\t0\nC\tAvg\tP1\nR\t142.1\t98.0\t-\t0\nR\t99.0\t50.0\t-30.33\t1\nA\t142.1\t98.0\nT\tResult\tOff"}""");

        Assert.Equal(
            "<C=00FF00>Runs<C>\n"
            + "<C=FFFFFF><A=3> <A><C><C=FFFFFF><A=-8>Avg<A><C><C=FFFFFF><A=-8>P1<A><C>\n"
            + "<C=FFFFFF><A=3>1<A><C><C=FFFFFF><A=-8>142.1<A><C><C=FFFFFF><A=-8>98.0<A><C>\n"
            + "<C=FFFFFF><A=3>2<A><C><C=FF0000><A=-8>99.0<A><C><C=FF0000><A=-8>50.0<A><C><C=FFFFFF> -30.33 % <C>\n"
            + "<C=00FF00><A=3>=<A><C><C=00FF00><A=-8>142.1<A><C><C=00FF00><A=-8>98.0<A><C>",
            text["<P0><M=30,30,-30,-30><L0><S=100>".Length..^"<S><C>".Length]);
    }

    // A first row that is a little longer each time, so that the text once ends wherever it can.
    [Fact]
    public void Too_many_rows_end_with_a_whole_one()
    {
        foreach (var (background, end) in new[] { (null, "<S=100><C><S><C>"), ("80000000", "<S=100><C><S=50> <S=100>\n<S=25> <S><C>") })
        {
            for (var letters = 1; letters <= 130; letters++)
            {
                var picture = RtssText.Compose(
                    Rows([[new OverlayRowText(new string('a', letters), White)], .. Enumerable.Repeat<OverlayRowPart[]>([Reading("a name", "fps", "FPS")], 400)]),
                    OverlayRowValues.Of("""{"fps":60}"""), Options, 0, [], background);

                Assert.InRange(picture.Text.Length, RtssMemory.TextBytes - 200, RtssMemory.TextBytes - 1);
                Assert.EndsWith(end, Encoding.Latin1.GetString(picture.Text));
            }
        }
    }

    public static TheoryData<string> Shipped =>
        [.. Directory.GetFiles(Path.Combine(FindRepository(), "CapFrameX.Service.Shared", "overlay-designs"), "*.json").Select(file => Path.GetFileNameWithoutExtension(file)!)];

    [Theory]
    [MemberData(nameof(Shipped))]
    public void Every_shipped_design_fits(string name)
    {
        var design = OverlayDesign.Parse(name, File.ReadAllText(Path.Combine(FindRepository(), "CapFrameX.Service.Shared", "overlay-designs", name + ".json")));
        var picture = RtssText.Compose(OverlayRows.Of(design.TemplateJson), OverlayRowValues.Empty, Options, 0, []);

        Assert.InRange(picture.Text.Length, 100, RtssMemory.TextBytes / 2);
        Assert.EndsWith("<C><S><C>", Encoding.Latin1.GetString(picture.Text));
    }

    private sealed record Graph(int Bytes, int Width, int Height, int Flags, float Minimum, float Maximum, float[] Data);

    private static readonly IEqualityComparer<Graph> Graphs = EqualityComparer<Graph>.Create(
        (a, b) => (a!.Bytes, a.Width, a.Height, a.Flags, a.Minimum, a.Maximum) == (b!.Bytes, b.Width, b.Height, b.Flags, b.Minimum, b.Maximum) && a.Data.SequenceEqual(b.Data),
        graph => graph.Bytes);

    private static Graph Read(byte[] objects, int at)
    {
        using var reader = new BinaryReader(new MemoryStream(objects, at, objects.Length - at));

        Assert.Equal(0x47523030u, reader.ReadUInt32());
        var (bytes, width, height, margin, flags) = (reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        Assert.Equal(1, margin);
        var (minimum, maximum, count) = (reader.ReadSingle(), reader.ReadSingle(), reader.ReadInt32());
        Assert.Equal(bytes, 36 + (4 * count));

        return new Graph(bytes, width, height, flags, minimum, maximum, [.. Enumerable.Range(0, count).Select(_ => reader.ReadSingle())]);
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
