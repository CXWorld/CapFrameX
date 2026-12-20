using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.Shared.Tests.Overlay;

// Several tiles at once, containers, groups of readings and the tiles of other designs.
public sealed partial class OverlayEditorTests
{
    private static OverlayEditOperation On(string op, params string[] paths) => new(op, Paths: paths);

    private static OverlayEditOperation MoveTo(string parent, OverlayFrameDto? frame, bool copy, params string[] paths) =>
        new(OverlayEditOperations.MoveTile, Paths: paths, Frame: frame, Copy: copy, Parent: parent);

    private static IEnumerable<OverlayFrameDto> Frames(IEnumerable<OverlayEditorTileDto> tiles) => tiles.Select(tile => tile.Frame);

    [WithEditorFact]
    public async Task Several_tiles_move_as_one_and_are_caught_as_one()
    {
        var session = await OpenAsync(Canvas());

        // The box around the two upper tiles is 408 x 80. Its lower edge is caught by the container at 96.
        var request = new OverlaySnapRequest("1", OverlayGestures.Move, new(3, 18, 408, 80), Paths: ["0", "1"]);
        var landing = (await Editor.SnapAsync(session.Id, request)).Value!;
        Assert.Equal(new OverlayFrameDto(0, 16, 408, 80), landing.Frame);
        Assert.NotEmpty(landing.Guides);

        // The tiles that are moved do not catch themselves, but a copy of them.
        Assert.Equal(new OverlayFrameDto(8, 0, 408, 80), (await Editor.SnapAsync(session.Id, request with { Frame = new(7, 2, 408, 80), Free = true })).Value!.Frame);

        var moved = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.PlaceTile, Paths: ["1", "0"], Frame: new(16, 16, 408, 80)));
        Assert.Equal([new(16, 16, 200, 80), new(224, 16, 200, 80)], Frames(moved.Tiles.Take(2)));

        // The one named last is the one whose fields are shown.
        Assert.Equal(["1", "0"], moved.Selection);

        // Copies lie above all others in the order of the tiles, and the design grows with them.
        var copied = await EditAsync(moved, new OverlayEditOperation(OverlayEditOperations.PlaceTile, Paths: ["1", "0"], Frame: new(16, 224, 408, 80), Copy: true));
        Assert.Equal(["left", "right", "box", "left", "right"], Labels(copied));
        Assert.Equal([new(16, 224, 200, 80), new(224, 224, 200, 80)], Frames(copied.Tiles.Skip(3)));
        Assert.Equal(["4", "3"], copied.Selection);
        Assert.Equal(304, copied.Document.CanvasHeight);

        Assert.Contains("one level", await RefusedAsync(copied, On(OverlayEditOperations.PlaceIntoContainer, "0", "2/1")), StringComparison.Ordinal);
        Assert.Equal(OverlayEditorStatus.Refused, (await Editor.SnapAsync(session.Id, request with { Gesture = OverlayGestures.Width })).Status);
    }

    [WithEditorFact]
    public async Task Tiles_go_into_a_container_around_them_where_they_are()
    {
        var session = await OpenAsync(Canvas());
        var grouped = await EditAsync(session, On(OverlayEditOperations.PlaceIntoContainer, "1", "0"));

        Assert.Equal(["Container", "box"], Labels(grouped));
        Assert.Equal(["0"], grouped.Selection);
        Assert.Equal(new OverlayFrameDto(0, 0, 408, 80), grouped.Tiles[0].Frame);
        Assert.Equal(session.Tiles.Take(2).Select(tile => tile.Bounds), grouped.Tiles[0].Children.Select(tile => tile.Bounds));

        // Trimmed, a container ends where its tiles do, and they stay where they were.
        var trimmed = await EditAsync(grouped, new OverlayEditOperation(OverlayEditOperations.TrimContainer, "1"));
        Assert.Equal(new OverlayFrameDto(0, 96, 244, 64), trimmed.Tiles[1].Frame);
        Assert.Equal(grouped.Tiles[1].Children.Select(tile => tile.Bounds), trimmed.Tiles[1].Children.Select(tile => tile.Bounds));

        Assert.Equal("This tile is no container.", await RefusedAsync(trimmed, new OverlayEditOperation(OverlayEditOperations.TrimContainer, "0/1")));

        var locked = await EditAsync(trimmed, Update("1", "locked", true));
        Assert.Equal("Unlock the selected tiles first.", await RefusedAsync(locked, On(OverlayEditOperations.PlaceIntoContainer, "0", "1")));
    }

    [WithEditorFact]
    public async Task The_frame_of_a_container_alone_ends_at_its_tiles()
    {
        var session = await OpenAsync(Canvas());
        var request = new OverlaySnapRequest("2", OverlayGestures.Width, new(0, 96, 100, 120), Free: true, KeepContents: true);

        // Its tiles reach to 220 and it has a padding of 12 on either side.
        Assert.Equal(new OverlayFrameDto(0, 96, 244, 120), (await Editor.SnapAsync(session.Id, request)).Value!.Frame);

        var resized = await EditAsync(session, Place("2", 0, 96, 320, 120) with { KeepContents = true });
        Assert.Equal(new OverlayFrameDto(0, 96, 320, 120), resized.Tiles[2].Frame);
        Assert.Equal(Frames(session.Tiles[2].Children), Frames(resized.Tiles[2].Children));

        Assert.Contains("clip", await RefusedAsync(resized, Update("2", "frameWidth", 200) with { KeepContents = true }), StringComparison.Ordinal);

        // It is a choice for the one edit: the next one scales again.
        Assert.NotEqual(Frames(session.Tiles[2].Children), Frames((await EditAsync(resized, Update("2", "frameWidth", 200))).Tiles[2].Children));
    }

    [WithEditorFact]
    public async Task Tiles_go_into_a_container_and_out_of_it()
    {
        var session = await OpenAsync(Canvas());

        // Over the container the tile is as large as there is room, 96 high, and caught by the tiles in there.
        var request = new OverlaySnapRequest("1", OverlayGestures.Move, new(237, 3, 200, 80), Parent: "2");
        var landing = (await Editor.SnapAsync(session.Id, request)).Value!;
        Assert.Equal(new OverlayFrameDto(184, 0, 200, 80), landing.Frame);
        Assert.NotEmpty(landing.Guides);

        var inside = await EditAsync(session, MoveTo("2", landing.Frame, false, "1"));
        Assert.Equal(["1/2"], inside.Selection);
        Assert.Equal(landing.Frame, inside.Tiles[1].Children[2].Frame);

        // There it lies on the container, without a background and spacing of its own.
        Assert.Equal(("#00000000", 0), (inside.Tiles[1].Children[2].Fields.GetProperty("backgroundColor").GetString(), inside.Tiles[1].Children[2].Fields.GetProperty("padding").GetDouble()));

        // Out of it they keep their place in the picture, as far as the grid lets them: the first one lay at 12, 108.
        var outside = await EditAsync(inside, MoveTo("", null, false, "1/0", "1/2"));
        Assert.Equal(["2", "3"], outside.Selection);
        Assert.Equal([new(16, 112, 100, 40), new(200, 112, 200, 80)], outside.Tiles.Skip(2).Select(tile => tile.Bounds));
        Assert.Equal(["second"], outside.Tiles[1].Children.Select(tile => tile.Fields.GetProperty("label").GetString()));

        // As a copy the tile stays as well, and one without room in there is refused.
        var copied = await EditAsync(outside, MoveTo("1", null, true, "0"));
        Assert.Equal((4, 2), (copied.Tiles.Count, copied.Tiles[1].Children.Count));
        Assert.Contains("There is no room for them in this container, which is 384 × 96 inside.", await RefusedAsync(copied, MoveTo("1", null, false, "0", "3")), StringComparison.Ordinal);

        Assert.Equal("A container cannot go into itself.", await RefusedAsync(copied, MoveTo("1", null, false, "1")));
        Assert.Equal("It is there already.", await RefusedAsync(copied, MoveTo("", null, false, "1")));
        Assert.Equal("Only a container holds tiles.", await RefusedAsync(copied, MoveTo("3", null, false, "0")));

        var locked = await EditAsync(copied, Update("1", "locked", true));
        Assert.Equal("The container is locked.", await RefusedAsync(locked, MoveTo("1", null, false, "0")));
    }

    [WithEditorFact]
    public async Task A_group_says_how_its_bars_lie_and_takes_other_readings()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), AddTo("", "group", "role:cpu-loads"));
        var group = session.Tiles[3].Group!;

        Assert.Equal(new OverlayEditorReadingDto("role:cpu-loads", "CPU core / thread loads"), group.Readings);
        Assert.Equal(["P C1 T1", "P C1 T2", "E C2"], group.Members.Select(member => member.Label));

        // Each sort of core begins a row, as many beside each other as there are P-cores: one.
        Assert.Equal((1, 3), (group.Bars!.Columns, group.Bars.Rows));
        Assert.Contains("groupByCoreType", session.Tiles[3].Editable);

        // One row: three bars beside each other, as wide as the tile lets them be.
        session = await EditAsync(session, Update("3", "groupByCoreType", false), Update("3", "groupRows", 1));
        group = session.Tiles[3].Group!;
        Assert.Equal((3, 1, false), (group.Bars!.Columns, group.Bars.Rows, group.CanFit));
        Assert.Contains("row count", await RefusedAsync(session, Update("3", "groupRows", 9)), StringComparison.Ordinal);

        // The P-cores alone keep the row, and the tile their name.
        session = await EditAsync(session, Update("3", "groupKey", "role:cpu-loads|P"));
        group = session.Tiles[3].Group!;
        Assert.Equal("CPU core / thread loads, P-cores", group.Readings.Name);
        Assert.Equal(["role:cpu-loads|P/1", "role:cpu-loads|P/2"], group.Members.Select(member => member.Key));
        Assert.Equal((2, 1), (group.Bars!.Columns, group.Bars.Rows));
        Assert.Contains("role:cpu-loads|P/2", (await Editor.DesignAsync(session.Id))!.Keys);

        session = await EditAsync(session, Update("3", "groupKey", "role:cpu-clocks"));
        Assert.Equal(("MHz", 6000d), (Field(session, "3", "unit"), session.Tiles[3].Fields.GetProperty("maximum").GetDouble()));

        // Numbers in columns, then a heatmap: each has its own fields.
        session = await EditAsync(session, Update("3", "groupDisplay", "metric"), Update("3", "groupColumns", 1));
        Assert.Null(session.Tiles[3].Group!.Bars);
        Assert.DoesNotContain("groupRows", session.Tiles[3].Editable);
        Assert.Contains("groupColumns", session.Tiles[3].Editable);
        session = await EditAsync(session, Update("3", "groupDisplay", "heatmap"), Update("3", "groupWindowSeconds", 60));
        Assert.Contains("avg:60:role:cpu-clocks/1", (await Editor.DesignAsync(session.Id))!.Keys);
        Assert.Equal("A group cannot be shown as 'pie'.", await RefusedAsync(session, Update("3", "groupDisplay", "pie")));
        Assert.Equal("This PC has no group of readings 'role:gpu-fans'.", await RefusedAsync(session, Update("3", "groupKey", "role:gpu-fans")));
    }

    [WithEditorFact]
    public async Task The_readings_of_a_group_are_chosen_and_named()
    {
        static OverlayEditOperation Members(params OverlayGroupMemberChangeDto[] members) => new(OverlayEditOperations.UpdateGroupMembers, "3", Members: members);
        static OverlayEditOperation Whole(string op) => new(op, "3");

        var session = await EditAsync(await OpenAsync(Canvas()), AddTo("", "group", "role:cpu-loads"));
        IEnumerable<string> Written() => session.Tiles[3].Group!.Members.Select(member => member.Shown ? member.Label : "-");

        session = await EditAsync(session, Members(new(0, Shown: false), new(2, Label: "  efficient ")));
        Assert.Equal(["-", "P C1 T2", "efficient"], Written());
        Assert.DoesNotContain("role:cpu-loads/1", (await Editor.DesignAsync(session.Id))!.Keys);

        Assert.Equal("Keep at least one reading selected in this group.", await RefusedAsync(session, Members(new(1, Shown: false), new(2, Shown: false))));
        Assert.Equal("The group has no reading 4.", await RefusedAsync(session, Members(new OverlayGroupMemberChangeDto(3, Shown: true))));
        Assert.Equal("This tile is no group of readings.", await RefusedAsync(session, new OverlayEditOperation(OverlayEditOperations.ShowGroupMembers, "0")));

        session = await EditAsync(session, Whole(OverlayEditOperations.NumberGroupMembers));
        Assert.Equal(["-", "1", "2"], Written());
        session = await EditAsync(session, Whole(OverlayEditOperations.ShowGroupMembers), Whole(OverlayEditOperations.ResetGroupMemberLabels));
        Assert.Equal(["P C1 T1", "P C1 T2", "E C2"], Written());

        // A file with other cores has those of this processor once it is opened, under the labels they were given.
        session = await EditAsync(session, Update("3", "groupKey", "role:cpu-clocks"), Members(new OverlayGroupMemberChangeDto(0, Label: "first")));
        var other = _profiles.Get((await Saved(session)).ProfileId).Profile!.Design.GetRawText().Replace("role:cpu-clocks/2", "role:cpu-clocks/7", StringComparison.Ordinal);
        Assert.Contains("role:cpu-clocks/7", other, StringComparison.Ordinal);
        session = await OpenAsync(other);
        Assert.Equal(["role:cpu-clocks/1 first", "role:cpu-clocks/2 C2"], session.Tiles[3].Group!.Members.Select(member => $"{member.Key} {member.Label}"));

        // So there is nothing left for this to bring.
        session = await EditAsync(session, Whole(OverlayEditOperations.RefreshGroupMembers));
        Assert.Equal(["role:cpu-clocks/1 first", "role:cpu-clocks/2 C2"], session.Tiles[3].Group!.Members.Select(member => $"{member.Key} {member.Label}"));
    }

    private async Task<OverlayEditorDto> Saved(OverlayEditorDto session) => (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Value!;

    [WithEditorFact]
    public async Task A_group_is_fitted_to_what_it_shows()
    {
        var session = await EditAsync(
            await OpenAsync(Canvas()),
            AddTo("", "group", "role:cpu-clocks", new(0, 240, 400, 200)),
            Update("3", "groupDisplay", "metric"));

        Assert.True(session.Tiles[3].Group!.CanFit);

        var fitted = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.FitGroupToContent, "3"));
        Assert.True(fitted.Tiles[3].Frame.Height < 200);

        var bars = await EditAsync(fitted, Update("3", "groupDisplay", "bar"), Update("3", "groupBarHeight", 12));
        Assert.Equal(12, bars.Tiles[3].Group!.Bars!.Height);
        Assert.Contains("a size of their own", await RefusedAsync(bars, new OverlayEditOperation(OverlayEditOperations.FitGroupToContent, "3")), StringComparison.Ordinal);
    }

    [WithEditorFact]
    public async Task The_tiles_of_another_overlay_are_added_below_with_their_look()
    {
        // A flow design with another text colour: its tiles get the places the renderer says.
        var other = JsonNode.Parse(Design(canvas: false, $"{Tile(null, null, null, null, "one")}, {Tile(null, null, null, null, "two")}"))!;
        other["theme"]!["subtext"] = "#112233FF";
        other["theme"]!["text"] = "#112233FF";
        _renderer.Tiles = [new(0, 0, 250, 60), new(258, 0, 250, 60)];

        var id = Save(other.ToJsonString());
        var contents = await Editor.ContentsAsync(id);
        Assert.Equal(["one", "two"], contents.Value!.Tiles.Select(tile => tile.Fields.GetProperty("label").GetString()));

        _renderer.Tiles = null;
        var session = await OpenAsync(Canvas());
        _renderer.Tiles = [new(0, 0, 250, 60), new(258, 0, 250, 60)];
        var brought = await Editor.EditAsync(session.Id, new OverlayEditRequest(session.Revision, [new(OverlayEditOperations.MergeProfile, Profile: id, Parts: [1])]));
        Assert.True(brought.Status == OverlayEditorStatus.Ok, brought.Error);

        var merged = brought.Value!;
        Assert.Equal(["left", "right", "box", "two"], Labels(merged));
        Assert.Equal(["3"], merged.Selection);
        Assert.Equal(new OverlayFrameDto(0, 224, 250, 60), merged.Tiles[3].Frame);
        Assert.Equal("#112233FF", Field(merged, "3", "valueColor"));

        // All of a shipped one, and one step back.
        var all = await EditAsync(merged, new OverlayEditOperation(OverlayEditOperations.MergeProfile, Profile: "Scoreboard"));
        Assert.True(all.Selection.Count > 0 && all.Tiles.Count == 4 + all.Selection.Count);
        Assert.Equal(4, (await Editor.StepAsync(all.Id, all.Revision, forward: false)).Value!.Tiles.Count);

        var refused = await Editor.EditAsync(session.Id, new OverlayEditRequest(all.Revision + 1, [new(OverlayEditOperations.MergeProfile, Profile: "nothing")]));
        Assert.Equal((OverlayEditorStatus.Refused, "There is no overlay 'nothing'."), (refused.Status, refused.Error));
        refused = await Editor.EditAsync(session.Id, new OverlayEditRequest(all.Revision + 1, [new(OverlayEditOperations.MergeProfile, Profile: id, Parts: [7])]));
        Assert.Equal((OverlayEditorStatus.Refused, "The other overlay has no such tile."), (refused.Status, refused.Error));
        Assert.Equal(OverlayEditorStatus.NotFound, (await Editor.ContentsAsync("nothing")).Status);
    }
}
