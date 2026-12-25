using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Session = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Application.Tests.Records;

/// <summary>
/// Records that pointed at a file and have taken its capture in: that a capture stays one record, that the folder has no say in it any
/// more, and that the user can do everything with it he could before.
/// </summary>
public sealed class HeldCaptureTests : IAsyncLifetime
{
    private Library _library = null!;

    public async Task InitializeAsync() => _library = await Library.CreateAsync();

    public async Task DisposeAsync() => await _library.DisposeAsync();

    [Fact]
    public async Task A_record_that_points_at_its_file_takes_the_capture_in_and_stays_the_same_record()
    {
        var path = _library.Write("one");
        await _library.ScanAsync();
        var before = await _library.TheRecordAsync();

        var outcome = await _library.ImportAsync(path);

        Assert.Equal(RecordImportStatus.TakenIn, outcome.Status);
        var after = await _library.TheRecordAsync();
        Assert.Equal((before.Id, before.SuiteId, before.Hash), (after.Id, after.SuiteId, after.Hash));
        Assert.Null(after.SourceFilePath);
        Assert.Equal(path, after.ImportedFrom);
        Assert.True(StoredRecordFactory.HasCapture(after.Runs));
    }

    [Fact]
    public async Task The_file_is_read_and_nothing_else()
    {
        var path = _library.Write("one");
        var (bytes, time) = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        await _library.ScanAsync();

        // Whoever wrote, renamed or deleted would be refused.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(RecordImportStatus.TakenIn, (await _library.ImportAsync(path)).Status);
            await _library.ScanAsync();
        }

        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(time, File.GetLastWriteTimeUtc(path));
        Assert.Equal([path], Directory.GetFiles(_library.CaptureDirectory));
    }

    [Fact]
    public async Task What_comes_back_is_the_capture_the_file_held()
    {
        var path = _library.Write("one", Rich());

        await _library.ImportAsync(path);

        AssertSame(Parsed(path), Rebuilt(await _library.TheRecordAsync()));
    }

    [Theory]
    [InlineData("""{"MeasureTime":[0.25,0.5],"CpuUsage":[30,40],"GpuTemp":[60,61]}""", "SensorData")]
    [InlineData("""{"/cpu/0/load/0":{"Name":"CPU Total","Type":"Load","Values":[30.0,40.0]}}""", "SensorData2")]
    [InlineData("""{"Description":null,"MeasureTime":[0.25]}""", "SensorData")]
    [InlineData("{}", "SensorData2")]
    public async Task Both_forms_of_sensor_data_come_back_as_what_they_were(string sensors, string property)
    {
        var path = _library.Write("one", CaptureFixture.Capture().Replace("\"SampleTime\": 10,", $"\"SampleTime\": 10, \"{property}\": {sensors},", StringComparison.Ordinal));

        await _library.ImportAsync(path);

        AssertSame(Parsed(path), Rebuilt(await _library.TheRecordAsync()));
    }

    [Fact]
    public async Task What_the_models_parser_takes_and_JSON_does_not_is_kept_too()
    {
        // A bare NaN, a comma too many, a comment.
        var path = _library.Write("one", CaptureFixture.Capture().ReplaceLineEndings("\n")
            .Replace("[16.6, 16.7, 16.5],\n", "[16.6, NaN, 16.5,], // measured\n", StringComparison.Ordinal));
        Assert.Contains("NaN", File.ReadAllText(path), StringComparison.Ordinal);

        Assert.Equal(RecordImportStatus.Added, (await _library.ImportAsync(path)).Status);

        AssertSame(Parsed(path), Rebuilt(await _library.TheRecordAsync()));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("1e999")]
    [InlineData("\"Infinity\"")]
    public async Task A_frame_time_that_is_no_number_ends_neither_the_scan_nor_the_import(string value)
    {
        var path = _library.Write("odd", CaptureFixture.Capture("odd").Replace("[16.6, 16.7, 16.5]", $"[16.6, {value}, 16.5]", StringComparison.Ordinal));
        _library.Write("one");

        Assert.Equal(2, (await _library.ScanAsync()).Added);
        Assert.Equal(RecordImportStatus.TakenIn, (await _library.ImportAsync(path)).Status);
    }

    [Fact]
    public async Task What_this_version_does_not_know_about_the_PC_is_kept()
    {
        var path = _library.Write("one", CaptureFixture.Capture().Replace("\"OS\":", "\"NeuralEngine\": \"On\", \"OS\":", StringComparison.Ordinal));

        await _library.ImportAsync(path);

        Assert.Contains("\"NeuralEngine\": \"On\"", (await _library.TheRecordAsync()).InfoJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_scan_leaves_a_taken_in_file_unread()
    {
        var path = _library.Write("one");
        await _library.ScanAsync();
        await _library.ImportAsync(path);

        // Nobody else gets at its contents, so a scan that tried would report it as unreadable.
        using var closed = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var result = await _library.ScanAsync();

        Assert.Equal(default, result);
        Assert.Null((await _library.TheRecordAsync()).SourceFilePath);
    }

    [Fact]
    public async Task A_record_outlives_its_file()
    {
        var path = _library.Write("one");
        await _library.ScanAsync();
        await _library.ImportAsync(path);

        File.Delete(path);

        Assert.True((await _library.ScanAsync()).IsEmpty);
        Assert.Equal("one", Rebuilt(await _library.TheRecordAsync()).Info.GameName);
    }

    [Fact]
    public async Task A_record_outlives_the_whole_folder()
    {
        await _library.ImportAsync(_library.Write("one"));

        Directory.Delete(_library.CaptureDirectory, recursive: true);

        Assert.True((await _library.ScanAsync()).IsEmpty);
        await _library.TheRecordAsync();
    }

    [Fact]
    public async Task A_file_that_is_moved_gives_the_record_its_new_name_and_no_second_one()
    {
        var path = _library.Write("one");
        await _library.ImportAsync(path);
        var moved = Path.Combine(_library.CaptureDirectory, "Archive", "renamed.json");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);

        File.Move(path, moved);
        var result = await _library.ScanAsync();

        Assert.True(result.IsEmpty);
        Assert.Equal(moved, (await _library.TheRecordAsync()).ImportedFrom);
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task A_file_that_is_corrected_outside_changes_nothing_in_the_database()
    {
        // The capture is the same, and the record has the user's own corrections: whose should win is not for a file to say.
        var content = CaptureFixture.Capture("one");
        var path = _library.Write("one", content);
        await _library.ImportAsync(path);

        File.WriteAllText(path, content.Replace("\"GameName\": \"one\"", "\"GameName\": \"another\"", StringComparison.Ordinal));
        var first = await _library.ScanAsync();

        Assert.True(first.IsEmpty);
        Assert.Equal("one", (await _library.TheRecordAsync()).GameName);
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task A_file_that_becomes_another_capture_is_a_record_of_its_own()
    {
        var path = _library.Write("one");
        await _library.ImportAsync(path);

        File.WriteAllText(path, CaptureFixture.Capture("two"));
        var result = await _library.ScanAsync();

        Assert.Equal(1, result.Added);
        var records = await _library.RecordsAsync();
        Assert.Equal(["one", "two"], records.Select(record => record.GameName).Order());
        Assert.Equal(path, records.Single(record => record.GameName == "two").SourceFilePath);
    }

    [Fact]
    public async Task A_capture_without_an_identity_is_taken_in_once()
    {
        // Its file is all there is to tell it by.
        var content = System.Text.RegularExpressions.Regex.Replace(CaptureFixture.Capture("one"), "^  \"Hash\": .*$", string.Empty, System.Text.RegularExpressions.RegexOptions.Multiline);
        var path = _library.Write("one", content);
        await _library.ScanAsync();
        Assert.Null((await _library.TheRecordAsync()).Hash);

        Assert.Equal(RecordImportStatus.TakenIn, (await _library.ImportAsync(path)).Status);
        Assert.Equal(RecordImportStatus.AlreadyKnown, (await _library.ImportAsync(path)).Status);

        File.WriteAllText(path, content + "\n");
        Assert.True((await _library.ScanAsync()).IsEmpty);
        await _library.TheRecordAsync();
    }

    [Fact]
    public async Task A_copy_from_elsewhere_has_the_record_take_its_own_file_in()
    {
        var content = CaptureFixture.Capture("one");
        var own = _library.Write("own", content.Replace("\"GameName\": \"one\"", "\"GameName\": \"corrected\"", StringComparison.Ordinal));
        await _library.ScanAsync();

        var outcome = await _library.ImportAsync(_library.Write("copy", content, _library.Elsewhere));

        Assert.Equal(RecordImportStatus.TakenIn, outcome.Status);
        var record = await _library.TheRecordAsync();
        Assert.Equal(("corrected", own, null), (record.GameName, record.ImportedFrom, record.SourceFilePath));
        Assert.Contains("corrected", record.InfoJson, StringComparison.Ordinal);
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task A_copy_from_elsewhere_stands_in_for_a_file_that_is_gone()
    {
        var content = CaptureFixture.Capture("one");
        var own = _library.Write("own", content);
        await _library.ScanAsync();
        File.Delete(own);

        var outcome = await _library.ImportAsync(_library.Write("copy", content, _library.Elsewhere));

        Assert.Equal(RecordImportStatus.TakenIn, outcome.Status);
        Assert.True(StoredRecordFactory.HasCapture((await _library.TheRecordAsync()).Runs));
        Assert.True((await _library.ScanAsync()).IsEmpty);
    }

    [Fact]
    public async Task A_copy_is_not_lost_where_the_records_own_file_has_become_another_capture()
    {
        var content = CaptureFixture.Capture("one");
        var own = _library.Write("own", content);
        await _library.ScanAsync();
        File.WriteAllText(own, CaptureFixture.Capture("two"));

        // The record has become "two", so "one" is a new one.
        Assert.Equal(RecordImportStatus.Added, (await _library.ImportAsync(_library.Write("copy", content, _library.Elsewhere))).Status);

        var records = await _library.RecordsAsync();
        Assert.Equal(["one", "two"], records.Select(record => record.GameName).Order());
        Assert.All(records, record => Assert.Null(record.SourceFilePath));
    }

    [Fact]
    public async Task A_copy_is_not_lost_where_the_records_own_file_has_become_a_capture_that_is_there()
    {
        var (one, two) = (CaptureFixture.Capture("one"), CaptureFixture.Capture("two"));
        await _library.ImportAsync(_library.Write("two", two, _library.Elsewhere));
        var own = _library.Write("own", one);
        await _library.ScanAsync();
        File.WriteAllText(own, two);

        var outcome = await _library.ImportAsync(_library.Write("copy", one, _library.Elsewhere));

        Assert.Equal(RecordImportStatus.TakenIn, outcome.Status);
        var records = await _library.RecordsAsync();
        Assert.Equal(["one", "two"], records.Select(record => record.GameName).Order());
        Assert.All(records, record => Assert.True(StoredRecordFactory.HasCapture(record.Runs)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_copy_in_the_folder_is_listed_when_the_records_own_file_becomes_another_capture(bool taken)
    {
        // The scan has found the copy and left it out, because the capture was in the list.
        var content = CaptureFixture.Capture("one");
        var own = _library.Write("a own", content);
        var copy = _library.Write("b copy", content);
        await _library.ScanAsync();
        Assert.Equal(own, (await _library.TheRecordAsync()).SourceFilePath);

        File.WriteAllText(own, CaptureFixture.Capture("two"));

        if (taken)
        {
            Assert.Equal(RecordImportStatus.TakenIn, (await _library.ImportAsync(own)).Status);
        }

        await _library.ScanAsync();

        var records = await _library.RecordsAsync();
        Assert.Equal(["two", "one"], records.Select(record => record.GameName));
        Assert.Equal(copy, records[1].SourceFilePath);
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task A_capture_whose_file_was_moved_for_another_one_stays_in_the_list()
    {
        var own = _library.Write("a own", CaptureFixture.Capture("one"));
        await _library.ScanAsync();
        var moved = Path.Combine(_library.CaptureDirectory, "b moved.json");

        // Between two scans: the first is where the second was looked for.
        File.Move(own, moved);
        File.WriteAllText(own, CaptureFixture.Capture("two"));
        await _library.ScanAsync();

        var records = await _library.RecordsAsync();
        Assert.Equal(["two", "one"], records.Select(record => record.GameName));
        Assert.Equal([own, moved], records.Select(record => record.SourceFilePath));
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task What_an_earlier_import_left_out_is_filled_in()
    {
        // Records imported before the row kept what the capture says about itself.
        var path = _library.Write("one");
        await _library.ImportAsync(path);
        await _library.WithAsync<CapFrameXDbContext, int>(context =>
            context.Sessions.ExecuteUpdateAsync(record => record.SetProperty(row => row.InfoJson, (string?)null)));

        Assert.Equal(RecordImportStatus.AlreadyKnown, (await _library.ImportAsync(path)).Status);

        Assert.NotNull((await _library.TheRecordAsync()).InfoJson);
    }

    [Fact]
    public async Task A_file_that_is_no_capture_is_read_once_until_it_changes()
    {
        var path = _library.Write("notes", "{ \"this\": \"is not a capture\" }");
        Assert.Equal(1, (await _library.ScanAsync()).Failed);

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(default, await _library.ScanAsync());
        }

        File.WriteAllText(path, CaptureFixture.Capture());
        Assert.Equal(1, (await _library.ScanAsync()).Added);
    }

    [Fact]
    public async Task A_capture_without_frames_stays_a_file()
    {
        var path = _library.Write("one", System.Text.RegularExpressions.Regex.Replace(CaptureFixture.Capture("one"), "\\[[^\\[\\]{}]*\\]", "[]"));
        Assert.Equal(1, (await _library.ScanAsync()).Added);

        var outcome = await _library.ImportAsync(path);

        Assert.Equal((RecordImportStatus.Failed, "The capture has no frames."), (outcome.Status, outcome.Reason));
        Assert.Equal(path, (await _library.TheRecordAsync()).SourceFilePath);
        Assert.Empty(await _library.SourcesAsync());
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task A_file_somebody_else_has_open_is_tried_again()
    {
        var path = _library.Write("one");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(1, (await _library.ScanAsync()).Failed);
            Assert.Equal(RecordImportStatus.Failed, (await _library.ImportAsync(path)).Status);
        }

        Assert.Equal(1, (await _library.ScanAsync()).Added);
    }

    [Fact]
    public async Task A_record_is_corrected_in_the_database_and_its_file_left_alone()
    {
        var path = _library.Write("one");
        await _library.ImportAsync(path);
        var bytes = File.ReadAllBytes(path);
        var id = (await _library.TheRecordAsync()).Id;

        var change = await EditAsync(id, new RecordEdit(Comment: "new driver", Gpu: "RTX 6090", SystemRam: ""));

        Assert.Equal(RecordChangeStatus.Ok, change.Status);
        var record = await _library.TheRecordAsync();
        var info = Rebuilt(record).Info;
        Assert.Equal(("new driver", "RTX 6090", "", "one"), (info.Comment, info.GPU, info.SystemRam, info.GameName));
        Assert.Equal(("new driver", "RTX 6090"), (record.Comment, record.Gpu));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(RecordChangeStatus.Unchanged, (await EditAsync(id, new RecordEdit(Comment: "new driver"))).Status);
    }

    [Fact]
    public async Task A_correction_outlives_a_projection_that_is_done_again()
    {
        // The rounding of the list's numbers has changed, say. The records have no file a scan could read them from.
        await _library.ImportAsync(_library.Write("one"));
        var id = (await _library.TheRecordAsync()).Id;
        await EditAsync(id, new RecordEdit(GameName: "corrected"));
        await _library.WithAsync<CapFrameXDbContext, int>(context => context.Sessions.ExecuteUpdateAsync(record => record
            .SetProperty(row => row.IndexVersion, 0)
            .SetProperty(row => row.AverageFps, 1)));

        var result = await _library.ScanAsync();

        Assert.Equal(1, result.Updated);
        var record = await _library.TheRecordAsync();
        Assert.Equal(("corrected", RecordIndexPlanner.CurrentIndexVersion), (record.GameName, record.IndexVersion));
        Assert.True(record.AverageFps > 1);
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task The_numbers_of_the_list_follow_the_rounding_also_where_there_is_no_file()
    {
        var path = _library.Write("one");
        await _library.ImportAsync(path);
        File.Delete(path);
        await _library.Settings.ApplyAsync(new AppSettingsPatch(Analysis: new AnalysisSettingsPatch(FpsValuesRoundingDigits: 0)));

        await _library.ScanAsync();

        var average = (await _library.TheRecordAsync()).AverageFps!.Value;
        Assert.Equal(Math.Round(average), average);
    }

    [Fact]
    public async Task An_import_keeps_nothing_of_a_capture_in_memory()
    {
        // Each is megabytes, and there may be thousands.
        await _library.WithAsync<CapFrameXDbContext, bool>(async context =>
        {
            var importer = ActivatorUtilities.CreateInstance<RecordImporter>(_library.Services, context);

            await importer.ImportFileAsync(_library.Write("one"));
            Assert.Empty(context.ChangeTracker.Entries());
            await importer.ImportFileAsync(_library.Write("notes", "{}"));
            Assert.Empty(context.ChangeTracker.Entries());

            return true;
        });
    }

    [Fact]
    public async Task Deleting_moves_the_file_that_is_in_the_folder_to_the_trash()
    {
        // It would bring the record back with the next scan otherwise.
        var path = _library.Write("one");
        await _library.ImportAsync(path);

        Assert.Equal(RecordChangeStatus.Ok, (await DeleteAsync((await _library.TheRecordAsync()).Id)).Status);

        Assert.Equal([path], _library.Trash.Moved.Keys);
        Assert.Equal(default, await _library.ScanAsync());
        Assert.Empty(await _library.RecordsAsync());
    }

    [Fact]
    public async Task Deleting_a_capture_that_has_no_file_any_more_leaves_one_in_the_trash()
    {
        var path = _library.Write("one", Rich());
        await _library.ImportAsync(path);
        var before = Parsed(path);
        File.Delete(path);
        var id = (await _library.TheRecordAsync()).Id;
        await EditAsync(id, new RecordEdit(Comment: "corrected"));

        Assert.Equal(RecordChangeStatus.Ok, (await DeleteAsync(id)).Status);

        var (name, content) = Assert.Single(_library.Trash.Moved);
        Assert.Equal(path, name);
        var restored = new RecordFileReader().Parse(content).Session!;
        Assert.Equal("corrected", restored.Info.Comment);
        before.Info.Comment = "corrected";
        AssertSame(before, restored);
        Assert.Empty(Directory.GetFiles(_library.CaptureDirectory));

        // Restored from the trash it is a record again.
        File.WriteAllText(name, content);
        Assert.Equal(1, (await _library.ScanAsync()).Added);
    }

    [Fact]
    public async Task Deleting_leaves_a_file_outside_the_folder_where_it_is()
    {
        var path = _library.Write("one", folder: _library.Elsewhere);
        await _library.ImportAsync(path);

        await DeleteAsync((await _library.TheRecordAsync()).Id);

        Assert.True(File.Exists(path));
        Assert.Equal([Path.Combine(_library.CaptureDirectory, "one.json")], _library.Trash.Moved.Keys);
        Assert.Empty(await _library.RecordsAsync());
    }

    [Fact]
    public async Task Deleting_does_not_take_a_file_for_the_records_that_is_another_one_by_now()
    {
        var path = _library.Write("one");
        await _library.ImportAsync(path);
        File.WriteAllText(path, CaptureFixture.Capture("two"));

        await DeleteAsync((await _library.TheRecordAsync()).Id);

        Assert.Contains("\"two\"", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal([Path.Combine(_library.CaptureDirectory, "one-2.json")], _library.Trash.Moved.Keys);
    }

    [Fact]
    public async Task A_trash_that_refuses_keeps_the_record_and_leaves_nothing_behind()
    {
        var path = _library.Write("one");
        await _library.ImportAsync(path);
        File.Delete(path);
        _library.Trash.Refuses = true;

        Assert.Equal(RecordChangeStatus.NotRemovable, (await DeleteAsync((await _library.TheRecordAsync()).Id)).Status);

        await _library.TheRecordAsync();
        Assert.Empty(Directory.GetFiles(_library.CaptureDirectory));
    }

    [Theory]
    [InlineData(@"C:\captures\CapFrameX-game.exe-2026.json", "CapFrameX-game.exe-2026.json")]
    [InlineData("/home/user/one.JSON", "one.json")]
    [InlineData(@"C:\captures\..\..\Windows\System32\x.json", "x.json")]
    [InlineData("..", "Capture.json")]
    [InlineData("", "Capture.json")]
    [InlineData("a:b", "a_b.json")]
    [InlineData("Doom: Eternal?", "Doom_ Eternal_.json")]
    public void The_name_of_a_file_that_is_written_again_leads_nowhere(string origin, string name) =>
        Assert.Equal(name, LegacyCaptureRecordWriter.FileNameOf(origin));

    [Fact]
    public async Task The_comment_is_in_the_list_whether_a_record_points_or_holds()
    {
        var path = _library.Write("one", CaptureFixture.Capture().Replace("\"OS\":", "\"Comment\": \"ultra\", \"OS\":", StringComparison.Ordinal));

        await _library.ScanAsync();
        Assert.Equal("ultra", (await _library.TheRecordAsync()).Comment);

        await _library.ImportAsync(path);
        Assert.Equal("ultra", (await _library.TheRecordAsync()).Comment);
    }

    /// <summary>A capture with every part one can have, two runs of different length among them.</summary>
    internal static string Rich()
    {
        var capture = JsonConvert.DeserializeObject<Newtonsoft.Json.Linq.JObject>(
            CaptureFixture.Capture("Doom", runs: 2, pcLatency: true), new JsonSerializerSettings { DateParseHandling = DateParseHandling.None })!;
        var info = (Newtonsoft.Json.Linq.JObject)capture["Info"]!;
        info["Comment"] = "ultra, \"DLSS\" Q";
        info["ResizableBar"] = "Enabled";
        info["HAGS"] = "Disabled";
        info["DeviceName"] = "PC";
        info["GPUCount"] = "1";
        info["FrameWarpStatus"] = "On";
        info["ResolutionInfo"] = "3840x2160";

        var second = (Newtonsoft.Json.Linq.JObject)capture["Runs"]![1]!;
        second["Hash"] = "second";
        second["SampleTime"] = 7;
        second["RTSSFrameTimes"] = new Newtonsoft.Json.Linq.JArray(16.6, 16.7);
        second["PmdGpuPower"] = new Newtonsoft.Json.Linq.JArray(300.5, 301.25);
        second["PmdCpuPower"] = new Newtonsoft.Json.Linq.JArray(90, 91);
        second["PmdSystemPower"] = new Newtonsoft.Json.Linq.JArray(500);
        second["SensorData2"] = Newtonsoft.Json.Linq.JObject.Parse(
            """{"MeasureTime":{"Name":"MeasureTime","Type":"Time","Values":[0.25,0.5]},"/cpu/0/load/0":{"Name":"CPU Total","Type":"Load","Values":[30.0,40.5]}}""");

        return capture.ToString(Formatting.None);
    }

    private Task<RecordChange> EditAsync(Guid id, RecordEdit edit) => _library.WithAsync<RecordStore, RecordChange>(store => store.EditAsync(id, edit));

    private Task<RecordChange> DeleteAsync(Guid id) => _library.WithAsync<RecordStore, RecordChange>(store => store.DeleteAsync(id));

    private static ISession Parsed(string path) => new RecordFileReader().Parse(File.ReadAllText(path), path).Session!;

    private static ISession Rebuilt(Session record) => StoredRecordFactory.Rebuild(record, [.. record.Runs.OrderBy(run => run.RunIndex)]);

    /// <summary>In everything the model knows.</summary>
    internal static void AssertSame(ISession expected, ISession actual) =>
        Assert.Equal(JsonConvert.SerializeObject(expected, Formatting.Indented), JsonConvert.SerializeObject(actual, Formatting.Indented));
}
