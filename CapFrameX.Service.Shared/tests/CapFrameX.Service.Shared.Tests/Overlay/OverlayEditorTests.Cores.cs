using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.OverlayEditor;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Shared.Tests.Overlay;

// Groups of CPU cores: how many there are is up to the processor a design is shown on, and no file says it. That they are
// laid out as 1.x does it, tile by tile, is what EditorParity compares.
public sealed partial class OverlayEditorTests
{
    private const string Fusion = "RTX-50-Core-Ultra-FUSION-ARL";

    /// <summary>The group of these cores, and how many of them it shows.</summary>
    private static (OverlayEditorTileDto Tile, int Cores) Group(IEnumerable<OverlayEditorTileDto> tiles, string key) =>
        Every(tiles).Where(tile => tile.Group?.Readings.Key == key).Select(tile => (tile, tile.Group!.Members.Count(member => member.Shown))).First();

    private static IEnumerable<OverlayEditorTileDto> Every(IEnumerable<OverlayEditorTileDto> tiles) => tiles.SelectMany(tile => Every(tile.Children).Prepend(tile));

    [WithEditorFact]
    public void A_shipped_design_has_the_cores_of_any_processor()
    {
        var file = Presets.Read(Fusion)!;
        var small = Tiles(EditingSession.LayOut(file, Pc(eCores: 3).Sensors));
        var large = Tiles(EditingSession.LayOut(file, Pc(eCores: 24).Sensors));

        Assert.Equal((8, 16), (Group(Tiles(file), "role:cpu-loads|P").Cores, Group(Tiles(file), "role:cpu-loads|E").Cores));
        Assert.Equal((4, 3), (Group(small, "role:cpu-loads|P").Cores, Group(small, "role:cpu-loads|E").Cores));
        Assert.Equal((4, 24), (Group(large, "role:cpu-loads|P").Cores, Group(large, "role:cpu-loads|E").Cores));
        Assert.Equal(28, Group(Tiles(EditingSession.LayOut(Presets.Read("RTX-50-Ryzen-FUSION")!, Pc(eCores: 24).Sensors)), "role:cpu-loads").Cores);

        // Cores this processor has not, and a PC whose sensors nobody knows, leave the file's.
        var blueline = Presets.Read("BLUELINE-Core-9")!;
        Assert.Equal(4, Group(Tiles(EditingSession.LayOut(blueline, Pc().Sensors)), "role:cpu-loads|LPE").Cores);
        Assert.Same(blueline, EditingSession.LayOut(blueline, []));
    }

