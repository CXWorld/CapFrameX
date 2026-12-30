using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.Service.Shared.Tests.Capture;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>A test that needs the editor, which a build without CapFrameX.OSD has not.</summary>
public sealed class WithEditorFactAttribute : FactAttribute
{
    public WithEditorFactAttribute() => Skip = OverlayEditorExtensions.IsBuiltIn ? null : "This build has no overlay editor (CfxOsdSourceDir).";
}

/// <summary>
/// Editing sessions, through the port the API uses: what an edit does to a design, what it leaves alone when it is
/// refused, and what several windows make of it. The rules themselves are 1.x's, whose own tests cover them.
/// </summary>
public sealed partial class OverlayEditorTests : IDisposable
{
    private static readonly OverlayPresets Presets = new(Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName));

    private readonly TemporaryFolder _folder = new();
    private readonly RecordingEvents _events = new();
    private readonly MeasuringRenderer _renderer = new();
    private readonly OverlayProfiles _profiles;
    private readonly ServiceProvider _services;

    public OverlayEditorTests()
    {
        _profiles = new OverlayProfiles(_folder, Presets, _events);
        _services = new ServiceCollection()
            .AddSingleton(Presets)
            .AddSingleton(_profiles)
            .AddSingleton<IBridgeEventPublisher>(_events)
            .AddSingleton<IOverlayPreviewRenderer>(_renderer)
            .AddSingleton(new OverlaySources(_ => Task.FromResult(OverlaySourcesTests.Sensors), () => FrameMetrics.None))
            .AddCapFrameXOverlayEditor()
            .BuildServiceProvider();
    }

    private IOverlayEditor Editor => _services.GetRequiredService<IOverlayEditor>();

    public void Dispose()
    {
        _services.Dispose();
        _folder.Dispose();
    }

    /// <summary>Two tiles of 200 x 80 side by side, a gap apart, and a container of two below them.</summary>
    private static string Canvas(string tiles = "") => Design(canvas: true, $$"""
        {{Tile(0, 0, 200, 80, "left")}}, {{Tile(208, 0, 200, 80, "right")}},
        {{Container(0, 96, 408, 120, Tile(0, 0, 100, 40, "inner", nested: true) + "," + Tile(120, 0, 100, 40, "second", nested: true))}}{{tiles}}
        """);

    private string Copy(string presetId) => _profiles.Create(new CreateOverlayProfileRequest("Mine " + presetId, CopyOf: presetId)).Profile!.Id;

    private string Save(string design)
    {
        using var document = JsonDocument.Parse(design);
        var created = _profiles.Create(new CreateOverlayProfileRequest($"Mine {_profiles.All.Count}", Design: document.RootElement));
        Assert.True(created.IsSuccess, created.Error);

        return created.Profile!.Id;
    }

    private async Task<OverlayEditorDto> OpenAsync(string design)
    {
        var opened = await Editor.OpenAsync(Save(design));
        Assert.True(opened.Status == OverlayEditorStatus.Ok, opened.Error);

        return opened.Value!;
    }

    private async Task<OverlayEditorDto> EditAsync(OverlayEditorDto session, params OverlayEditOperation[] operations)
    {
        var edited = await Editor.EditAsync(session.Id, new OverlayEditRequest(session.Revision, operations));
        Assert.True(edited.Status == OverlayEditorStatus.Ok, edited.Error);

        return edited.Value!;
    }

    private async Task<string> RefusedAsync(OverlayEditorDto session, params OverlayEditOperation[] operations)
    {
        var before = JsonSerializer.Serialize((await Editor.GetAsync(session.Id)).Value);
        var edited = await Editor.EditAsync(session.Id, new OverlayEditRequest(session.Revision, operations));

        Assert.Equal(OverlayEditorStatus.Refused, edited.Status);
        Assert.Equal(before, JsonSerializer.Serialize((await Editor.GetAsync(session.Id)).Value));

        return edited.Error!;
    }

    private static OverlayEditOperation Place(string path, double x, double y, double width, double height, bool copy = false) =>
        new(OverlayEditOperations.PlaceTile, path, Frame: new OverlayFrameDto(x, y, width, height), Copy: copy);

    private static OverlayEditOperation Update(string path, string name, object? value) =>
        new(OverlayEditOperations.UpdateTile, path, Values: new Dictionary<string, JsonElement> { [name] = JsonSerializer.SerializeToElement(value) });

    [WithEditorFact]
    public async Task Every_shipped_design_opens_and_is_saved_as_it_was()
    {
        foreach (var preset in Presets.All)
        {
            var id = Copy(preset.Id);
            var before = _profiles.Get(id).Profile!;
            var opened = await Editor.OpenAsync(id);

            Assert.True(opened.Status == OverlayEditorStatus.Ok, $"{preset.Id}: {opened.Error}");

            var session = opened.Value!;
            Assert.Equal((false, false, false), (session.Dirty, session.CanUndo, session.CanRedo));
            Assert.Equal(before.Design.GetProperty("root").GetProperty("children").GetArrayLength(), session.Tiles.Count);

            var saved = await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision));
            Assert.True(saved.Status == OverlayEditorStatus.Ok, $"{preset.Id}: {saved.Error}");
            Assert.True(
                JsonNode.DeepEquals(JsonNode.Parse(before.Design.GetRawText()), JsonNode.Parse(_profiles.Get(id).Profile!.Design.GetRawText())),
                $"{preset.Id} was saved as another design.");

            await Editor.CloseAsync(session.Id);
        }
    }

    [WithEditorFact]
    public async Task A_tile_is_placed_taken_back_and_brought_back()
    {
        var session = await OpenAsync(Canvas());
        Assert.Equal([new(0, 0, 200, 80), new(208, 0, 200, 80), new(0, 96, 408, 120)], session.Tiles.Select(tile => tile.Frame));

        // The container's own padding is 12: its tiles lie that much further in.
        Assert.Equal(new OverlayFrameDto(132, 108, 100, 40), session.Tiles[2].Children[1].Bounds);

        var placed = await EditAsync(session, Place("1", 208, 232, 160, 48));
        Assert.Equal(new OverlayFrameDto(208, 232, 160, 48), placed.Tiles[1].Frame);
        Assert.Equal((true, true, false, session.Revision + 1), (placed.Dirty, placed.CanUndo, placed.CanRedo, placed.Revision));
        Assert.Equal(["1"], placed.Selection);

        var undone = (await Editor.StepAsync(session.Id, placed.Revision, forward: false)).Value!;
        Assert.Equal(session.Tiles[1].Frame, undone.Tiles[1].Frame);
        Assert.Equal((false, false, true), (undone.Dirty, undone.CanUndo, undone.CanRedo));

        var again = (await Editor.StepAsync(session.Id, undone.Revision, forward: true)).Value!;
        Assert.Equal(placed.Tiles[1].Frame, again.Tiles[1].Frame);

        // A new edit leaves nothing to bring back, and asking for it all the same does nothing.
        undone = (await Editor.StepAsync(session.Id, again.Revision, forward: false)).Value!;
        var other = await EditAsync(undone, Update("0", "label", "Other"));
        Assert.False(other.CanRedo);
        Assert.Equal(other.Revision, (await Editor.StepAsync(session.Id, other.Revision, forward: true)).Value!.Revision);
    }

    [WithEditorFact]
    public async Task A_refused_edit_leaves_the_design_as_it_was_and_says_why()
    {
        var session = await OpenAsync(Canvas());

        // The first operation is fine, the second is not: neither is done.
        var reason = await RefusedAsync(session, Place("0", 8, 8, 200, 80), Update("1", "x", 4000));
        Assert.Contains("X", reason, StringComparison.Ordinal);

        Assert.Contains("no tile", await RefusedAsync(session, Place("7", 0, 0, 100, 40)), StringComparison.Ordinal);
        Assert.Contains("path", await RefusedAsync(session, Place("one", 0, 0, 100, 40)), StringComparison.Ordinal);
        Assert.Contains("frame", await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.PlaceTile, "0")), StringComparison.Ordinal);
        Assert.Contains("needs a number", await RefusedAsync(session, Update("0", "x", "left")), StringComparison.Ordinal);
        Assert.Contains("cannot be changed", await RefusedAsync(session, Update("0", "dataUri", "x")), StringComparison.Ordinal);
        Assert.Contains("cannot be changed", await RefusedAsync(session, Update("0", "sweepAngle", 90)), StringComparison.Ordinal);
        Assert.Contains("whole number", await RefusedAsync(session, Update("0", "digits", 1.5)), StringComparison.Ordinal);
        Assert.Contains("needs a value", await RefusedAsync(session, Update("0", "digits", null)), StringComparison.Ordinal);
        Assert.NotEmpty(await RefusedAsync(session, Update("0", "valueSize", 900)));
        Assert.NotEmpty(await RefusedAsync(session, Update("0", "align", "middle")));
        Assert.NotEmpty(await RefusedAsync(session, Update("0", "valueColor", "blue")));
        Assert.Contains("does not know", await RefusedAsync(session, new OverlayEditOperation("paint")), StringComparison.Ordinal);
        Assert.Contains("one level", await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.RemoveTile, Paths: ["0", "2/0"])), StringComparison.Ordinal);

        // A design the renderer does not draw is not taken either.
        _renderer.Refuses = "The picture is broken.";
        Assert.Equal("The picture is broken.", await RefusedAsync(session, Place("0", 8, 8, 200, 80)));
        _renderer.Refuses = null;
        Assert.True((await EditAsync(session, Place("0", 8, 8, 200, 80))).Dirty);
    }

    [WithEditorFact]
    public async Task A_refusal_names_the_limit_and_not_the_tolerance_of_the_check()
    {
        var session = await OpenAsync(Canvas());

        Assert.Equal("Tile X must be between 0 and 224.", await RefusedAsync(session, Update("0", "x", 900)));
        Assert.Equal("Tile Y can only be 0 here.", EditingSession.Readable("Tile Y must be between 0 and 1E-07."));
        Assert.Equal("There is no room for that: Tile height has to be 8 at least.", EditingSession.Readable("Tile height must be between 8 and 1E-07."));
        Assert.Equal("Border width must be between 0 and 21.33.", EditingSession.Readable("Border width must be between 0 and 21.333333333333332."));

        // What somebody wrote or a sensor is called stays.
        Assert.Equal("Nothing on this PC reads 'P0.1 of A1E-07'.", EditingSession.Readable("Nothing on this PC reads 'P0.1 of A1E-07'."));
    }

    [WithEditorFact]
    public async Task An_arrow_key_held_down_is_one_step_and_several_tiles_move_as_one()
    {
        var session = await OpenAsync(Canvas());
        var nudge = new OverlayEditOperation(OverlayEditOperations.Nudge, Paths: ["0", "1"], X: 1);
        var now = session;

        for (var press = 0; press < 5; press++)
        {
            now = (await Editor.EditAsync(session.Id, new OverlayEditRequest(now.Revision, [nudge], Continues: press > 0))).Value!;
        }

        Assert.Equal([5, 213], now.Tiles.Take(2).Select(tile => tile.Frame.X));
        Assert.Equal(["0", "1"], now.Selection);

        // The right one reaches the edge after 11 more, so neither goes further.
        now = await EditAsync(now, nudge with { X = 40, Y = -10 });
        Assert.Equal([16, 224], now.Tiles.Take(2).Select(tile => tile.Frame.X));
        Assert.Equal([0, 0], now.Tiles.Take(2).Select(tile => tile.Frame.Y));

        now = (await Editor.StepAsync(session.Id, now.Revision, forward: false)).Value!;
        now = (await Editor.StepAsync(session.Id, now.Revision, forward: false)).Value!;
        Assert.Equal([0, 208], now.Tiles.Take(2).Select(tile => tile.Frame.X));
        Assert.False(now.CanUndo);

        // Within a container as well.
        now = await EditAsync(now, new OverlayEditOperation(OverlayEditOperations.Nudge, Paths: ["2/1"], Y: 8));
        Assert.Equal(new OverlayFrameDto(120, 8, 100, 40), now.Tiles[2].Children[1].Frame);
        Assert.Equal(["2/1"], now.Selection);
    }

    [WithEditorFact]
    public async Task The_design_grows_with_a_tile_moved_past_its_edge()
    {
        var session = await OpenAsync(Canvas());
        Assert.Equal((424, 240), (session.Document.Width, session.Document.CanvasHeight));

        var landing = (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("1", OverlayGestures.Move, new(437, 243, 200, 80), Free: true))).Value!;
        Assert.Equal(new OverlayFrameDto(440, 240, 200, 80), landing.Frame);

        var grown = await EditAsync(session, Place("1", landing.Frame.X, landing.Frame.Y, 200, 80));
        Assert.Equal((640, 320), (grown.Document.Width, grown.Document.CanvasHeight));
        Assert.Equal(landing.Frame, grown.Tiles[1].Frame);

        // Not further than a design may be.
        landing = (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("1", OverlayGestures.Move, new(5000, 9000, 200, 80), Free: true))).Value!;
        Assert.Equal((1600, 4096), (landing.Frame.X + 200, landing.Frame.Y + 80));
    }

    [WithEditorFact]
    public async Task Other_tiles_catch_a_moved_one_before_the_grid_does()
    {
        var session = await OpenAsync(Canvas());
        Task<OverlaySnapDto> Land(string path, string gesture, OverlayFrameDto frame, bool free = false, bool copy = false) =>
            Editor.SnapAsync(session.Id, new OverlaySnapRequest(path, gesture, frame, 6, free, copy)).ContinueWith(answer => answer.Result.Value!);

        // Two units off the left tile's edge below it: caught, with a line that says so.
        var landing = await Land("1", OverlayGestures.Move, new(2.4, 221, 200, 80));
        Assert.Equal(0, landing.Frame.X);
        Assert.Contains(landing.Guides, guide => !guide.Distance && guide.X1 == 0 && guide.X2 == 0);

        // Alt: the grid of 8 alone, and no lines.
        landing = await Land("1", OverlayGestures.Move, new(21, 221, 200, 80), free: true);
        Assert.Equal((24, 224), (landing.Frame.X, landing.Frame.Y));
        Assert.Empty(landing.Guides);

        // An axis the pointer did not move on keeps its place.
        Assert.Equal(0, (await Land("1", OverlayGestures.Move, new(100, 0, 200, 80), free: true)).Frame.Y);

        // A copy is caught by its original.
        Assert.Equal(208, (await Land("1", OverlayGestures.Move, new(210, 130, 200, 80), copy: true)).Frame.X);

        // The width of the other tile, the design's edge, and no tile narrower than 64 and its padding.
        Assert.Equal(200, (await Land("0", OverlayGestures.Width, new(0, 0, 197, 80))).Frame.Width);
        Assert.Equal(88, (await Land("0", OverlayGestures.Width, new(0, 0, 10, 80))).Frame.Width);
        Assert.Equal(88, (await Land("0", OverlayGestures.Height, new(0, 0, 200, 91))).Frame.Height);

        // Asking changed nothing.
        Assert.Equal(session.Revision, (await Editor.GetAsync(session.Id)).Value!.Revision);
        Assert.Equal(OverlayEditorStatus.Refused, (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("0", "twist", new(0, 0, 1, 1)))).Status);
    }

    [WithEditorFact]
    public async Task A_container_keeps_its_proportions_and_takes_its_tiles_along()
    {
        var session = await OpenAsync(Canvas());

        // 408 x 120 with a padding of 12: 384 x 96 inside. Half of that and the padding.
        var landing = (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("2", OverlayGestures.Width, new(0, 96, 216, 120), Free: true))).Value!;
        Assert.Equal(new OverlayFrameDto(0, 96, 216, 72), landing.Frame);

        var resized = await EditAsync(session, Place("2", 0, 96, 216, 72));
        Assert.Equal(new OverlayFrameDto(60, 0, 50, 20), resized.Tiles[2].Children[1].Frame);

        // A typed width takes the height along, as in 1.x's inspector.
        resized = await EditAsync(resized, Update("2", "frameWidth", 408));
        Assert.Equal(new OverlayFrameDto(0, 96, 408, 120), resized.Tiles[2].Frame);
    }

    [WithEditorFact]
    public async Task Tiles_are_copied_ordered_and_removed()
    {
        var session = await OpenAsync(Canvas());

        var copied = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.DuplicateTile, "0"));
        Assert.Equal(["left", "left", "right", "box"], Labels(copied));
        Assert.Equal(["1"], copied.Selection);
        Assert.DoesNotContain(copied.Tiles[1].Frame, session.Tiles.Select(tile => tile.Frame));

        copied = await EditAsync(copied, Place("0", 8, 240, 200, 80, copy: true));
        Assert.Equal(["left", "left", "right", "box", "left"], Labels(copied));
        Assert.Equal(new OverlayFrameDto(8, 240, 200, 80), copied.Tiles[4].Frame);

        var ordered = await EditAsync(copied, new OverlayEditOperation(OverlayEditOperations.MoveTile, "2", Index: 0));
        Assert.Equal(["right", "left", "left", "box", "left"], Labels(ordered));
        Assert.Equal(["0"], ordered.Selection);

        var removed = await EditAsync(ordered, new OverlayEditOperation(OverlayEditOperations.RemoveTile, Paths: ["1", "2", "4"]));
        Assert.Equal(["right", "box"], Labels(removed));

        // The last ones stay: a design without tiles is none.
        Assert.NotEmpty(await RefusedAsync(removed, new OverlayEditOperation(OverlayEditOperations.RemoveTile, Paths: ["0", "1"])));
    }

    [WithEditorFact]
    public async Task A_locked_tile_can_only_be_unlocked()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), Update("0", "locked", true), Update("2", "locked", true));
        Assert.Equal([true, false, true], session.Tiles.Select(tile => tile.Locked));

        OverlayEditOperation[] edits =
        [
            Place("0", 8, 8, 200, 80), Update("0", "label", "x"), new(OverlayEditOperations.DuplicateTile, "0"), new(OverlayEditOperations.RemoveTile, "0"),
            new(OverlayEditOperations.MoveTile, "0", Index: 1), new(OverlayEditOperations.Nudge, "0", X: 1), Place("2/0", 8, 8, 100, 40),
        ];

        foreach (var edit in edits)
        {
            Assert.Contains("locked", await RefusedAsync(session, edit), StringComparison.Ordinal);
        }

        Assert.Equal(OverlayEditorStatus.Refused, (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("0", OverlayGestures.Move, new(1, 1, 200, 80)))).Status);
        Assert.Contains("locked container", await RefusedAsync(session, Update("2/0", "locked", true)), StringComparison.Ordinal);
        Assert.Equal(8, (await EditAsync(session, Update("0", "locked", false), Place("0", 8, 8, 200, 80))).Tiles[0].Frame.X);
    }

    [WithEditorFact]
    public async Task A_flow_design_becomes_a_canvas_where_the_renderer_had_its_tiles()
    {
        _renderer.Tiles = [new(0, 0, 250, 60), new(258, 0, 250, 60), new(0, 68, 508, 90)];
        var session = await OpenAsync(Design(canvas: false, $"{Tile(null, null, null, null, "a")}, {Tile(null, null, null, null, "b")}, {Tile(null, null, null, null, "c", span: 2)}"));

        Assert.Equal((OverlayEditorLayouts.Grid, 508d), (session.Document.Layout, session.Tiles[2].Bounds.Width));
        Assert.Contains("itself", await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.Nudge, "0", X: 1)), StringComparison.Ordinal);

        var landing = (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("1", OverlayGestures.Move, new(258, 190, 250, 60), Free: true))).Value!;
        Assert.Equal(new OverlayFrameDto(258, 192, 250, 60), landing.Frame);

        var placed = await EditAsync(session, Place("1", 258, 192, 250, 60));
        Assert.Equal(OverlayEditorLayouts.Canvas, placed.Document.Layout);
        Assert.Equal([new(0, 0, 250, 60), new(258, 192, 250, 60), new(0, 68, 508, 90)], placed.Tiles.Select(tile => tile.Frame));

        // One step: taken back, it arranges its tiles itself again.
        Assert.Equal(OverlayEditorLayouts.Grid, (await Editor.StepAsync(session.Id, placed.Revision, forward: false)).Value!.Document.Layout);
    }

    private static OverlayEditOperation AddTo(string level, string kind, string? key = null, OverlayFrameDto? frame = null, string? picture = null) =>
        new(OverlayEditOperations.AddTile, level, Frame: frame, Tile: new OverlayNewTileDto(kind, key, picture));

    private static string[] EveryNewKind =>
    [
        "metric", "text", "chart", "bar", "gauge", "container", "icon", "image", "runHistory",
        "stutterCharts", "cfxBanner", "cfxLogo", "ryzen5Badge", "ryzen7Badge", "ryzen9Badge",
    ];

    [WithEditorFact]
    public async Task A_new_tile_goes_to_the_first_free_place()
    {
        var session = await OpenAsync(Canvas());
        var added = await EditAsync(session, AddTo("", "metric", "gpuTemp"));

        Assert.Equal(["3"], added.Selection);
        Assert.Equal(("gpuTemp", "GPU temperature", "°C"), (Field(added, "3", "key"), Field(added, "3", "label"), Field(added, "3", "unit")));
        Assert.DoesNotContain(added.Tiles.Take(3), tile => Overlap(tile.Frame, added.Tiles[3].Frame));

        // Without a reading it takes the first one there is, and a bar one that is a number, with a range to stay within.
        added = await EditAsync(added, AddTo("", "metric"), AddTo("", "bar"), AddTo("", "gauge", "gpuLoad"), AddTo("", "gauge", "vramUsed"));
        Assert.Equal(["fpsCurrent", "fpsCurrent", "gpuLoad", "vramUsed"], added.Tiles.Skip(4).Select((tile, index) => Field(added, $"{index + 4}", "key")));
        Assert.Equal(32, added.Tiles[7].Fields.GetProperty("maximum").GetDouble());

        // One step takes all four back.
        added = (await Editor.StepAsync(added.Id, added.Revision, forward: false)).Value!;
        Assert.Equal(4, added.Tiles.Count);

        static bool Overlap(OverlayFrameDto a, OverlayFrameDto b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
    }

    [WithEditorFact]
    public async Task Everything_the_palette_has_can_be_added_to_a_design_and_to_a_container()
    {
        foreach (var level in (string[])["", "2"])
        {
            foreach (var kind in EveryNewKind.Except(level.Length == 0 ? [] : ["runHistory"]))
            {
                var session = await EditAsync(await OpenAsync(Canvas()), AddTo(level, kind));
                var tiles = level.Length == 0 ? session.Tiles : session.Tiles[2].Children;

                Assert.Equal([$"{level}{(level.Length == 0 ? "" : "/")}{tiles.Count - 1}"], session.Selection);

                // It is saved, and opens again as it is.
                var saved = await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision));
                Assert.True(saved.Status == OverlayEditorStatus.Ok, $"{kind} in '{level}': {saved.Error}");
                await Editor.CloseAsync(session.Id);

                var opened = await Editor.OpenAsync(session.ProfileId);
                Assert.True(opened.Status == OverlayEditorStatus.Ok, $"{kind} in '{level}': {opened.Error}");
                await Editor.CloseAsync(opened.Value!.Id);
            }
        }

        var other = await OpenAsync(Canvas());
        Assert.Contains("'classicRows'", await RefusedAsync(other, AddTo("", "classicRows")), StringComparison.Ordinal);
        Assert.Equal("There is no room for it in this container, which is 384 × 96 inside.", await RefusedAsync(other, AddTo("2", "runHistory")));
        Assert.Equal("Only a container holds tiles.", await RefusedAsync(other, AddTo("0", "text")));
        Assert.Contains("'GPU fan'", await RefusedAsync(other, AddTo("", "metric", "gpuFan")), StringComparison.Ordinal);
        Assert.NotEmpty(await RefusedAsync(other, AddTo("", "gauge", "processName")));

        other = await EditAsync(other, Update("2", "locked", true));
        Assert.Equal("The container is locked.", await RefusedAsync(other, AddTo("2", "text")));
    }

    [WithEditorFact]
    public async Task A_new_tile_lands_where_its_outline_was()
    {
        var session = await OpenAsync(Canvas());
        var tile = new OverlayNewTileDto("image");

        // Near the right edge of the second tile and below the container: aligned with one, a gap from the other.
        var landing = (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("", OverlayGestures.Add, new(309, 222, 0, 0), Tile: tile))).Value!;
        Assert.Equal(new OverlayFrameDto(312, 224, 96, 64), landing.Frame);
        Assert.NotEmpty(landing.Guides);

        // The design grows with it.
        var added = await EditAsync(session, AddTo("", "image", frame: landing.Frame));
        Assert.Equal(landing.Frame, added.Tiles[3].Frame);
        Assert.Equal(288, added.Document.CanvasHeight);

        // In a container there is an edge.
        landing = (await Editor.SnapAsync(added.Id, new OverlaySnapRequest("2", OverlayGestures.Add, new(900, 900, 0, 0), Tile: tile, Free: true))).Value!;
        Assert.Equal(new OverlayFrameDto(384 - 96, 96 - 64, 96, 64), landing.Frame);
        added = await EditAsync(added, AddTo("2", "image", frame: landing.Frame));
        Assert.Equal(["2/2"], added.Selection);

        Assert.StartsWith("There is no room for it", await RefusedAsync(await EditAsync(added, Place("2/0", 0, 0, 100, 40), AddTo("2", "container", frame: new(0, 0, 16, 10))), AddTo("2/3", "stutterCharts")), StringComparison.Ordinal);

        var refused = await Editor.SnapAsync(added.Id, new OverlaySnapRequest("", OverlayGestures.Add, new(0, 0, 0, 0), Tile: new OverlayNewTileDto("group", "role:gpu-fans")));
        Assert.Equal((OverlayEditorStatus.Refused, "This PC has no group of readings 'role:gpu-fans'."), (refused.Status, refused.Error));
    }

    [WithEditorFact]
    public async Task The_cores_of_the_processor_are_one_tile_on_any_PC()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), AddTo("", "group", "role:cpu-loads"));
        Assert.Equal(("role:cpu-loads", "bar", "CPU core / thread loads"), (Field(session, "3", "groupKey"), Field(session, "3", "groupDisplay"), Field(session, "3", "label")));
        Assert.Equal(
            ["role:cpu-loads/1 P C1 T1", "role:cpu-loads/2 P C1 T2", "role:cpu-loads/3 E C2"],
            session.Tiles[3].Group!.Members.Select(member => $"{member.Key} {member.Label}"));
        Assert.Contains("role:cpu-loads/3", (await Editor.DesignAsync(session.Id))!.Keys);

        // Dragged into the picture as well, which 1.x refuses.
        var landing = (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("", OverlayGestures.Add, new(8, 320, 0, 0), Tile: new OverlayNewTileDto("group", "role:cpu-loads|P")))).Value!;
        session = await EditAsync(session, AddTo("", "group", "role:cpu-loads|P", landing.Frame));
        Assert.Equal((8, 320, 424), (session.Tiles[4].Frame.X, session.Tiles[4].Frame.Y, session.Tiles[4].Frame.Width));
        Assert.Equal(2, session.Tiles[4].Group!.Members.Count);

        // In a frame its rows do not fit into, it is as high as they need, and the design with it.
        session = await EditAsync(await OpenAsync(Canvas()), AddTo("", "group", "role:cpu-loads", new(0, 240, 100, 30)));
        Assert.True(session.Tiles[3].Frame.Height > 30);
        Assert.True(session.Document.CanvasHeight >= session.Tiles[3].Frame.Y + session.Tiles[3].Frame.Height);
    }

    [WithEditorFact]
    public async Task A_reading_dropped_on_a_tile_brings_its_name_and_range()
    {
        static OverlayEditOperation Drop(string path, string key) => new(OverlayEditOperations.BindTile, path, Tile: new OverlayNewTileDto("metric", key));

        var session = await EditAsync(await OpenAsync(Canvas()), Update("0", "kind", "bar"), Drop("0", "vramUsed"));
        Assert.Equal(("vramUsed", "VRAM used", "GB"), (Field(session, "0", "key"), Field(session, "0", "label"), Field(session, "0", "unit")));
        Assert.Equal(32, session.Tiles[0].Fields.GetProperty("maximum").GetDouble());

        Assert.NotEmpty(await RefusedAsync(session, Drop("0", "processName")));
        Assert.Equal("This tile reads nothing.", await RefusedAsync(session, Drop("2", "fps")));
    }

    [WithEditorFact]
    public async Task A_picture_is_exchanged_and_described()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), AddTo("", "image"));
        Assert.Equal((16, 16), (session.Tiles[3].Picture!.Width, session.Tiles[3].Picture!.Height));
        Assert.Null(session.Tiles[0].Picture);

        // One pixel, as a JPEG and as a PNG.
        const string Pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        session = await EditAsync(session, Update("3", "dataUri", Pixel));
        Assert.Equal(new OverlayEditorPictureDto(1, 1, 70), session.Tiles[3].Picture);
        Assert.False(session.Tiles[3].Fields.TryGetProperty("dataUri", out _));
        Assert.Contains(Pixel, (await Editor.DesignAsync(session.Id))!.TemplateJson, StringComparison.Ordinal);

        foreach (var broken in (string[])["data:image/png;base64,AAAA", "data:image/gif;base64,R0lGODlhAQABAAAAACw=", "https://example.org/picture.png", "data:image/png;base64," + new string('A', 200 * 1024)])
        {
            Assert.NotEmpty(await RefusedAsync(session, Update("3", "dataUri", broken)));
        }
    }

    [WithEditorFact]
    public async Task A_design_is_never_larger_than_1x_takes_it()
    {
        // Two pictures of the largest size and a third: each stands in the design twice.
        var session = await EditAsync(
            await OpenAsync(Canvas()),
            AddTo("", "image", picture: Picture(128 * 1024)),
            AddTo("", "image", picture: Picture(128 * 1024)),
            AddTo("", "image"));

        // The largest picture that still fits: the design then ends a few bytes below the limit.
        var (fits, large) = (0, 128 * 1024);

        while (large - fits > 1)
        {
            var bytes = (fits + large) / 2;
            var edited = await Editor.EditAsync(session.Id, new OverlayEditRequest(session.Revision, [Update("5", "dataUri", Picture(bytes))]));

            Assert.True(edited.Status == OverlayEditorStatus.Ok || edited.Error!.Contains("1 MB", StringComparison.Ordinal), edited.Error);
            (session, fits, large) = edited.Status == OverlayEditorStatus.Ok ? (edited.Value!, bytes, large) : (session, fits, bytes);
        }

        // The profile got a longer name meanwhile, under which the design does not fit: that is said, and nothing is lost.
        var name = _profiles.All.Single().Name;
        _profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest(new string('n', 100)));
        var refused = await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision));
        Assert.Equal(OverlayEditorStatus.Refused, refused.Status);
        Assert.Contains("1 MB", refused.Error, StringComparison.Ordinal);
        Assert.True((await Editor.GetAsync(session.Id)).Value!.Dirty);

        _profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest(name));
        Assert.Equal(OverlayEditorStatus.Ok, (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Status);

        // With the line ends of Windows on every platform: 1.x reads it there, counts them, and writes the same file.
        var file = Directory.EnumerateFiles(_profiles.Folder).Single();
        var saved = File.ReadAllText(file);

        Assert.DoesNotContain('\n', saved.Replace("\r\n", ""));
        Assert.InRange(Encoding.UTF8.GetByteCount(saved), OverlayProfiles.MaximumDesignBytes - 16, OverlayProfiles.MaximumDesignBytes);

        // Another name, as long in the file, is written as 1.x would write it.
        var other = "\u00fc" + name[6..];
        Assert.True(_profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest(other)).IsSuccess);
        Assert.Equal(EditingSession.Renamed(saved, other), File.ReadAllText(file));
        Assert.True(_profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest(name)).IsSuccess);
        Assert.Equal(saved, File.ReadAllText(file));

        // Under a longer name it would be too large, whoever gives it that name.
        var renamed = _profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest(new string('n', 100)));
        Assert.Equal((OverlayProfileStatus.Invalid, "The design is larger than 1 MB."), (renamed.Status, renamed.Error));
        Assert.Equal(saved, File.ReadAllText(file));
        Assert.Single(_profiles.All);
    }

    [WithEditorFact]
    public void A_design_is_measured_as_Windows_writes_it()
    {
        Assert.Equal("{\r\n  \"a\": 1\r\n}", EditingSession.AsOnWindows("{\n  \"a\": 1\n}"));
        Assert.Equal("{\r\n  \"a\": 1\r\n}", EditingSession.AsOnWindows("{\r\n  \"a\": 1\r\n}"));

        var fits = new string('x', OverlayProfiles.MaximumDesignBytes - 200) + string.Concat(Enumerable.Repeat("\n", 100));
        Assert.Equal(OverlayProfiles.MaximumDesignBytes, EditingSession.AsOnWindows(fits).Length);

        // 1,048,477 bytes as Linux writes them, and one too many for 1.x.
        Assert.Contains("1 MB", Assert.Throws<EditRefusedException>(() => EditingSession.AsOnWindows(fits + "x")).Message, StringComparison.Ordinal);
    }

    [WithEditorFact]
    public async Task An_empty_container_can_be_filled()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), AddTo("", "container"), AddTo("3", "text"), AddTo("3", "metric", "gpuLoad"));

        Assert.Equal(["3/1"], session.Selection);
        Assert.Equal(["text", "metric"], session.Tiles[3].Children.Select(tile => tile.Kind));
        Assert.Equal((session.Tiles[3].Frame.X + 12, session.Tiles[3].Frame.Y + 12), (session.Tiles[3].Children[0].Bounds.X, session.Tiles[3].Children[0].Bounds.Y));
    }

    [WithEditorFact]
    public async Task Every_template_begins_a_design()
    {
        _renderer.AsColumns = true;

        Assert.Equal("empty", Editor.Templates[0].Id);
        Assert.Equal(Editor.Templates.Count, Editor.Templates.Select(template => template.Id).Distinct().Count());
        Assert.True(Editor.Templates.Count > 50);

        foreach (var template in Editor.Templates)
        {
            var begun = await Editor.TemplateAsync(template.Id);
            Assert.NotNull(begun);
            Assert.DoesNotContain("classicRows", begun.Json, StringComparison.Ordinal);

            var session = await OpenAsync(begun.Json);
            Assert.Equal(OverlayEditorLayouts.Canvas, session.Document.Layout);

            // It reads by meaning, so it is one for every PC.
            Assert.DoesNotContain(begun.Design.Keys, key => key.StartsWith("sensor", StringComparison.Ordinal) || key.StartsWith("metric/", StringComparison.Ordinal));
            await Editor.CloseAsync(session.Id);
        }

        Assert.Null(await Editor.TemplateAsync("hybrid-compact"));
        Assert.Null(await Editor.TemplateAsync("nobody"));

        var empty = await OpenAsync((await Editor.TemplateAsync("empty"))!.Json);
        Assert.Equal("fpsCurrent", Assert.Single(empty.Tiles).Reading!.Key);
    }

    [WithEditorFact]
    public async Task A_tile_reads_something_else()
    {
        var session = await OpenAsync(Canvas());
        Assert.Equal(new OverlayEditorReadingDto("fps", "Average frame rate"), session.Tiles[0].Reading);
        Assert.Null(session.Tiles[2].Reading);

        // Its unit comes along; a label somebody gave stays.
        var edited = await EditAsync(session, Update("0", "key", "gpuTemp"));
        Assert.Equal(("gpuTemp", "°C", "left"), (Field(edited, "0", "key"), Field(edited, "0", "unit"), Field(edited, "0", "label")));
        Assert.Equal("GPU temperature", edited.Tiles[0].Reading!.Name);

        // One sensor of this PC, as 1.x writes it.
        edited = await EditAsync(edited, Update("0", "label", ""), Update("0", "key", "sensor:Core%20i5%3A%2012600HX%2Fclock%2FCore%20%232"));
        Assert.Equal(("sensor:Core%20i5%3A%2012600HX%2Fclock%2FCore%20%232", "Core #2"), (Field(edited, "0", "key"), Field(edited, "0", "label")));

        // A label that only repeats the key follows.
        edited = await EditAsync(edited, Update("0", "key", "fps"));
        edited = await EditAsync(edited, Update("0", "label", "fps"), Update("0", "key", "processName"));
        Assert.Equal("Game", Field(edited, "0", "label"));
        Assert.Contains("valueLines", edited.Tiles[0].Editable);

        Assert.Contains("'GPU fan'", await RefusedAsync(edited, Update("0", "key", "gpuFan")), StringComparison.Ordinal);
        Assert.Contains("knows no reading 'GPU Core'", await RefusedAsync(edited, Update("0", "key", "sensor:RTX%205090%2Fload%2FGPU%20Core")), StringComparison.Ordinal);

        // A bar of a text is none.
        edited = await EditAsync(edited, Update("0", "key", "gpuLoad"), Update("0", "kind", "bar"));
        Assert.NotEmpty(await RefusedAsync(edited, Update("0", "key", "processName")));
    }

    [WithEditorFact]
    public async Task A_second_reading_stands_beside_the_first_one()
    {
        var session = await OpenAsync(Canvas());
        Assert.DoesNotContain("separator", session.Tiles[0].Editable);

        var edited = await EditAsync(session, Update("0", "key", "vramUsed"), Update("0", "secondaryKey", "vramTotal"), Update("0", "separator", " / "), Update("0", "secondaryUnit", "GB"), Update("0", "secondaryDigits", 1));
        Assert.Equal("VRAM", edited.Tiles[0].SecondReading!.Name);
        Assert.Contains("secondaryDigits", edited.Tiles[0].Editable);
        Assert.Equal(1, edited.Tiles[0].Fields.GetProperty("secondaryDigits").GetInt32());

        edited = await EditAsync(edited, Update("0", "secondaryKey", null));
        Assert.Null(edited.Tiles[0].SecondReading);
        Assert.False(edited.Tiles[0].Fields.TryGetProperty("secondaryDigits", out _));
    }

    [WithEditorFact]
    public async Task Another_kind_keeps_what_it_has_a_place_for()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), Update("0", "valueColor", "#102030"), Update("0", "unitColor", "#405060"), Update("0", "labelSize", 20), Update("0", "unit", "FPS"));
        var bar = (await EditAsync(session, Update("0", "kind", "bar"))).Tiles[0];
        Assert.Equal(("bar", "#102030"), (bar.Kind, bar.Fields.GetProperty("valueColor").GetString()));
        Assert.False(bar.Fields.TryGetProperty("unitColor", out _));
        Assert.Equal(["kind", "label", "key", "unit", "digits", "minimum", "maximum", "orientation", "thickness", "showValue", "padding", "borderWidth"], bar.Editable);

        // A thicker track makes the tile grow, and a vertical bar is as tall as the other one was long.
        session = (await Editor.GetAsync(session.Id)).Value!;
        session = await EditAsync(session, Update("0", "thickness", 60));
        Assert.Equal(112, session.Tiles[0].Frame.Height);
        session = await EditAsync(session, Place("2", 0, 400, 408, 120), Update("0", "orientation", "vertical"));
        Assert.Equal((112d, 200d), (session.Tiles[0].Frame.Width, session.Tiles[0].Frame.Height));
        Assert.DoesNotContain("thickness", session.Tiles[0].Editable);

        // An icon is one from the start, and grows in both directions.
        session = await EditAsync(session, Update("0", "kind", "icon"), Place("0", 0, 0, 64, 64));
        Assert.Equal("\uE9D9", Field(session, "0", "glyph"));
        session = await EditAsync(session, Update("0", "glyph", "\uE950"), Update("0", "valueSize", 56));
        Assert.Equal(session.Tiles[0].Frame.Width, session.Tiles[0].Frame.Height);
        Assert.NotEmpty(await RefusedAsync(session, Update("0", "glyph", "x")));

        // A run history takes the room of its runs.
        session = await EditAsync(session, Update("1", "kind", "runHistory"));
        Assert.True(session.Tiles[1].FixedHeight);
        Assert.Equal("runHistoryTable", Field(session, "1", "key"));
        Assert.NotEmpty(await RefusedAsync(session, Update("1", "kind", "container")));
        Assert.NotEmpty(await RefusedAsync(session, Update("2", "kind", "metric")));
    }

    [WithEditorFact]
    public async Task A_gauge_needs_room_in_a_design_that_is_drawn_smaller()
    {
        // At its full size the same low tile holds one.
        var session = await OpenAsync(Canvas());
        session = await EditAsync(session, Place("0", 0, 0, 200, 30));
        session = await EditAsync(session, Update("0", "kind", "gauge"));
        Assert.Equal("gauge", session.Tiles[0].Kind);

        // This one is drawn at less than its size, and the power of its GPU stands in a tile 26 high.
        session = (await Editor.OpenAsync(Copy("Slick-Overlay-Compact-2x2"))).Value!;
        var low = session.Tiles[1].Children[15];
        Assert.Equal(26, low.Frame.Height);
        Assert.True(session.Document.Scale < 1);

        var needed = Math.Ceiling(16 / session.Document.Scale);
        Assert.Equal(
            FormattableString.Invariant($"This tile is too small for a gauge, which needs {needed} × {needed + 18} in this design."),
            await RefusedAsync(session, Update(low.Path, "padding", 0), Update(low.Path, "kind", "gauge")));

        session = await EditAsync(session, Update(low.Path, "padding", 0), Place(low.Path, low.Frame.X, low.Frame.Y, low.Frame.Width, needed + 18), Update(low.Path, "kind", "gauge"));
        Assert.Equal("gauge", session.Tiles[1].Children[15].Kind);
    }

    [WithEditorFact]
    public async Task A_tile_has_colours_of_its_own_or_the_defaults()
    {
        var session = await OpenAsync(Canvas());
        Assert.Equal(["labelColor", "valueColor", "backgroundColor", "borderColor"], session.Tiles[0].Colors.Select(color => color.Field));
        Assert.All(session.Tiles[0].Colors, color => Assert.Null(color.Value));
        Assert.Equal("#F2F4F8FF", Color(session, "0", "valueColor").Effective);

        var edited = await EditAsync(session, Update("0", "valueColor", "#8ee53f"), Update("0", "backgroundColor", "#102030CC"), Update("0", "borderWidth", 2));
        Assert.Equal(("#8ee53f", "#8ee53f"), (Color(edited, "0", "valueColor").Value, Color(edited, "0", "valueColor").Effective));
        Assert.Equal(["#00000000"], session.Document.Palette.Concat(["#00000000"]));
        Assert.Equal(["#102030CC", "#8EE53F"], edited.Document.Palette);

        // To the others of the kind on this level, and not to those in the container.
        edited = await EditAsync(edited, new OverlayEditOperation(OverlayEditOperations.CopyStyle, "0"));
        Assert.Equal("#8ee53f", Color(edited, "1", "valueColor").Value);
        Assert.Equal(2, edited.Tiles[1].Fields.GetProperty("borderWidth").GetDouble());
        Assert.Null(edited.Tiles[2].Children[0].Colors.Single(color => color.Field == "valueColor").Value);

        edited = await EditAsync(edited, new OverlayEditOperation(OverlayEditOperations.ResetColors, "0"));
        Assert.All(edited.Tiles[0].Colors, color => Assert.Null(color.Value));
        edited = await EditAsync(edited, Update("1", "valueColor", null));
        Assert.Null(Color(edited, "1", "valueColor").Value);

        OverlayEditorColorDto Color(OverlayEditorDto design, string path, string field) => design.Tiles[int.Parse(path)].Colors.Single(color => color.Field == field);
    }

    [WithEditorFact]
    public async Task Font_and_opacity_are_the_designs()
    {
        var session = await OpenAsync(Canvas());
        Assert.Equal(("Segoe UI", 1d), (session.Document.FontFamily, session.Document.TileOpacity));

        var edited = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.SetDocument, Values: new Dictionary<string, JsonElement>
        {
            ["fontFamily"] = JsonSerializer.SerializeToElement("Bahnschrift"), ["tileOpacity"] = JsonSerializer.SerializeToElement(0.5),
        }));

        Assert.Equal(("Bahnschrift", 0.5), (edited.Document.FontFamily, edited.Document.TileOpacity));
        Assert.Contains("Bahnschrift", (await Editor.DesignAsync(session.Id))!.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("#20242C76", (await Editor.DesignAsync(session.Id))!.TemplateJson, StringComparison.Ordinal);
    }

    [WithEditorFact]
    public async Task The_grid_is_the_designs_and_is_saved_with_it()
    {
        var session = await OpenAsync(Canvas());
        OverlayEditOperation Grid(string name, object value) =>
            new(OverlayEditOperations.SetDocument, Values: new Dictionary<string, JsonElement> { [name] = JsonSerializer.SerializeToElement(value) });

        var edited = await EditAsync(session, Grid("gridSize", 5), Grid("showGrid", false));
        Assert.Equal((5d, false, true), (edited.Document.GridSize, edited.Document.ShowGrid, edited.Document.SnapToGrid));
        Assert.Equal(25, (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("1", OverlayGestures.Move, new(24, 0, 200, 80), Free: true))).Value!.Frame.X);

        edited = await EditAsync(edited, Grid("snapToGrid", false));
        Assert.Equal(24.3, (await Editor.SnapAsync(session.Id, new OverlaySnapRequest("1", OverlayGestures.Move, new(24.3, 0, 200, 80), Free: true))).Value!.Frame.X);
        Assert.NotEmpty(await RefusedAsync(edited, Grid("gridSize", 0)));
        Assert.NotEmpty(await RefusedAsync(edited, Grid("name", "x")));
    }

    [WithEditorFact]
    public async Task Two_windows_edit_one_design_and_the_older_one_is_told()
    {
        var first = await OpenAsync(Canvas());
        var second = (await Editor.OpenAsync(first.ProfileId)).Value!;
        Assert.Equal(first.Id, second.Id);

        var edited = await EditAsync(first, Place("0", 8, 8, 200, 80));
        Assert.Contains(_events.Events, entry => entry.Type == BridgeEventTypes.OverlayEditorChanged
            && entry.Payload is OverlayEditorChangedDto { Revision: { } revision } changed && changed.Id == first.Id && revision == edited.Revision);

        Assert.Equal(OverlayEditorStatus.Conflict, (await Editor.EditAsync(second.Id, new OverlayEditRequest(second.Revision, [Place("1", 8, 8, 200, 80)]))).Status);
        Assert.Equal(OverlayEditorStatus.Conflict, (await Editor.StepAsync(second.Id, second.Revision, forward: false)).Status);
        Assert.Equal(OverlayEditorStatus.Conflict, (await Editor.SaveAsync(second.Id, new SaveOverlayEditorRequest(second.Revision))).Status);

        // Closed and opened again the design is the saved one.
        Assert.True(await Editor.CloseAsync(first.Id));
        Assert.False(await Editor.CloseAsync(first.Id));
        Assert.Equal(OverlayEditorStatus.NotFound, (await Editor.GetAsync(first.Id)).Status);
        Assert.Null(await Editor.DesignAsync(first.Id));
        Assert.Equal(0, (await Editor.OpenAsync(first.ProfileId)).Value!.Tiles[0].Frame.X);
    }

    [WithEditorFact]
    public async Task Saving_writes_the_profile_and_says_when_it_was_changed_elsewhere()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), Place("0", 8, 8, 200, 80));
        var saved = (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Value!;
        Assert.Equal((false, true), (saved.Dirty, saved.CanUndo));
        Assert.Equal(8, X(session.ProfileId));

        // Another name is no other design: both stay, and a step back keeps the name.
        Assert.True(_profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest("Renamed")).IsSuccess);
        session = await EditAsync(saved, Place("0", 16, 8, 200, 80));
        saved = (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Value!;
        Assert.Equal(("Renamed", 16d), (_profiles.Get(session.ProfileId).Profile!.Name, X(session.ProfileId)));
        session = (await Editor.StepAsync(session.Id, saved.Revision, forward: false)).Value!;
        saved = (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Value!;
        Assert.Equal(("Renamed", 8d), (_profiles.Get(session.ProfileId).Profile!.Name, X(session.ProfileId)));

        // Another design is.
        session = await EditAsync(saved, Place("0", 24, 8, 200, 80));
        using (var other = JsonDocument.Parse(Canvas("," + Tile(0, 224, 100, 16 + 24, "more"))))
        {
            Assert.True(_profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest(Design: other.RootElement)).IsSuccess);
        }

        var refused = await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision));
        Assert.Equal(OverlayEditorStatus.Conflict, refused.Status);
        Assert.Equal(0, X(session.ProfileId));
        Assert.Equal(OverlayEditorStatus.Ok, (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision, Overwrite: true))).Status);
        Assert.Equal(24, X(session.ProfileId));

        Assert.True(_profiles.Delete(session.ProfileId).IsSuccess);
        session = (await Editor.GetAsync(session.Id)).Value!;
        Assert.Equal(OverlayEditorStatus.NotFound, (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Status);

        double X(string id) => _profiles.Get(id).Profile!.Design.GetProperty("root").GetProperty("children")[0].GetProperty("x").GetDouble();
    }

    [WithEditorFact]
    public async Task Fifty_steps_are_kept_with_the_pictures_of_the_design()
    {
        var id = Copy("Capture-Session");
        var session = (await Editor.OpenAsync(id)).Value!;
        var first = (await Editor.DesignAsync(session.Id))!.TemplateJson;
        Assert.Contains("data:image/", first, StringComparison.Ordinal);
        Assert.DoesNotContain("data:image/", JsonSerializer.Serialize(session), StringComparison.Ordinal);

        for (var edit = 1; edit <= 55; edit++)
        {
            session = await EditAsync(session, Update("0", "label", $"Edit {edit}"));
        }

        var steps = 0;

        while (session.CanUndo)
        {
            session = (await Editor.StepAsync(session.Id, session.Revision, forward: false)).Value!;
            steps++;
        }

        Assert.Equal(50, steps);
        Assert.Equal("Edit 5", session.Tiles[0].Fields.GetProperty("label").GetString());

        for (; steps > 0; steps--)
        {
            session = (await Editor.StepAsync(session.Id, session.Revision, forward: true)).Value!;
        }

        session = await EditAsync(session, Update("0", "label", JsonDocument.Parse(_profiles.Get(id).Profile!.Design.GetRawText())
            .RootElement.GetProperty("root").GetProperty("children")[0].GetProperty("children")[0].GetProperty("editor").GetProperty("label").GetString()));
        Assert.Equal(first, (await Editor.DesignAsync(session.Id))!.TemplateJson);
        Assert.False(session.Dirty);
    }

    [WithEditorFact]
    public async Task Designs_without_edits_make_room_for_others()
    {
        var edited = await EditAsync(await OpenAsync(Canvas()), Place("0", 8, 8, 200, 80));
        var clean = new List<OverlayEditorDto>();

        for (var count = 0; count < 8; count++)
        {
            clean.Add((await Editor.OpenAsync(Save(Canvas()))).Value!);
        }

        Assert.Equal(OverlayEditorStatus.Ok, (await Editor.GetAsync(edited.Id)).Status);
        Assert.Equal(OverlayEditorStatus.NotFound, (await Editor.GetAsync(clean[0].Id)).Status);

        foreach (var open in clean.Skip(1))
        {
            await EditAsync(open, Place("0", 8, 8, 200, 80));
        }

        var refused = await Editor.OpenAsync(Save(Canvas()));
        Assert.Equal(OverlayEditorStatus.Refused, refused.Status);
        Assert.Contains("unsaved", refused.Error, StringComparison.Ordinal);
    }

    [WithEditorFact]
    public async Task What_cannot_be_edited_says_so()
    {
        var shipped = await Editor.OpenAsync("Capture-Session");
        Assert.Equal(OverlayEditorStatus.Refused, shipped.Status);
        Assert.Contains("Copy it", shipped.Error, StringComparison.Ordinal);
        Assert.Equal(OverlayEditorStatus.NotFound, (await Editor.OpenAsync("nobody")).Status);

        // A design for the renderer that no designer made.
        var foreign = await Editor.OpenAsync(Save("""{"version":1,"name":"Bare","root":{"type":"panel","children":[{"type":"metric","key":"fps"}]}}"""));
        Assert.Equal(OverlayEditorStatus.Refused, foreign.Status);
        Assert.NotEmpty(foreign.Error!);
    }

    /// <summary>1.x names the sensor of the PC then, and the design is one for that PC.</summary>
    [WithEditorFact]
    public async Task A_sensor_of_this_PC_is_written_as_the_reading_every_PC_has()
    {
        const string cpu = "sensor:Core%20i5%3A%2012600HX%2Fload%2FCPU%20Total", gpu = "sensor:Arc%20B580%2Ftemperature%2FGPU%20Core", drive = "SSD%20990";
        var session = await OpenAsync(Canvas());

        // In the list of a tile, of its second reading, from the palette, and dropped on a tile.
        session = await EditAsync(session, Update("0", "key", cpu), Update("0", "secondaryKey", gpu));
        Assert.Equal(("cpuLoad", "%", "gpuTemp"), (Field(session, "0", "key"), Field(session, "0", "unit"), Field(session, "0", "secondaryKey")));
        Assert.Equal(("CPU load", "GPU temperature"), (session.Tiles[0].Reading!.Name, session.Tiles[0].SecondReading!.Name));

        session = await EditAsync(session, AddTo("", "metric", cpu), new OverlayEditOperation(OverlayEditOperations.BindTile, "1", Tile: new OverlayNewTileDto("metric", gpu)));
        Assert.Equal(("cpuLoad", "CPU load"), (Field(session, "3", "key"), Field(session, "3", "label")));
        Assert.Equal(("gpuTemp", "GPU temperature", "°C"), (Field(session, "1", "key"), Field(session, "1", "label"), Field(session, "1", "unit")));

        // What it reads already is no edit.
        Assert.Equal(session.Revision, (await EditAsync(session, Update("0", "key", cpu))).Revision);

        // One no meaning stands for, and one of two alike, keep their names.
        var sensors = OverlaySources.List(OverlaySourcesTests.Sensors, FrameMetrics.None).Where(source => source.Key.Contains(drive, StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, sensors.Length);
        session = await EditAsync(session, Update("1", "key", sensors[1].Key));
        Assert.Equal(sensors[1].Key, Field(session, "1", "key"));

        // The design has nothing of this PC then but that drive, so an import leaves it as it is.
        session = await EditAsync(session, Update("1", "key", "fps"));
        var file = await SavedAsync(session);
        Assert.DoesNotContain("sensor:", file, StringComparison.Ordinal);
        Assert.Same(file, EditingSession.Fit(file, Pc()).Json);
    }

    [WithEditorFact]
    public async Task A_sensor_of_the_mainboard_brings_its_short_name_its_decimals_and_its_range()
    {
        static SensorDescriptor Board(string id, string name, string unit, string type) =>
            new(id, name, "Nuvoton NCT6798D", unit) { HardwareId = "/lpc/nct6798d/0", HardwareKind = "motherboard", Type = type };

        SensorDescriptor[] sensors = [.. OverlaySourcesTests.Sensors, Board("v", "Mainboard +12V (est.)", "V", "voltage"), Board("f", "Mainboard CPU Fan", "RPM", "fan")];
        var sources = OverlaySources.List(sensors, FrameMetrics.None);
        var (volts, fan) = (sources.Single(source => source.Unit == "V").Key, sources.Single(source => source.Name == "Mainboard CPU Fan").Key);
        var session = await EditingSession.OpenAsync("board", Canvas(), renderer: null);
        session.SetSources(new OverlaySourcesResponse(sources, []));

        Assert.Null(await session.EditAsync([AddTo("", "metric", volts), AddTo("", "bar", fan)]));
        var tiles = session.Describe().Tiles.TakeLast(2).Select(tile => tile.Fields).ToArray();
        Assert.Equal(("+12V", "V", 2), (tiles[0].GetProperty("label").GetString(), tiles[0].GetProperty("unit").GetString(), tiles[0].GetProperty("digits").GetInt32()));
        Assert.Equal(("CPU Fan", 3000d), (tiles[1].GetProperty("label").GetString(), tiles[1].GetProperty("maximum").GetDouble()));
    }

    [WithEditorFact]
    public async Task One_of_two_graphics_cards_stays_that_card()
    {
        const string gpu = "sensor:Arc%20B580%2Ftemperature%2FGPU%20Core", cpu = "sensor:Core%20i5%3A%2012600HX%2Fload%2FCPU%20Total";
        SensorDescriptor[] sensors = [.. OverlaySourcesTests.Sensors, new SensorDescriptor("/igpu/0", "GPU Core", "UHD 770", "%") { HardwareId = "igpu", HardwareKind = "gpu", Type = "load" }];
        var session = await EditingSession.OpenAsync("two", Canvas(), renderer: null);
        session.SetSources(new OverlaySourcesResponse(OverlaySources.List(sensors, FrameMetrics.None), []));

        Assert.Null(await session.EditAsync([Update("0", "key", gpu), Update("1", "key", cpu)]));
        Assert.Equal([gpu, "cpuLoad"], session.Describe().Tiles.Take(2).Select(tile => tile.Fields.GetProperty("key").GetString()));
    }

    [WithEditorFact]
    public async Task The_preview_draws_the_design_as_it_is_being_edited()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), Update("0", "label", "Not saved yet"));
        var previews = new OverlayPreviews(Presets, _profiles, new AnalysisSettings(), _renderer, editor: Editor);

        Assert.Equal(OverlayPreviewStatus.Ok, (await previews.RenderAsync(new OverlayPreviewRequest(EditorId: session.Id))).Status);
        Assert.Contains("Not saved yet", _renderer.Scene!.TemplateJson, StringComparison.Ordinal);
        Assert.Equal(OverlayPreviewStatus.NotFound, (await previews.RenderAsync(new OverlayPreviewRequest(EditorId: "gone"))).Status);
        Assert.Equal(OverlayPreviewStatus.Invalid, (await previews.RenderAsync(new OverlayPreviewRequest(ProfileId: "a", EditorId: session.Id))).Status);
    }

    /// <summary>A picture of one pixel and of any size: what is behind its end is nobody's.</summary>
    private static string Picture(int bytes)
    {
        var picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkqPhfDwAEgAH/QXuIwAAAAABJRU5ErkJggg==");
        Array.Resize(ref picture, Math.Max(picture.Length, bytes));

        return "data:image/png;base64," + Convert.ToBase64String(picture);
    }

    private static string? Field(OverlayEditorDto session, string path, string name) => session.Tiles[int.Parse(path)].Fields.GetProperty(name).GetString();

    private static IEnumerable<string> Labels(OverlayEditorDto session) => session.Tiles.Select(tile => tile.Fields.GetProperty("label").GetString()!);

    // Designs as 1.x's designer saves them; it takes no other form.
    private static string Design(bool canvas, string tiles) => $$"""
        {
          "version": 1, "name": "Mine", "anchor": "top_left", "marginX": 24, "marginY": 24,
          "editor": { "format": "cfx-grid", "version": 1, "scale": 1, "width": {{(canvas ? 424 : 508)}}, "gap": 8, "padding": 12, "radius": 6
            {{(canvas ? """, "canvas": true, "canvasHeight": 240, "gridSize": 8, "showGrid": true, "snapToGrid": true""" : "")}} },
          "theme": { "panel": "#20242CEB", "accent": "#0271F9FF", "text": "#F2F4F8FF", "subtext": "#F2F4F8FF", "fontFamily": "Segoe UI", "fontSize": 14, "titleSize": 12, "pad": 12, "gap": 8, "radius": 6 },
          "root": { "type": "panel", "layout": "{{(canvas ? "canvas" : "grid")}}", "background": false, "padding": 0, "columns": 2, "width": {{(canvas ? 424 : 508)}}, "gap": 8,
            "children": [ {{tiles}} ]{{(canvas ? """, "height": 240""" : "")}} }
        }
        """;

    private static string Tile(double? x, double? y, double? width, double? height, string label, bool nested = false, int span = 1)
    {
        var padding = nested ? 0 : 12;
        var inner = width is { } wide ? wide - (2 * padding) : ((250 * span) + (8 * (span - 1))) - 24;
        var place = width is null ? "" : $$""", "x": {{x}}, "y": {{y}}, "frameWidth": {{width}}, "frameHeight": {{height}}""";

        return $$"""
            { "type": "panel", "background": true, "colSpan": {{span}}, "padding": {{padding}}, "radius": 6, "color": "{{(nested ? "#00000000" : "#20242CEB")}}",
              "children": [ { "type": "metric", "key": "fps", "label": "{{label}}", "unit": "", "format": "%.0f", "valueSize": 28, "size": 13, "unitSize": 13, "labelPosition": "top", "width": {{inner}},
                "editor": { {{(width is null ? "" : place[2..] + ",")}} "kind": "metric", "label": "{{label}}", "key": "fps", "unit": "", "text": "CapFrameX", "labelPosition": "top"{{(nested ? ", \"backgroundColor\": \"#00000000\"" : "")}}, "columnSpan": {{span}}, "digits": 0, "valueSize": 28, "height": 80, "minimum": 0, "maximum": 100{{(nested ? ", \"padding\": 0" : "")}} } } ]{{(width is null ? "" : place + ", \"clip\": true")}} }
            """;
    }

    private static string Container(double x, double y, double width, double height, string children)
    {
        var tiles = JsonNode.Parse($"[{children}]")!.AsArray();
        var saved = new JsonArray([.. tiles.Select(tile => tile!["children"]![0]!["editor"]!.DeepClone())]);

        return $$"""
            { "type": "panel", "background": true, "colSpan": 1, "padding": 12, "radius": 6, "color": "#20242CEB",
              "children": [ { "type": "panel", "layout": "canvas", "background": false, "padding": 0, "width": {{width - 24}}, "height": {{height - 24}}, "children": [ {{children}} ],
                "editor": { "x": {{x}}, "y": {{y}}, "frameWidth": {{width}}, "frameHeight": {{height}}, "kind": "container", "label": "box", "key": null, "unit": "", "text": "CapFrameX", "labelPosition": "top", "columnSpan": 1, "digits": 0, "valueSize": 28, "height": 80, "minimum": 0, "maximum": 100, "children": {{saved.ToJsonString()}} } } ],
              "x": {{x}}, "y": {{y}}, "frameWidth": {{width}}, "frameHeight": {{height}}, "clip": true }
            """;
    }

    /// <summary>Says where the tiles lie; draws nothing.</summary>
    private sealed class MeasuringRenderer : IOverlayPreviewRenderer
    {
        public PlatformAvailability Availability => PlatformAvailability.Available;

        public IReadOnlyList<OverlayPreviewBounds>? Tiles { get; set; }

        public string? Refuses { get; set; }

        /// <summary>Puts the tiles below each other, as wide as they need no more than.</summary>
        public bool AsColumns { get; set; }

        public OverlayPreviewScene? Scene { get; private set; }

        public Task<OverlayPreviewPicture> RenderAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default)
        {
            Scene = scene;

            return Task.FromResult(new OverlayPreviewPicture([1], Layout(1)));
        }

        public Task<OverlayPreviewLayout> MeasureAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default)
        {
            if (Refuses is { } reason)
            {
                throw new OverlaySceneException(reason);
            }

            var count = JsonDocument.Parse(scene.TemplateJson).RootElement.GetProperty("root").GetProperty("children").GetArrayLength();

            return Task.FromResult(Layout(count));
        }

        private OverlayPreviewLayout Layout(int count) => new(
            1,
            1,
            1,
            new OverlayPreviewBounds(0, 0, 1, 1),
            Tiles ?? [.. Enumerable.Range(0, count).Select(index => new OverlayPreviewBounds(0, AsColumns ? index * 64 : 0, 100, 40))],
            null);
    }
}
