using System.Text.Json;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.OverlayEditor;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Shared.Tests.Overlay;

// Unsaved edits over an end of the service.
public sealed partial class OverlayEditorTests
{
    private string Drafts => Path.Combine(_folder.ConfigurationDirectory, "OverlayDrafts");

    /// <summary>The editor of a service on the files of this test. The one before it is not told that it ends: a crash does not either.</summary>
    private ServiceProvider Service() => new ServiceCollection()
        .AddSingleton(Presets)
        .AddSingleton(_profiles)
        .AddSingleton<IAppPaths>(_folder)
        .AddSingleton<IBridgeEventPublisher>(_events)
        .AddSingleton<IOverlayPreviewRenderer>(_renderer)
        .AddSingleton(new OverlaySources(_ => Task.FromResult(OverlaySourcesTests.Sensors), () => FrameMetrics.None))
        .AddCapFrameXOverlayEditor()
        .BuildServiceProvider();

    private static async Task<OverlayEditorDto> EditAsync(IOverlayEditor editor, OverlayEditorDto session, string label)
    {
        var edited = await editor.EditAsync(session.Id, new OverlayEditRequest(session.Revision, [Update("0", "label", label)]));
        Assert.True(edited.Status == OverlayEditorStatus.Ok, edited.Error);

        return edited.Value!;
    }

    private static string? LabelOf(OverlayEditorDto session) => session.Tiles[0].Fields.GetProperty("label").GetString();

    [WithEditorFact]
    public async Task Unsaved_edits_outlive_the_service_under_the_id_the_page_knows()
    {
        var id = Save(Canvas());
        using var first = Service();
        var editor = first.GetRequiredService<IOverlayEditor>();
        var session = await EditAsync(editor, await EditAsync(editor, (await editor.OpenAsync(id)).Value!, "once"), "twice");

        Assert.Equal([id + ".json"], Directory.GetFiles(Drafts).Select(Path.GetFileName));

        using var second = Service();
        editor = second.GetRequiredService<IOverlayEditor>();

        // The page goes on: a picture of it, then the next edit on the revision it has.
        Assert.Contains("twice", (await editor.DesignAsync(session.Id))!.TemplateJson, StringComparison.Ordinal);
        Assert.Equal([new(session.Id, id, true)], await editor.ListAsync());

        var back = (await editor.OpenAsync(id)).Value!;
        Assert.Equal((session.Id, session.Revision, true, false, "twice"), (back.Id, back.Revision, back.Dirty, back.CanUndo, LabelOf(back)));

        var edited = await EditAsync(editor, back, "three times");
        Assert.True(edited.CanUndo);

        var saved = await editor.SaveAsync(edited.Id, new SaveOverlayEditorRequest(edited.Revision));
        Assert.True(saved.Status == OverlayEditorStatus.Ok, saved.Error);
        Assert.Contains("three times", _profiles.Get(id).Profile!.Design.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Drafts));