    [WithEditorFact]
    public async Task What_lies_below_a_group_makes_room_for_it()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), AddTo("", "group", "role:cpu-loads", new(0, 224, 400, 120)));
        session = await EditAsync(session, AddTo("", "metric", "fps", new(0, session.Tiles[3].Frame.Y + session.Tiles[3].Frame.Height, 200, 80)));
        var file = await SavedAsync(session);
        var (before, after) = (Tiles(file), Tiles(EditingSession.LayOut(file, Pc(eCores: 16).Sensors)));
        var more = after[3].Frame.Height - before[3].Frame.Height;

        Assert.True(more > 0);
        Assert.Equal(before[..3].Select(tile => tile.Frame), after[..3].Select(tile => tile.Frame));
        Assert.Equal(before[4].Frame with { Y = before[4].Frame.Y + more }, after[4].Frame);
    }

    /// <summary>
    /// 2.0 draws its cards as pictures, which do not grow with what lies on them. 1.x has no such design: there a group may grow
    /// out of whatever it lies on.
    /// </summary>
    [WithEditorFact]
    public void A_group_on_a_card_stays_in_it_whatever_the_processor()
    {
        var designs = Presets.All.Select(preset => Presets.Read(preset.Id)!).Where(EditingSession.NeedsCores).ToArray();
        Assert.Equal(11, designs.Length);

        foreach (var file in designs)
        {
            var before = Every(Tiles(file)).ToArray();

            foreach (var eCores in (int[])[2, 8, 16, 32, 60])
            {
                var sensors = Pc(eCores).Sensors;
                var text = EditingSession.LayOut(file, sensors);
                var after = Every(Tiles(text)).ToArray();

                Assert.Equal(before.Select(tile => tile.Bounds), after.Select(tile => tile.Bounds));
                Assert.Same(text, EditingSession.LayOut(text, sensors));

                foreach (var tile in after.Where(tile => tile.Group is not null))
                {
                    // Below an empty title, and a gap of 4 apart.
                    var bars = tile.Group!.Bars!;
                    Assert.True(bars.DrawnWidth >= 3, $"{bars.DrawnWidth} wide");
                    Assert.True((bars.Columns * (bars.DrawnWidth + 4)) - 4 <= tile.Frame.Width + .01);
                    Assert.True(22.2 + (bars.Rows * (bars.Height + 4)) - 4 <= tile.Frame.Height + .01);
                }

                // With as many cores as in the file everything is as in the file again.
                Assert.Equal(Bars(before), Bars(Every(Tiles(EditingSession.LayOut(text, AsIn(file)))).ToArray()));
            }
        }

        static IEnumerable<(double, double, int, int)> Bars(OverlayEditorTileDto[] tiles) =>
            tiles.Where(tile => tile.Group is not null).Select(tile => tile.Group!.Bars!).Select(bars => (Math.Round(bars.DrawnWidth, 6), Math.Round(bars.Height, 6), bars.Columns, bars.Rows));

        // The processor a design was drawn for.
        static SensorDescriptor[] AsIn(string file) =>
        [
            .. Every(Tiles(file)).Where(tile => tile.Group is not null)
                .SelectMany(tile => tile.Group!.Members.Select(_ => tile.Group.Readings.Key.Split('|') is [_, var type] ? " " + type : ""))
                .Select((type, index) => new SensorDescriptor($"/{index}", $"Core #{index + 1}{type}", "CPU", "%") { HardwareId = "cpu", HardwareKind = "cpu", Type = "load" }),
        ];
    }

    [WithEditorFact]
    public async Task Opening_a_design_shows_the_cores_of_this_PC_and_writes_nothing()
    {
        var id = Copy(Fusion);
        var file = _profiles.Get(id).Profile!;
        var session = (await Editor.OpenAsync(id)).Value!;

        // This PC has two P-threads and an E-core.
        Assert.Equal((2, 1), (Group(session.Tiles, "role:cpu-loads|P").Cores, Group(session.Tiles, "role:cpu-loads|E").Cores));
        Assert.False(session.Dirty);
        Assert.False(Directory.Exists(Drafts) && Directory.GetFiles(Drafts).Length > 0);

        // Nor does saving without an edit, or with one that was taken back.
        var edited = await EditAsync(session, Update("0", "label", "Edited"));
        var back = (await Editor.StepAsync(session.Id, edited.Revision, forward: false)).Value!;
        Assert.False(back.Dirty);

        var saved = (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(back.Revision))).Value!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(file.Design.GetRawText()), JsonNode.Parse(_profiles.Get(id).Profile!.Design.GetRawText())));

        // What is saved after an edit is still a design for any processor, and the file is what the editor shows.
        edited = await EditAsync(saved, Update("0", "label", "Edited"));
        await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(edited.Revision));
        var text = _profiles.Get(id).Profile!.Design.GetRawText();
        Assert.Contains("\"role:cpu-loads|E\"", text, StringComparison.Ordinal);
        Assert.Equal(16, Group(Tiles(EditingSession.LayOut(text, Pc(eCores: 16).Sensors)), "role:cpu-loads|E").Cores);
        Assert.Equal((await Editor.DesignAsync(session.Id))!.TemplateJson, OverlayDesign.Parse("saved", text).TemplateJson);
    }

    [WithEditorFact]
    public async Task Unsaved_edits_of_a_design_with_cores_come_back_as_they_were()
    {
        var id = Copy(Fusion);
        using var first = Service();
        var editor = first.GetRequiredService<IOverlayEditor>();
        var opened = (await editor.OpenAsync(id)).Value!;
        var edited = (await editor.EditAsync(opened.Id, new OverlayEditRequest(opened.Revision, [Update("0", "label", "Edited")]))).Value!;

        using var second = Service();
        editor = second.GetRequiredService<IOverlayEditor>();
        var back = (await editor.GetAsync(edited.Id)).Value!;
        Assert.Equal((edited.Revision, true), (back.Revision, back.Dirty));
        Assert.Equal(JsonSerializer.Serialize(edited.Tiles), JsonSerializer.Serialize(back.Tiles));

        // The profile is still the one the edits were made from, so saving them asks nothing.
        Assert.Equal(OverlayEditorStatus.Ok, (await editor.SaveAsync(back.Id, new SaveOverlayEditorRequest(back.Revision))).Status);
    }

    [WithEditorFact]
    public async Task What_was_done_to_the_cores_stays_with_those_of_the_same_name()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), new OverlayEditOperation(OverlayEditOperations.AddTile, string.Empty, Tile: new OverlayNewTileDto("group", "role:cpu-loads")));
        var path = session.Selection.Single();
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(0, Label: "Main"), new(1, Shown: false), new(2, Label: "Effi")]));
        var file = await SavedAsync(session);

        // On the PC it was made on nothing is laid out again, whatever the user made of the group.
        Assert.Same(file, EditingSession.LayOut(file, OverlaySourcesTests.Sensors));

        session = (await Editor.GetAsync(session.Id)).Value!;

        var members = Group(Tiles(EditingSession.LayOut(file, Pc().Sensors)), "role:cpu-loads").Tile.Group!.Members;
        Assert.Equal(
            [("Main", true), ("P C1 T2", false), ("P C2 T1", true), ("P C2 T2", true), ("E C3", true), ("E C4", true)],
            members.Select(member => (member.Label, member.Shown)));

        // A type of core that was hidden as a whole stays hidden, however many there are.
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(1, Shown: true), new(2, Shown: false)]));
        Assert.Equal(4, Group(Tiles(EditingSession.LayOut(await SavedAsync(session), Pc(eCores: 8).Sensors)), "role:cpu-loads").Cores);

        // Numbers stay numbers.
        session = (await Editor.GetAsync(session.Id)).Value!;
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(0, Label: "1"), new(1, Label: "2"), new(2, true, "3")]));
        Assert.Equal(["1", "2", "3", "4", "5", "6"], Group(Tiles(EditingSession.LayOut(await SavedAsync(session), Pc().Sensors)), "role:cpu-loads").Tile.Group!.Members.Select(member => member.Label));
    }

    [WithEditorFact]
    public async Task Tiles_of_another_design_bring_the_cores_of_this_PC()
    {
        var session = await EditAsync(await OpenAsync(Canvas()), new OverlayEditOperation(OverlayEditOperations.MergeProfile, Profile: Fusion));

        Assert.Equal((2, 1), (Group(session.Tiles, "role:cpu-loads|P").Cores, Group(session.Tiles, "role:cpu-loads|E").Cores));
        Assert.Equal(2, Group((await Editor.ContentsAsync(Fusion)).Value!.Tiles, "role:cpu-loads|P").Cores);
    }

    /// <summary>A shipped design, a profile, a template and a design of the page are shown as this PC has them, and as the editor shows them.</summary>
    [WithEditorFact]
    public async Task A_preview_shows_the_cores_of_this_PC()
    {
        var asked = 0;
        var designs = new OverlayShownDesigns(_ => Task.FromResult(asked++ < 0 ? [] : OverlaySourcesTests.Sensors), _services.GetRequiredService<IOverlayCoreLayout>());
        var previews = new OverlayPreviews(Presets, _profiles, new AnalysisSettings(), _renderer, editor: Editor, designs: designs);
        var id = Copy(Fusion);
        var opened = await Editor.OpenAsync(id);

        var edited = await DrawnAsync(new OverlayPreviewRequest(EditorId: opened.Value!.Id));
        Assert.Equal(0, asked);
        Assert.Contains("role:cpu-loads|E/1\"", edited, StringComparison.Ordinal);
        Assert.DoesNotContain("role:cpu-loads|E/2\"", edited, StringComparison.Ordinal);

        Assert.Equal(edited, await DrawnAsync(new OverlayPreviewRequest(ProfileId: id)));
        Assert.Equal(WithoutName(edited), WithoutName(await DrawnAsync(new OverlayPreviewRequest(ProfileId: Fusion))));
        Assert.Equal(edited, await DrawnAsync(new OverlayPreviewRequest(Design: _profiles.Get(id).Profile!.Design)));
        Assert.Equal(3, asked);

        // Nobody waits for the sensors for a design without groups of cores.
        Assert.DoesNotContain("role:", await DrawnAsync(new OverlayPreviewRequest(ProfileId: "AQUALINE-GeForce-RTX")), StringComparison.Ordinal);
        Assert.Equal(3, asked);

        foreach (var template in Editor.Templates)
        {
            Assert.DoesNotContain("role:cpu-loads/4\"", await DrawnAsync(new OverlayPreviewRequest(TemplateId: template.Id)), StringComparison.Ordinal);
        }

        // What begins with a template is the template, and none of this PC.
        Assert.Contains(Editor.Templates, template => Editor.TemplateAsync(template.Id).Result!.Json.Contains("role:cpu-loads/4\"", StringComparison.Ordinal));

        async Task<string> DrawnAsync(OverlayPreviewRequest request)
        {
            var drawn = await previews.RenderAsync(request);
            Assert.True(drawn.Status == OverlayPreviewStatus.Ok, drawn.Error);

            return _renderer.Scene!.TemplateJson;
        }

        static string WithoutName(string template)
        {
            var design = JsonNode.Parse(template)!.AsObject();
            design.Remove("name");

            return design.ToJsonString();
        }
    }
}
