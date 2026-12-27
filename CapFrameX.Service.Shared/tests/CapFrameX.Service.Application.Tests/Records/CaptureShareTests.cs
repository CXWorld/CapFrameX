using System.IO.Compression;
using System.Text;
using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Records;
using Session = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Application.Tests.Records;

/// <summary>Captures from one user to another: what one library writes, another reads, and what comes from a stranger does no harm.</summary>
public sealed class CaptureShareTests : IAsyncLifetime
{
    private Library _here = null!;
    private Library _there = null!;

    public async Task InitializeAsync()
    {
        _here = await Library.CreateAsync(services => services.AddCapFrameXComparisons());
        _there = await Library.CreateAsync(services => services.AddCapFrameXComparisons());
    }

    public async Task DisposeAsync()
    {
        await _here.DisposeAsync();
        await _there.DisposeAsync();
    }

    private static async Task<byte[]> ShareAsync(Library library, ShareRequest request) => await library.WithAsync<CaptureShare, byte[]>(async share =>
    {
        using var file = new MemoryStream();
        await share.WriteAsync(await share.FindAsync(request), request, "2.0.1.2", file);

        return file.ToArray();
    });

    private static Task<SharedFileDto> LookAsync(Library library, byte[] file) =>
        library.WithAsync<CaptureShare, SharedFileDto>(share => share.LookAsync(new MemoryStream(file)));

    private static Task<SharedImportDto> ImportAsync(Library library, byte[] file, int[]? chosen = null, bool withComparison = true) =>
        library.WithAsync<CaptureShare, SharedImportDto>(share => share.ImportAsync(new MemoryStream(file), chosen, withComparison));

    private static Task<ComparisonSetDto> SetAsync(Library library, Guid id) =>
        library.WithAsync<ComparisonSets, ComparisonSetDto>(async sets => (await sets.GetAsync(id)).Value!);