        using var third = Service();
        Assert.Empty(await third.GetRequiredService<IOverlayEditor>().ListAsync());
    }

    [WithEditorFact]
    public async Task Edits_taken_back_or_given_up_do_not_come_back()
    {
        var id = Save(Canvas());
        using var service = Service();
        var editor = service.GetRequiredService<IOverlayEditor>();
        var session = await EditAsync(editor, (await editor.OpenAsync(id)).Value!, "once");

        Assert.NotEmpty(Directory.GetFiles(Drafts));
        session = (await editor.StepAsync(session.Id, session.Revision, forward: false)).Value!;
        Assert.Empty(Directory.GetFiles(Drafts));

        session = (await editor.StepAsync(session.Id, session.Revision, forward: true)).Value!;
        Assert.NotEmpty(Directory.GetFiles(Drafts));

        // Also by a service that has not looked at them yet.
        using var next = Service();
        Assert.True(await next.GetRequiredService<IOverlayEditor>().CloseAsync(session.Id));
        Assert.Empty(Directory.GetFiles(Drafts));
    }

    [WithEditorFact]
    public async Task A_design_changed_while_the_service_was_away_is_not_written_over()
    {
        var id = Save(Canvas());
        using var first = Service();
        var editor = first.GetRequiredService<IOverlayEditor>();
        var session = await EditAsync(editor, (await editor.OpenAsync(id)).Value!, "edited");

        // By hand, in the folder.
        var file = Path.Combine(_profiles.Folder, id + ".json");
        var other = File.ReadAllText(file).Replace("right", "elsewhere", StringComparison.Ordinal);
        File.WriteAllText(file, other);

        using var second = Service();
        editor = second.GetRequiredService<IOverlayEditor>();
        Assert.Equal("edited", LabelOf((await editor.GetAsync(session.Id)).Value!));

        var refused = await editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision));
        Assert.Equal(OverlayEditorStatus.Conflict, refused.Status);
        Assert.Equal(other, File.ReadAllText(file));

        Assert.Equal(OverlayEditorStatus.Ok, (await editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision, Overwrite: true))).Status);
        Assert.Contains("edited", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [WithEditorFact]
    public async Task A_design_renamed_meanwhile_is_saved_under_its_new_name()
    {
        var id = Save(Canvas());
        using var first = Service();
        var editor = first.GetRequiredService<IOverlayEditor>();
        var session = await EditAsync(editor, (await editor.OpenAsync(id)).Value!, "edited");

        Assert.True(_profiles.Update(id, new UpdateOverlayProfileRequest("Renamed")).IsSuccess);

        using var second = Service();
        editor = second.GetRequiredService<IOverlayEditor>();
        var saved = await editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision));

        Assert.True(saved.Status == OverlayEditorStatus.Ok, saved.Error);
        Assert.Equal("Renamed", _profiles.Get(id).Profile!.Name);
        Assert.Contains("edited", _profiles.Get(id).Profile!.Design.GetRawText(), StringComparison.Ordinal);
    }

    [WithEditorFact]
    public async Task Edits_of_a_design_that_is_gone_go_and_a_damaged_file_stops_nothing()
    {
        string gone = Save(Canvas()), kept = Save(Canvas()), damaged = Save(Canvas());
        using var first = Service();
        var editor = first.GetRequiredService<IOverlayEditor>();

        foreach (var id in (string[])[gone, kept, damaged])
        {
            await EditAsync(editor, (await editor.OpenAsync(id)).Value!, "edited");
        }

        File.Delete(Path.Combine(_profiles.Folder, gone + ".json"));
        File.WriteAllText(Path.Combine(Drafts, damaged + ".json"), """{ "session": "x", "revision": 2,""");

        using var second = Service();
        Assert.Equal([kept], (await second.GetRequiredService<IOverlayEditor>().ListAsync()).Select(open => open.ProfileId));

        // It is said once and not with every start, and whoever wants to can still look into it.
        var aside = damaged + ".json.damaged";
        Assert.Equal(new[] { aside, kept + ".json" }.Order(StringComparer.Ordinal), Directory.GetFiles(Drafts).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // A profile that is deleted takes its edits along, also before anybody asked for them.
        using var third = Service();
        await third.GetRequiredService<IOverlayEditor>().ForgetAsync(kept);
        Assert.Equal([aside], Directory.GetFiles(Drafts).Select(Path.GetFileName));
    }

    /// <summary>The edits are a good design by themselves, whatever became of the file they were made from.</summary>
    [WithEditorFact]
    public async Task Edits_come_back_when_the_design_became_one_the_editor_does_not_open()
    {
        var id = Save(Canvas());
        using var first = Service();
        var editor = first.GetRequiredService<IOverlayEditor>();
        var session = await EditAsync(editor, (await editor.OpenAsync(id)).Value!, "edited");

        var file = Path.Combine(_profiles.Folder, id + ".json");
        var other = File.ReadAllText(file).Replace("\"marginX\": 24", "\"marginX\": 31", StringComparison.Ordinal);
        File.WriteAllText(file, other);

        using var second = Service();
        editor = second.GetRequiredService<IOverlayEditor>();
        Assert.Equal("edited", LabelOf((await editor.OpenAsync(id)).Value!));

        Assert.Equal(OverlayEditorStatus.Conflict, (await editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Status);
        Assert.Equal(other, File.ReadAllText(file));
        Assert.Equal(OverlayEditorStatus.Ok, (await editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision, Overwrite: true))).Status);
        Assert.Contains("edited", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Drafts));
    }

    [WithEditorFact]
    public async Task Saving_over_a_change_from_outside_works_also_where_the_files_time_does_not_show_it()
    {
        // As long as before, and with the time it had: within one tick of the file system's clock, or by a program that puts it back. Of an
        // older file the list does not learn that. Saving asks the file.
        foreach (var age in new[] { TimeSpan.Zero, TimeSpan.FromHours(1) })
        {
            var id = Save(Canvas());
            var file = Path.Combine(_profiles.Folder, id + ".json");
            var time = DateTime.UtcNow - age;
            File.SetLastWriteTimeUtc(file, time);
            var session = await EditAsync(Editor, (await Editor.OpenAsync(id)).Value!, "edited");

            File.WriteAllText(file, File.ReadAllText(file).Replace("\"marginX\": 24", "\"marginX\": 31", StringComparison.Ordinal));
            File.SetLastWriteTimeUtc(file, time);

            Assert.Equal(OverlayEditorStatus.Conflict, (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Status);
            Assert.Equal(OverlayEditorStatus.Ok, (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision, Overwrite: true))).Status);
        }
    }

    [WithEditorFact]
    public async Task Edits_the_editor_does_not_open_are_put_aside()
    {
        var id = Save(Canvas());
        using var first = Service();
        var editor = first.GetRequiredService<IOverlayEditor>();
        await EditAsync(editor, (await editor.OpenAsync(id)).Value!, "edited");

        var draft = Path.Combine(Drafts, id + ".json");
        File.WriteAllText(draft, File.ReadAllText(draft).Replace("cfx-grid", "cfx-other", StringComparison.Ordinal));

        using var second = Service();
        Assert.Empty(await second.GetRequiredService<IOverlayEditor>().ListAsync());
        Assert.Equal([id + ".json.damaged"], Directory.GetFiles(Drafts).Select(Path.GetFileName));

        // The design itself opens as ever.
        Assert.Equal(OverlayEditorStatus.Ok, (await second.GetRequiredService<IOverlayEditor>().OpenAsync(id)).Status);
    }

    [WithEditorFact]
    public async Task Edits_that_cannot_be_kept_are_made_all_the_same()
    {
        Directory.CreateDirectory(_folder.ConfigurationDirectory);
        File.WriteAllText(Drafts, "a file where the folder would be");

        using var service = Service();
        var editor = service.GetRequiredService<IOverlayEditor>();
        var session = await EditAsync(editor, (await editor.OpenAsync(Save(Canvas()))).Value!, "edited");

        Assert.Equal("edited", LabelOf(session));
    }
}
