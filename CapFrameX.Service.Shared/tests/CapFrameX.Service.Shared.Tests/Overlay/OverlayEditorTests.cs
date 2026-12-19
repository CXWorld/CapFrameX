using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Bridge;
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
public sealed class OverlayEditorTests : IDisposable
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
        Assert.Contains("does not know", await RefusedAsync(session, new OverlayEditOperation("paint")), StringComparison.Ordinal);
        Assert.Contains("one level", await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.RemoveTile, Paths: ["0", "2/0"])), StringComparison.Ordinal);

        // A design the renderer does not draw is not taken either.
        _renderer.Refuses = "The picture is broken.";
        Assert.Equal("The picture is broken.", await RefusedAsync(session, Place("0", 8, 8, 200, 80)));
        _renderer.Refuses = null;
        Assert.True((await EditAsync(session, Place("0", 8, 8, 200, 80))).Dirty);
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
        Assert.Null(Editor.Design(first.Id));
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
        var first = Editor.Design(session.Id)!.TemplateJson;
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
        Assert.Equal(first, Editor.Design(session.Id)!.TemplateJson);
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

        private OverlayPreviewLayout Layout(int count) =>
            new(1, 1, 1, new OverlayPreviewBounds(0, 0, 1, 1), Tiles ?? [.. Enumerable.Repeat(new OverlayPreviewBounds(0, 0, 100, 40), count)], null);
    }
}
