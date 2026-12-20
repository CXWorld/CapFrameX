using System.Text.Json;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.Shared.Tests.Overlay;

// Charts and run histories, and what belongs to the design as a whole.
public sealed partial class OverlayEditorTests
{
    [WithEditorFact]
    public async Task A_chart_shows_several_lines_and_the_threshold_of_a_stutter()
    {
        var session = await WithAsync("chart");
        var chart = Last(session);
        Assert.Empty(chart.Chart!.Lines);
        Assert.Equal((true, true), (chart.Chart.CanAddLine, chart.Chart.CanAddThreshold));
        Assert.Contains("key", chart.Editable);
        Assert.Contains(chart.Colors, color => color.Field == "color");

        // The first line is the chart's own, with its colour; a threshold follows it.
        session = await EditAsync(session, Update("3", "color", "#22CC88"), new(OverlayEditOperations.AddChartLine, "3", Values: Values(("kind", "stutter"))));
        chart = Last(session);
        Assert.Equal(
            [("frametimes", "value", null, "Frametime", "#22CC88"), ("frametimes", "stutter", 2.5, "Stutter ×2.5", "#E5534BFF")],
            chart.Chart!.Lines.Select(line => (line.Series, line.Kind, line.Factor, line.Label, line.Color!)));

        // Its series is now that of its first line, and so are the colours.
        Assert.DoesNotContain("key", chart.Editable);
        Assert.DoesNotContain(chart.Colors, color => color.Field == "color");
        Assert.False(chart.Fields.TryGetProperty("chartLines", out _));

        // Another line takes a series of the same unit the chart does not show yet, and is drawn in the accent.
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.AddChartLine, "3"));
        Assert.Equal(("displaytimes", null, "#0271F9FF"), (Last(session).Chart!.Lines[2].Series, Last(session).Chart!.Lines[2].Color, Last(session).Chart!.Lines[2].Effective));

        // A name nobody wrote follows the line, another one stays.
        session = await EditAsync(session, Line(1, ("factor", 4)), Line(2, ("label", "Screen")));
        session = await EditAsync(session, Line(0, ("series", "displaytimes")), Line(2, ("series", "frametimes")));
        Assert.Equal(["Display time", "Stutter ×4.0", "Screen"], Last(session).Chart!.Lines.Select(line => line.Label));
        Assert.Equal("displaytimes", Last(session).Fields.GetProperty("key").GetString());
        session = await EditAsync(session, Line(2, ("label", "")));
        Assert.Equal("Frametime", Last(session).Chart!.Lines[2].Label);

        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.AddChartLine, "3"));
        Assert.Equal((false, false), (Last(session).Chart!.CanAddLine, Last(session).Chart!.CanAddThreshold));
        Assert.Equal("A chart has 4 lines at most.", await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.AddChartLine, "3")));
        Assert.Equal("The chart has no such line.", await RefusedAsync(session, Line(4, ("factor", 2))));

        // Saved as 1.x saves them, and drawn by the renderer's own fields.
        var id = session.ProfileId;
        session = (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Value!;
        var widget = _profiles.Get(id).Profile!.Design.GetProperty("root").GetProperty("children")[3].GetProperty("children")[0];
        Assert.Equal(["displaytimes", "frametimes", "frametimes", "frametimes"], widget.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("series").GetString()!));

        // With one line left it has it in its own fields again.
        session = await EditAsync(session, Remove(3), Remove(1), Remove(0));
        Assert.Empty(Last(session).Chart!.Lines);
        Assert.Equal("frametimes", Last(session).Fields.GetProperty("key").GetString());

        static OverlayEditOperation Remove(int index) => new(OverlayEditOperations.RemoveChartLine, "3", Index: index);
    }

    [WithEditorFact]
    public async Task The_lines_of_a_chart_share_one_axis()
    {
        var session = await WithAsync("chart");
        session = await EditAsync(session, Update("3", "key", "framerates"));
        Assert.Equal("FPS", Last(session).Fields.GetProperty("unit").GetString());

        // A frame rate has no threshold.
        Assert.False(Last(session).Chart!.CanAddThreshold);
        Assert.Equal(
            "A stutter threshold needs frametimes or display times.",
            await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.AddChartLine, "3", Values: Values(("kind", "stutter")))));

        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.AddChartLine, "3"));
        var lines = Last(session).Chart!.Lines;
        Assert.Equal(["framerates", "framespersecond"], lines.Select(line => line.Series));
        Assert.All(lines, line => Assert.Equal((2, 1), (line.SeriesChoices.Count, line.KindChoices.Count)));
        Assert.Equal(
            "The lines of a chart share one axis: all in milliseconds or all in FPS.",
            await RefusedAsync(session, Line(1, ("series", "frametimes"))));

        // The counted frame rate has a name of its own as well, which 1.x leaves where it was.
        session = await EditAsync(session, Line(0, ("series", "framespersecond")), Line(1, ("series", "framerates")));
        Assert.Equal(["FPS (counted)", "FPS"], Last(session).Chart!.Lines.Select(line => line.Label));

        // What the choices leave out is refused.
        var threshold = await EditAsync(await WithAsync("chart"), new OverlayEditOperation(OverlayEditOperations.AddChartLine, "3", Values: Values(("kind", "stutter"))));
        lines = Last(threshold).Chart!.Lines;
        Assert.Equal(["value"], lines[0].KindChoices);
        Assert.Equal(["value", "stutter"], lines[1].KindChoices);
        Assert.Equal("A chart with lines needs a value line; the first one sets the chart's series.", await RefusedAsync(threshold, Line(0, ("kind", "stutter"))));
        Assert.Equal("Stutter factor must be between 1 and 10.", await RefusedAsync(threshold, Line(1, ("factor", 11))));
        Assert.Contains("between 0.5 and 8", await RefusedAsync(threshold, Update("3", "chartLineWidth", 9)));
        Assert.Equal("This tile is no chart.", await RefusedAsync(threshold, new OverlayEditOperation(OverlayEditOperations.AddChartLine, "0")));
    }

    [WithEditorFact]
    public async Task The_tiles_below_a_run_history_follow_its_rows()
    {
        var session = await WithAsync("runHistory");
        var history = Last(session);
        Assert.Subset(history.Editable.ToHashSet(), new HashSet<string> { "runs", "showResult", "showDeviation", "valueSize" });
        Assert.True(history.FixedHeight);

        session = await EditAsync(session, Place("2", 0, history.Frame.Y + history.Frame.Height + 8, 408, 120));
        var (height, below) = (history.Frame.Height, session.Tiles[2].Frame.Y);

        session = await EditAsync(session, Update("3", "runs", 8));
        var grown = Last(session).Frame.Height - height;
        Assert.True(grown > 60, $"It grew by {grown}.");
        Assert.Equal(below + grown, session.Tiles[2].Frame.Y);
        Assert.True(session.Document.CanvasHeight >= session.Tiles[2].Frame.Y + 120);

        session = await EditAsync(session, Update("3", "runs", 3));
        Assert.Equal((height, below), (Last(session).Frame.Height, session.Tiles[2].Frame.Y));

        // Without the result it is a row and a gap lower; the column of the deviation takes no height.
        session = await EditAsync(session, Update("3", "showResult", false), Update("3", "showDeviation", false));
        Assert.True(Last(session).Frame.Height < height);
        Assert.Equal(Last(session).Frame.Height - height, session.Tiles[2].Frame.Y - below);
        Assert.False(Last(session).Fields.GetProperty("showDeviation").GetBoolean());

        Assert.Equal("Reserved runs must be between 1 and 20.", await RefusedAsync(session, Update("3", "runs", 21)));
        Assert.Equal("The field 'runs' of this tile cannot be changed here.", await RefusedAsync(session, Update("0", "runs", 2)));
    }

    [WithEditorFact]
    public async Task A_design_has_a_size_a_scale_and_spacings()
    {
        var session = await OpenAsync(Canvas());
        Assert.Equal((424, 424, 240, 1, 8, 12, 6, 2), (session.Document.Width, session.Document.OwnWidth, session.Document.CanvasHeight, session.Document.Scale, session.Document.Gap, session.Document.Padding, session.Document.Radius, session.Document.Columns));

        session = await EditAsync(session, Set(("width", 600), ("canvasHeight", 400), ("scale", 1.25), ("gap", 12), ("radius", 0), ("padding", 10)));
        Assert.Equal((600, 400, 1.25, 12, 10, 0), (session.Document.Width, session.Document.CanvasHeight, session.Document.Scale, session.Document.Gap, session.Document.Padding, session.Document.Radius));

        // 1.x names the limits of a tile nobody touched.
        Assert.Equal("The tiles reach 408 to the right. The design cannot end before them.", await RefusedAsync(session, Set(("width", 400))));
        Assert.Equal("The tiles reach 216 to the bottom. The design cannot end before them.", await RefusedAsync(session, Set(("canvasHeight", 200))));
        Assert.Equal("Width must be between 220 and 1600.", await RefusedAsync(session, Set(("width", 1700))));
        Assert.Equal("Scale must be between 0.5 and 2.", await RefusedAsync(session, Set(("scale", 3))));
        Assert.Equal("The field 'columns' of a design cannot be changed here.", await RefusedAsync(session, Set(("columns", 3))));

        // As large as its tiles need it, with two cells of the grid below them, and no second time.
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.FitCanvas));
        Assert.Equal((408, 232), (session.Document.Width, session.Document.CanvasHeight));
        var fitted = session.Revision;
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.FitCanvas));
        Assert.Equal(fitted, session.Revision);

        session = (await Editor.StepAsync(session.Id, session.Revision, forward: false)).Value!;
        Assert.Equal((600, 400), (session.Document.Width, session.Document.CanvasHeight));
    }

    [WithEditorFact]
    public async Task A_design_spans_the_screen_and_asks_to_be_moved()
    {
        var session = await OpenAsync(Canvas());
        Assert.Equal((false, "anchor", false, 180, 6), (session.Document.FullWidth, session.Document.Edge, session.Document.PixelShiftEnabled, session.Document.PixelShiftInterval, session.Document.PixelShiftRadius));

        session = await EditAsync(session, Set(("fullWidth", true), ("edge", "bottom")));
        session = await EditAsync(session, Set(("pixelShiftEnabled", true), ("pixelShiftInterval", 60), ("pixelShiftRadius", 4)));
        Assert.Equal("The edge must be the top, the bottom or the overlay placement.", await RefusedAsync(session, Set(("edge", "left"))));
        Assert.Equal("Range (pixels) must be between 1 and 32.", await RefusedAsync(session, Set(("pixelShiftRadius", 33))));

        await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision));
        var saved = _profiles.Get(session.ProfileId).Profile!.Design;
        Assert.Equal((true, "bottom"), (saved.GetProperty("fullWidth").GetBoolean(), saved.GetProperty("edge").GetString()));
        Assert.Equal((60, 4), (saved.GetProperty("pixelShift").GetProperty("intervalSeconds").GetInt32(), saved.GetProperty("pixelShift").GetProperty("radius").GetInt32()));
    }

    [WithEditorFact]
    public async Task A_flow_design_has_columns_and_its_tiles_the_room_of_some()
    {
        var session = await OpenAsync(Design(canvas: false, $"{Tile(null, null, null, null, "one")}, {Tile(null, null, null, null, "two")}"));
        Assert.Equal(("grid", 508, 2), (session.Document.Layout, session.Document.OwnWidth, session.Document.Columns));
        Assert.Contains("columnSpan", session.Tiles[0].Editable);
        Assert.DoesNotContain("height", session.Tiles[0].Editable);

        session = await EditAsync(session, Set(("columns", 3)), Update("0", "columnSpan", 3), Update("1", "kind", "chart"));
        Assert.Contains("height", session.Tiles[1].Editable);
        session = await EditAsync(session, Update("1", "height", 120), Set(("width", 640)));
        Assert.Equal((3, 120, 640), (session.Tiles[0].Fields.GetProperty("columnSpan").GetInt32(), session.Tiles[1].Fields.GetProperty("height").GetDouble(), session.Document.OwnWidth));
        Assert.Equal("Tile column span must be between 1 and 3.", await RefusedAsync(session, Update("1", "columnSpan", 4)));

        // Fewer columns take the wider tiles along.
        session = await EditAsync(session, Set(("columns", 2)));
        Assert.Equal(2, session.Tiles[0].Fields.GetProperty("columnSpan").GetInt32());

        const string Arranged = "The design arranges its tiles itself and is as high as they need it.";
        Assert.Equal(Arranged, await RefusedAsync(session, Set(("canvasHeight", 300))));
        Assert.Equal(Arranged, await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.FitCanvas)));

        // With a place of its own a tile has no columns any more.
        _renderer.AsColumns = true;
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.EnableCanvas));
        Assert.Equal("canvas", session.Document.Layout);
        Assert.DoesNotContain("columnSpan", session.Tiles[0].Editable);
    }

    [Fact]
    public void The_fonts_of_the_platform_come_by_name_with_those_both_systems_draw_alike()
    {
        var fonts = new OverlayFonts(new Installed("Segoe UI", "Arial", "Zilla", "arial", "Bahnschrift")).Get().Fonts;

        Assert.Equal([("Arial", false), ("Bahnschrift", true), ("Segoe UI", true), ("Zilla", false)], fonts.Select(font => (font.Name, font.Everywhere)));
        Assert.All(new OverlayFonts(null).Get().Fonts, font => Assert.True(font.Everywhere));
    }

    /// <summary>The design of <see cref="Canvas"/> with a new tile on top of it, at 3.</summary>
    private async Task<OverlayEditorDto> WithAsync(string kind)
    {
        var session = await OpenAsync(Canvas());

        return await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.AddTile, string.Empty, Tile: new OverlayNewTileDto(kind)));
    }

    private static OverlayEditorTileDto Last(OverlayEditorDto session) => session.Tiles[^1];

    private static OverlayEditOperation Line(int index, params (string Name, object? Value)[] values) =>
        new(OverlayEditOperations.UpdateChartLine, "3", Index: index, Values: Values(values));

    private static OverlayEditOperation Set(params (string Name, object? Value)[] values) => new(OverlayEditOperations.SetDocument, Values: Values(values));

    private static Dictionary<string, JsonElement> Values(params (string Name, object? Value)[] values) =>
        values.ToDictionary(value => value.Name, value => JsonSerializer.SerializeToElement(value.Value));

    private sealed class Installed(params string[] names) : Core.Platform.IOverlayFonts
    {
        public IReadOnlyList<string> GetNames() => names;
    }
}