    private async Task<List<Session>> ThreeAsync()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            await _here.ImportAsync(_here.Write(name, folder: _here.Elsewhere));
        }

        return await _here.RecordsAsync();
    }

    private static byte[] Archive(params (string Name, string Text)[] files)
    {
        using var file = new MemoryStream();

        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                using var content = archive.CreateEntry(name).Open();
                content.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return file.ToArray();
    }

    [Fact]
    public async Task Captures_and_their_comparison_arrive_in_another_library()
    {
        await _here.ImportAsync(_here.Write("rich", HeldCaptureTests.Rich(), _here.Elsewhere));
        var records = await ThreeAsync();
        var (a, b) = (records[0], records[1]);
        var file = await ShareAsync(_here, new ShareRequest(
            [records[3].Id],
            " Two drivers\t",
            "First line\r\nand another\u0007",
            new CreateComparisonSetRequest(
                "Drivers",
                [new(b.Id, "new", "B"), new(a.Id, "old"), new(Guid.NewGuid(), "gone")],
                "a note",
                new ComparisonOptionsDto(["average"], "comment", Baseline: a.Id, Tab: "variances", RangeStart: 1, RangeEnd: 2))));

        var seen = await LookAsync(_there, file);

        Assert.Equal(("Two drivers", "First line\nand another", "CapFrameX 2.0.1.2"), (seen.Title, seen.Note, seen.CreatedBy));
        Assert.InRange(seen.CreatedAt!.Value, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(new SharedComparisonDto("Drivers", "a note", 2), seen.Comparison);
        Assert.Equal(3, seen.Captures.Count);
        Assert.All(seen.Captures, capture => Assert.True(capture is { Problem: null, RecordId: null, FrameCount: > 0, AverageFps: > 0, Sparkline.Count: > 0 }));
        Assert.Contains(seen.Captures, capture => capture is { File: "a.json", GameName: "a", Processor: "Ryzen 9 9950X", Gpu: "RTX 5090", RunCount: 1 });
        Assert.Empty(await _there.RecordsAsync());

        var done = await ImportAsync(_there, file);

        Assert.Equal((3, 0, 0), (done.Imported, done.AlreadyKnown, done.Failed));
        Assert.Empty(done.Errors);
        Assert.Equal(3, done.RecordIds.Count);
        var arrived = (await _there.RecordsAsync()).ToDictionary(record => record.Hash!);
        Assert.Equal(new[] { a.Hash, b.Hash, records[3].Hash }.Order(), arrived.Keys.Order());
        Assert.Equal((a.CreatedAt, a.AverageFps, a.FrameCount), (arrived[a.Hash!].CreatedAt, arrived[a.Hash!].AverageFps, arrived[a.Hash!].FrameCount));
        Assert.Equal([new RecordsChangedDto(3, 0, 0)], _there.Events.Of<RecordsChangedDto>());

        // The same capture with everything in it, and no trace of a folder of the other PC.
        Assert.All(arrived.Values, record => Assert.True(record is { ImportedFrom: null, SourceFilePath: null }));

        var set = await SetAsync(_there, done.ComparisonId!.Value);
        Assert.Equal(("Drivers", "a note", "Drivers"), (set.Name, set.Description, done.ComparisonName));
        Assert.Equal([(arrived[b.Hash!].Id, "new", "B"), (arrived[a.Hash!].Id, "old", null)], set.Items.Select(item => (item.RecordId, item.Label, item.Caption)));
        Assert.Equal((arrived[a.Hash!].Id, "variances", 1d, "comment"), (set.Options.Baseline, set.Options.Tab, set.Options.RangeStart, set.Options.LabelFirst));
    }

    [Fact]
    public async Task Nothing_of_a_capture_gets_lost_on_the_way()
    {
        var path = _here.Write("rich", HeldCaptureTests.Rich(), _here.Elsewhere);
        await _here.ImportAsync(path);

        await ImportAsync(_there, await ShareAsync(_here, new ShareRequest([(await _here.TheRecordAsync()).Id])));

        var there = await _there.TheRecordAsync();
        HeldCaptureTests.AssertSame(
            new RecordFileReader().Parse(File.ReadAllText(path)).Session!, StoredRecordFactory.Rebuild(there, [.. there.Runs.OrderBy(run => run.RunIndex)]));
    }

    [Fact]
    public async Task What_is_there_already_is_said_and_not_stored_twice()
    {
        var records = await ThreeAsync();
        var file = await ShareAsync(_here, new ShareRequest(Comparison: new CreateComparisonSetRequest("Mine", [.. records.Select(record => new ComparisonSetItemRequest(record.Id))])));
        var first = await ImportAsync(_there, file, [1]);
        Assert.Equal((1, 0), (first.Imported, first.AlreadyKnown));

        var seen = await LookAsync(_there, file);
        Assert.Equal([null, first.RecordIds[0], null], seen.Captures.Select(capture => capture.RecordId));

        var second = await ImportAsync(_there, file);
        Assert.Equal((2, 1, 3), (second.Imported, second.AlreadyKnown, (await _there.RecordsAsync()).Count));
        Assert.Contains(first.RecordIds[0], second.RecordIds);

        // The first time it was about the one capture that was chosen.
        Assert.Single((await SetAsync(_there, first.ComparisonId!.Value)).Items);
        Assert.Equal(3, (await SetAsync(_there, second.ComparisonId!.Value)).Items.Count);
        Assert.Equal(("Mine", "Mine (2)"), (first.ComparisonName, second.ComparisonName));

        // One's own file changes nothing here.
        var own = await ImportAsync(_here, file, withComparison: false);
        Assert.Equal((0, 3), (own.Imported, own.AlreadyKnown));
        Assert.Null(own.ComparisonId);
    }

    [Fact]
    public async Task Files_of_1_x_and_an_export_are_opened_as_well()
    {
        var capture = CaptureFixture.Capture("Doom");

        foreach (var file in new[] { Encoding.UTF8.GetBytes(capture), [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("\r\n " + capture)], Archive(("a folder/x.JSON", capture), ("read me.txt", "hello")) })
        {
            var seen = await LookAsync(_there, file);

            Assert.Equal("Doom", Assert.Single(seen.Captures).GameName);
            Assert.Null(seen.Title);
            Assert.Null(seen.Comparison);
            Assert.Single((await ImportAsync(_there, file)).RecordIds);
        }

        Assert.Single(await _there.RecordsAsync());
    }

    [Theory]
    [InlineData("", "no file of CapFrameX")]
    [InlineData("MZ\u0090", "no file of CapFrameX")]
    [InlineData("PK\u0003\u0004 and then nothing", "damaged")]
    public async Task What_is_no_such_file_is_refused(string content, string said)
    {
        var refused = await Assert.ThrowsAsync<SharedFileException>(() => LookAsync(_there, Encoding.Latin1.GetBytes(content)));

        Assert.Contains(said, refused.Message);
        await Assert.ThrowsAsync<SharedFileException>(() => ImportAsync(_there, Encoding.Latin1.GetBytes(content)));
    }

    [Fact]
    public async Task A_file_that_broke_off_is_refused_as_a_whole()
    {
        var file = await ShareAsync(_here, new ShareRequest([.. (await ThreeAsync()).Select(record => record.Id)]));

        await Assert.ThrowsAsync<SharedFileException>(() => ImportAsync(_there, file[..^200]));
        Assert.Empty(await _there.RecordsAsync());
    }

    [Fact]
    public async Task One_of_a_later_version_and_one_without_captures_say_so()
    {
        var later = Archive(("a.json", CaptureFixture.Capture()), (SharedFile.AboutName, """{"format":2,"captures":[{}]}"""));

        Assert.Contains("later version", (await Assert.ThrowsAsync<SharedFileException>(() => LookAsync(_there, later))).Message);
        Assert.Contains("no captures", (await Assert.ThrowsAsync<SharedFileException>(() => LookAsync(_there, Archive(("a.txt", "x"))))).Message);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("null")]
    [InlineData("""{"title":5}""")]
    [InlineData("""{"title":" ","comparison":{"name":"x","items":[null]}}""")]
    [InlineData("""{"comparison":{"name":"x","items":[{"file":"../../Windows/x.json"}]}}""")]
    public async Task What_it_says_about_itself_need_not_make_sense(string about)
    {
        var file = Archive(("a.json", CaptureFixture.Capture()), (SharedFile.AboutName, about));
        var seen = await LookAsync(_there, file);

        Assert.Single(seen.Captures);
        Assert.Equal((null, null), (seen.Title, seen.Comparison));

        var done = await ImportAsync(_there, file);
        Assert.Equal((1, null), (done.Imported, done.ComparisonId));
    }

    [Fact]
    public async Task A_damaged_capture_does_not_keep_the_others_out()
    {
        var file = Archive(
            ("../../Startup/evil.json", CaptureFixture.Capture("one")),
            ("text.json", "[]"),
            ("empty.json", """{"Runs":[{"CaptureData":{"TimeInSeconds":[],"MsBetweenPresents":[]}}]}"""),
            (@"C:\Windows\two.json", CaptureFixture.Capture("two")),
            (SharedFile.AboutName, """{"comparison":{"name":"Both","options":{"metrics":["a","b","c","d"]},"items":[{"file":"../../startup/evil.json"},{"file":"text.json"}]}}"""));
        var seen = await LookAsync(_there, file);

        Assert.Equal([true, false, false, true], seen.Captures.Select(capture => capture.Problem is null));
        Assert.Equal(["The file is no capture, or it is damaged.", "The capture has no frames."], seen.Captures.Select(capture => capture.Problem).OfType<string>());

        var done = await ImportAsync(_there, file);

        Assert.Equal((2, 0, 2), (done.Imported, done.AlreadyKnown, done.Failed));
        Assert.Contains("text.json: The file is no capture, or it is damaged.", done.Errors);
        Assert.Contains(done.Errors, error => error.StartsWith("The comparison was not saved: ", StringComparison.Ordinal));
        Assert.Equal(["one", "two"], (await _there.RecordsAsync()).Select(record => record.GameName).Order());

        // No name in the file is a path here: nothing but the database was written.
        Assert.Empty(Directory.EnumerateFiles(_there.CaptureDirectory, "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(_there.Elsewhere, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_text_about_the_file_that_unpacks_to_gigabytes_is_not_read()
    {
        using var file = new MemoryStream();

        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var capture = archive.CreateEntry("a.json").Open())
            {
                capture.Write(Encoding.UTF8.GetBytes(CaptureFixture.Capture()));
            }

            using var about = archive.CreateEntry(SharedFile.AboutName).Open();
            about.Write("{\"title\":\""u8);

            for (var megabytes = 0; megabytes < 64; megabytes++)
            {
                about.Write(new byte[1024 * 1024]);
            }
        }

        Assert.InRange(file.Length, 1, 200_000);
        Assert.Null((await LookAsync(_there, file.ToArray())).Title);
    }

    [Fact]
    public async Task More_captures_than_anybody_hands_over_are_refused_before_one_is_read()
    {
        var file = Archive([.. Enumerable.Range(0, SharedFile.MostCaptures + 1).Select(number => ($"{number}.json", "{"))]);

        Assert.Contains("1001 captures", (await Assert.ThrowsAsync<SharedFileException>(() => LookAsync(_there, file))).Message);
    }

    [Theory]
    [InlineData("Two drivers", null, "Two drivers.capframex")]
    [InlineData(null, "A/B: 1 < 2?", "A-B- 1 - 2-.capframex")]
    [InlineData(null, null, "CapFrameX captures.capframex")]
    [InlineData("...", null, "CapFrameX captures.capframex")]
    [InlineData("..\\..\\x", null, "-..-x.capframex")]
    [InlineData("Größe\u0000 \u6e2c", null, "Größe \u6e2c.capframex")]
    public void The_file_is_called_what_it_is_about(string? title, string? comparison, string name) =>
        Assert.Equal(name, CaptureShare.FileNameOf(new ShareRequest(Title: title, Comparison: comparison is null ? null : new CreateComparisonSetRequest(comparison, []))));

    [Fact]
    public void A_long_title_makes_no_long_name() =>
        Assert.Equal(new string('x', 100) + ".capframex", CaptureShare.FileNameOf(new ShareRequest(Title: new string('x', 500))));
}
