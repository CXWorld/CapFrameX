using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Shared.Tests.Capture;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>The user's designs as files: what is kept, what is refused, and that 1.x can still read them.</summary>
public sealed class OverlayProfilesTests : IDisposable
{
    private const string Aqualine = "AQUALINE-GeForce-RTX";

    private static readonly string Shipped = Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName);

    private readonly TemporaryFolder _folder = new();
    private readonly RecordingEvents _events = new();
    private readonly OverlayProfiles _profiles;

    public OverlayProfilesTests() => _profiles = Open();

    public void Dispose() => _folder.Dispose();

    private OverlayProfiles Open() => new(_folder, new OverlayPresets(Shipped), _events);

    private string FileOf(string id) => Path.Combine(_profiles.Folder, id + ".json");

    private static JsonElement Design(string name = "Mine", string key = "fps") => JsonSerializer.SerializeToElement(new
    {
        version = 1,
        name,
        anchor = "top_right",
        root = new { type = "panel", children = new[] { new { type = "metric", key } } },
    });

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private OverlayProfileDto Created(string? name = null, JsonElement? design = null, string? copyOf = null)
    {
        var outcome = _profiles.Create(new CreateOverlayProfileRequest(name, design ?? (copyOf is null ? Design() : null), copyOf));

        Assert.True(outcome.IsSuccess, outcome.Error);

        return outcome.Profile!;
    }

    [Fact]
    public void Without_a_profile_there_is_no_folder_either()
    {
        Assert.Empty(_profiles.All);
        Assert.False(Directory.Exists(_profiles.Folder));
    }

    [Fact]
    public void A_design_is_saved_as_it_came_and_is_there_after_a_restart()
    {
        var text = """
            { "version": 1,  "name": "Mine", "scale": 1.50, "note": "Gr\u00fcn",
              "root": { "type": "panel", "children": [ { "type": "metric", "key": "metric/OnlineAverage" } ] } }
            """.ReplaceLineEndings("\n");

        var profile = Created(design: Json(text));

        Assert.Equal(("Mine", "Mine"), (profile.Id, profile.Name));
        Assert.Equal(text, File.ReadAllText(FileOf("Mine")));

        var after = Open();
        Assert.Equal(("Mine", profile.Revision), (after.All.Single().Id, after.All.Single().Revision));
        Assert.Equal(["metric/OnlineAverage"], after.Find("Mine")!.Keys);
    }

    /// <summary>1.x compares an import with what it would export itself: one member of ours and it refuses the file.</summary>
    [Theory]
    [InlineData(Aqualine)]
    [InlineData("Capture-Session")]
    [InlineData("Anime-Lunar")]
    public void A_copy_of_a_shipped_design_differs_from_it_by_its_name_alone(string preset)
    {
        var original = JsonNode.Parse(File.ReadAllText(Path.Combine(Shipped, preset + ".json")))!.AsObject();
        var copy = Created("Grün & 日本語", copyOf: preset);
        var saved = JsonNode.Parse(File.ReadAllText(FileOf(copy.Id)))!.AsObject();

        Assert.Equal("Grün & 日本語", (string)saved["name"]!);
        original["name"] = "Grün & 日本語";
        Assert.True(JsonNode.DeepEquals(original, saved));
        Assert.Equal("Gr-n", copy.Id);
    }

    [Fact]
    public void A_file_copied_into_the_folder_is_a_profile_and_one_that_is_no_design_is_not()
    {
        Created();
        File.WriteAllText(FileOf("From a friend"), Design("Theirs").GetRawText(), new UTF8Encoding(true));
        File.WriteAllText(FileOf("broken"), "{ \"version\": ");
        File.WriteAllText(FileOf("list"), "[]");
        File.WriteAllText(FileOf("huge"), new string(' ', OverlayProfiles.MaximumDesignBytes) + Design().GetRawText());

        Assert.Equal(["Mine", "Theirs"], _profiles.All.Select(profile => profile.Name));
        Assert.Equal("Theirs", _profiles.Get("From a friend").Profile!.Design.GetProperty("name").GetString());
        Assert.NotNull(_profiles.Find("From a friend"));
        Assert.Equal(OverlayProfileStatus.NotFound, _profiles.Get("broken").Status);
        Assert.Null(_profiles.Find("broken"));
    }

    [Theory]
    [InlineData("../OverlaySelection")]
    [InlineData("..\\OverlaySelection")]
    [InlineData("C:/Windows/win")]
    [InlineData("")]
    public void An_id_is_a_name_of_the_list_and_never_a_path(string id)
    {
        Created();
        File.WriteAllText(Path.Combine(_folder.ConfigurationDirectory, "OverlaySelection.json"), Design().GetRawText());

        Assert.Null(_profiles.Find(id));
        Assert.Equal(OverlayProfileStatus.NotFound, _profiles.Get(id).Status);
        Assert.Equal(OverlayProfileStatus.NotFound, _profiles.Delete(id).Status);
        Assert.Equal(OverlayProfileStatus.NotFound, _profiles.Update(id, new UpdateOverlayProfileRequest("x")).Status);
        Assert.True(File.Exists(Path.Combine(_folder.ConfigurationDirectory, "OverlaySelection.json")));
    }

    [Fact]
    public void The_file_is_named_after_the_profile_and_collides_with_none()
    {
        // Two letters of one name, a name without any, a device of Windows, and a shipped design's id.
        Assert.Equal("My-overlay", Created("My overlay!").Id);
        Assert.Equal("my-OVERLAY-2", Created("my (OVERLAY)").Id);
        Assert.Equal("Overlay", Created("日本語").Id);
        Assert.Equal("Overlay-2", Created("con").Id);
        Assert.Equal(Aqualine + "-2", Created("AQUALINE - GeForce RTX").Id);
        Assert.Equal(60, Created(new string('x', OverlayProfiles.NameLength)).Id.Length);
    }

    [Fact]
    public void A_name_is_taken_once_unless_nobody_chose_it()
    {
        Created("Mine");

        Assert.Equal(OverlayProfileStatus.Conflict, _profiles.Create(new CreateOverlayProfileRequest("mine ", Design())).Status);
        Assert.Equal("Mine (2)", Created().Name);
        Assert.Equal("Mine (3)", Created(copyOf: "Mine").Name);
        Assert.Equal(3, _profiles.All.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a\nb")]
    public void A_name_1x_would_refuse_is_refused(string name) =>
        Assert.Equal(OverlayProfileStatus.Invalid, _profiles.Create(new CreateOverlayProfileRequest(name, Design())).Status);

    [Fact]
    public void What_is_no_design_is_refused_and_leaves_nothing_behind()
    {
        Assert.Equal(OverlayProfileStatus.Invalid, _profiles.Create(new CreateOverlayProfileRequest("x")).Status);
        Assert.Equal(OverlayProfileStatus.Invalid, _profiles.Create(new CreateOverlayProfileRequest("x", Design(), Aqualine)).Status);
        Assert.Equal(OverlayProfileStatus.NotFound, _profiles.Create(new CreateOverlayProfileRequest("x", CopyOf: "nothing")).Status);

        foreach (var text in new[] { "null", "7", "[]", "{}", """{"version":1,"root":7}""" })
        {
            Assert.Equal(OverlayProfileStatus.Invalid, _profiles.Create(new CreateOverlayProfileRequest("x", Json(text))).Status);
        }

        var large = Json("{\"version\":1,\"root\":{\"type\":\"panel\"},\"x\":\"" + new string('x', OverlayProfiles.MaximumDesignBytes) + "\"}");
        Assert.Contains("1 MB", _profiles.Create(new CreateOverlayProfileRequest("x", large)).Error);

        Assert.Empty(_profiles.All);
        Assert.Empty(_events.Events);
    }

    [Fact]
    public void A_profile_is_renamed_and_redrawn_under_the_id_it_has()
    {
        var first = Created();
        var renamed = _profiles.Update("Mine", new UpdateOverlayProfileRequest("Yours")).Profile!;

        Assert.Equal(("Mine", "Yours"), (renamed.Id, renamed.Name));
        Assert.Equal("fps", renamed.Design.GetProperty("root").GetProperty("children")[0].GetProperty("key").GetString());
        Assert.NotEqual(first.Revision, renamed.Revision);

        // A design alone brings its own name; with a name it takes that.
        Assert.Equal("Other", _profiles.Update("Mine", new UpdateOverlayProfileRequest(Design: Design("Other", "cpuLoad"))).Profile!.Name);
        Assert.Equal(["cpuLoad"], _profiles.Find("Mine")!.Keys);
        Assert.Equal("Third", _profiles.Update("Mine", new UpdateOverlayProfileRequest("Third", Design("Other"))).Profile!.Name);

        // Nothing named is nothing changed.
        var same = _profiles.Update("Mine", new UpdateOverlayProfileRequest()).Profile!;
        Assert.Equal(_profiles.All.Single().Revision, same.Revision);

        Assert.Equal(
            [("Mine", "created"), ("Mine", "updated"), ("Mine", "updated"), ("Mine", "updated")],
            _events.Events
                .Where(entry => entry.Type == BridgeEventTypes.OverlayProfilesChanged)
                .Select(entry => (OverlayProfilesChangedDto)entry.Payload!)
                .Select(change => (change.Id, change.Change)));
    }

    [Fact]
    public void A_change_from_an_old_revision_is_refused()
    {
        var first = Created();
        File.WriteAllText(FileOf("Mine"), Design("Mine", "cpuTemp").GetRawText());

        var refused = _profiles.Update("Mine", new UpdateOverlayProfileRequest("Yours", ExpectedRevision: first.Revision));

        Assert.Equal(OverlayProfileStatus.Conflict, refused.Status);
        Assert.Equal(["cpuTemp"], _profiles.Find("Mine")!.Keys);
        Assert.True(_profiles.Update("Mine", new UpdateOverlayProfileRequest("Yours", ExpectedRevision: _profiles.All.Single().Revision)).IsSuccess);
    }

    [Fact]
    public void A_change_from_outside_is_seen_also_where_the_files_time_does_not_show_it()
    {
        // As long as before, within the same tick of the file system's clock. The time to come keeps the file as new as it is just after
        // it was written, however long this test takes.
        var id = Created().Id;
        var time = DateTime.UtcNow.AddHours(1);
        File.SetLastWriteTimeUtc(FileOf(id), time);
        var before = _profiles.All.Single();

        File.WriteAllText(FileOf(id), File.ReadAllText(FileOf(id)).Replace("Mine", "Ours", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(FileOf(id), time);

        var after = _profiles.All.Single();
        Assert.Equal((id, "Ours"), (after.Id, after.Name));
        Assert.NotEqual(before.Revision, after.Revision);
        Assert.Equal(OverlayProfileStatus.Conflict, _profiles.Update(id, new UpdateOverlayProfileRequest("New", ExpectedRevision: before.Revision)).Status);
        Assert.True(_profiles.Update(id, new UpdateOverlayProfileRequest("New", ExpectedRevision: after.Revision)).IsSuccess);
    }

    [Fact]
    public void A_deleted_profile_is_gone_and_the_others_stay()
    {
        Created("One");
        Created("Two");

        Assert.True(_profiles.Delete("One").IsSuccess);
        Assert.Equal(["Two"], _profiles.All.Select(profile => profile.Id));
        Assert.Equal(OverlayProfileStatus.NotFound, _profiles.Delete("One").Status);
        Assert.Equal(["Two.json"], Directory.GetFiles(_profiles.Folder).Select(Path.GetFileName));
    }

    [Fact]
    public void A_design_written_anew_for_its_name_has_the_line_ends_of_1x_and_may_not_grow_past_its_limit()
    {
        Created();
        _profiles.Update("Mine", new UpdateOverlayProfileRequest("Yours"));

        var written = File.ReadAllText(FileOf("Mine"));
        Assert.Contains("\r\n", written, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', written.Replace("\r\n", "", StringComparison.Ordinal));

        // In one line it fits. With a line for each number it would be a file nobody reads any more.
        var large = Json("{\"version\":1,\"name\":\"Long\",\"root\":{\"type\":\"panel\"},\"x\":[0" + string.Concat(Enumerable.Repeat(",0", 300_000)) + "]}");
        Created(design: large);

        Assert.Contains("1 MB", _profiles.Update("Long", new UpdateOverlayProfileRequest("Longer")).Error, StringComparison.Ordinal);
        Assert.Contains("1 MB", _profiles.Create(new CreateOverlayProfileRequest("Longer", large)).Error, StringComparison.Ordinal);
        Assert.Equal(["Long", "Yours"], _profiles.All.Select(profile => profile.Name));
    }

    [Fact]
    public void A_folder_that_cannot_be_written_is_said_and_not_thrown()
    {
        Directory.CreateDirectory(_folder.ConfigurationDirectory);
        File.WriteAllText(_profiles.Folder, "a file where the folder should be");

        var outcome = _profiles.Create(new CreateOverlayProfileRequest("x", Design()));

        Assert.Equal(OverlayProfileStatus.Failed, outcome.Status);
        Assert.NotNull(outcome.Error);
        Assert.Empty(_profiles.All);
    }

    [Theory]
    [InlineData("{ damaged")]
    [InlineData("null")]
    [InlineData("[]")]
    public void A_damaged_selection_is_none(string text)
    {
        var selection = new OverlaySelection(_folder);
        Assert.Equal(new SelectedOverlay(null), selection.Read());

        selection.Write(new SelectedOverlay("Mine", false));
        Assert.Equal(new SelectedOverlay("Mine", false), new OverlaySelection(_folder).Read());

        File.WriteAllText(Path.Combine(_folder.ConfigurationDirectory, OverlaySelection.FileName), text);
        Assert.Equal(new SelectedOverlay(null), selection.Read());
    }
}
