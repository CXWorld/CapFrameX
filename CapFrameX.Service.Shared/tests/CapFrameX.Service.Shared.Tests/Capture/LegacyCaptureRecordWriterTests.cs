using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Records;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>A capture written as a 1.x record, read back by the reader the record index uses.</summary>
public sealed class LegacyCaptureRecordWriterTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cfx-writer-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static SessionRun Run(int frames, double ms)
    {
        var data = new SessionCaptureData(frames);

        for (var i = 0; i < frames; i++)
        {
            data.MsBetweenPresents[i] = ms;
            data.TimeInSeconds[i] = i * ms / 1000;
            data.PresentMode[i] = 3;
        }

        return new SessionRun { Hash = "H" + frames, PresentMonRuntime = "PresentMon 2.5.1", CaptureData = data };
    }

    [Theory]
    [InlineData(@"..\..\..\evil")]
    [InlineData("../../../evil")]
    [InlineData(@"\..\..\evil")]
    [InlineData(@"C:\Windows\evil")]
    [InlineData(@"x\..\..\..\evil")]
    [InlineData("game.exe:stream")]
    [InlineData("a<b>|c*\"d\n")]
    public async Task The_name_of_the_process_does_not_lead_out_of_the_folder(string processName)
    {
        // An aggregate is called after the process its first capture names, and that is a file from anywhere.
        var captures = Path.Combine(_folder, "one", "two", "three");
        var writer = new LegacyCaptureRecordWriter(new RecordIndexOptions { CaptureDirectory = captures }, new RecordFileWriter(), platform: new Programs(".exe"));

        var path = await writer.SaveAsync(new CaptureRecordRequest(processName, "A Game", [Run(200, 10)], DateTimeOffset.UtcNow));

        Assert.Equal(captures, Path.GetDirectoryName(Path.GetFullPath(path!)));
        Assert.Equal([path], Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
        Assert.Matches(@"^CapFrameX-[^\\/:*?""<>|]+\.exe-\d{4}-\d{2}-\d{2}T\d{6}\.json$", Path.GetFileName(path!));
    }

    [Fact]
    public async Task A_written_capture_is_a_record_the_index_reads()
    {
        var writer = new LegacyCaptureRecordWriter(new RecordIndexOptions { CaptureDirectory = _folder }, new RecordFileWriter(), platform: new Programs(".exe"));

        var path = await writer.SaveAsync(new CaptureRecordRequest("Game", "A Game", [Run(200, 10)], DateTimeOffset.UtcNow));

        Assert.NotNull(path);
        Assert.Matches(@"CapFrameX-Game\.exe-\d{4}-\d{2}-\d{2}T\d{6}\.json$", Path.GetFileName(path));

        var read = await new RecordFileReader().ReadAsync(path!);
        var session = read.Session!;
        Assert.Equal("Game.exe", session.Info.ProcessName);
        Assert.Equal("A Game", session.Info.GameName);
        Assert.Equal(200, Assert.Single(session.Runs).CaptureData.MsBetweenPresents.Length);

        // A second capture within the same second does not overwrite the first.
        var second = await writer.SaveAsync(new CaptureRecordRequest("Game", null, [Run(100, 10)], DateTimeOffset.UtcNow));
        Assert.NotEqual(path, second);
    }

    [Fact]
    public async Task A_record_says_whether_the_game_warped_its_frames()
    {
        var writer = new LegacyCaptureRecordWriter(new RecordIndexOptions { CaptureDirectory = _folder }, new RecordFileWriter());
        var source = new FrameSourceInfo("PresentMon", "2.6.1", FrameMetrics.FrameWarp);

        var warped = await Written(true, false, null);
        Assert.Equal("Mixed", warped.Info.FrameWarpStatus);
        Assert.Equal([true, false, null], Assert.Single(warped.Runs).CaptureData.FrameWarpDetected);

        var unknown = await Written(null, null);
        Assert.Null(unknown.Info.FrameWarpStatus);
        Assert.Empty(Assert.Single(unknown.Runs).CaptureData.FrameWarpDetected);

        async Task<ISession> Written(params bool?[] frames)
        {
            var run = CaptureSessionBuilder.BuildRun(
                [.. frames.Select((detected, index) => new FrameSample { TimeInSeconds = index / 100d, MsBetweenPresents = 10, FrameWarpDetected = detected })],
                source);
            var path = await writer.SaveAsync(new CaptureRecordRequest("Game", null, [run], DateTimeOffset.UtcNow));

            return (await new RecordFileReader().ReadAsync(path!)).Session!;
        }
    }

    [Theory]
    [InlineData("Vulkan", "FIFO", "Vulkan", "FIFO")]
    [InlineData("DXGI", "Hardware: Independent Flip", "DXGI", "Fullscreen Optimized or Borderless")]
    [InlineData("DXGI", "Unknown", "DXGI", null)]
    [InlineData(null, null, "FakeMon 1.0", null)]
    public async Task A_record_says_what_drew_the_game_and_how_it_was_presented(string? runtime, string? mode, string api, string? presentation)
    {
        var writer = new LegacyCaptureRecordWriter(new RecordIndexOptions { CaptureDirectory = _folder }, new RecordFileWriter());
        FrameSample[] frames =
        [
            .. Enumerable.Range(0, 5).Select(index => new FrameSample { TimeInSeconds = index / 100d, MsBetweenPresents = 10, Runtime = runtime, PresentMode = mode }),
            new FrameSample { TimeInSeconds = 0.05, MsBetweenPresents = 10, Runtime = "Other", PresentMode = "IMMEDIATE" },
        ];
        // The one frame of another kind decides only where the others say nothing.
        var told = runtime is null ? frames[..5] : frames;
        var run = CaptureSessionBuilder.BuildRun(told, new FrameSourceInfo("FakeMon", "1.0", FrameMetrics.None));
        var request = new CaptureRecordRequest(
            "Game", null, [run], DateTimeOffset.UtcNow,
            GraphicsApi: CaptureSessionBuilder.GraphicsApi(told), PresentationMode: CaptureSessionBuilder.PresentationMode(told));

        var info = (await new RecordFileReader().ReadAsync((await writer.SaveAsync(request))!)).Session!.Info;

        Assert.Equal((api, presentation), (info.ApiInfo, info.PresentationMode));

        // An aggregate of saved captures has their words.
        var together = (await new RecordFileReader().ReadAsync((await writer.SaveAsync(
            new CaptureRecordRequest("Game", null, [run, run], DateTimeOffset.UtcNow, System: info)))!)).Session!.Info;

        Assert.Equal((api, presentation), (together.ApiInfo, together.PresentationMode));
    }

    [Theory]
    [InlineData(".exe", "Game", "Game.exe")]
    [InlineData(".exe", "Game.exe", "Game.exe")]
    [InlineData("", "vkcube", "vkcube")]
    [InlineData("", "Game.exe", "Game.exe")]
    public async Task The_process_is_named_as_its_platform_names_programs(string extension, string reported, string recorded)
    {
        // Windows: game.exe, as in every 1.x record. Linux: a native game has no extension to add,
        // and a game running through Proton keeps the .exe it was reported with.
        var writer = new LegacyCaptureRecordWriter(
            new RecordIndexOptions { CaptureDirectory = _folder },
            new RecordFileWriter(),
            platform: new Programs(extension));

        var path = await writer.SaveAsync(new CaptureRecordRequest(reported, null, [Run(50, 10)], DateTimeOffset.UtcNow));

        Assert.StartsWith($"CapFrameX-{recorded}-", Path.GetFileName(path), StringComparison.Ordinal);
        Assert.Equal(recorded, (await new RecordFileReader().ReadAsync(path!)).Session!.Info.ProcessName);
    }

    [Fact]
    public void Several_runs_are_chained_on_one_timeline_without_touching_the_originals()
    {
        var writer = new LegacyCaptureRecordWriter(new RecordIndexOptions { CaptureDirectory = _folder }, new RecordFileWriter(), platform: new Programs(".exe"));
        var first = Run(100, 10);
        var second = Run(100, 10);

        var session = writer.Build(new CaptureRecordRequest("Game", null, [first, second], DateTimeOffset.UtcNow));

        Assert.Equal(2, session.Runs.Count);
        Assert.Equal(1.0, session.Runs[1].CaptureData.TimeInSeconds[0], 6);
        Assert.Equal(0, second.CaptureData.TimeInSeconds[0]);
    }

    /// <summary>A platform that only says which extension its programs carry.</summary>
    private sealed class Programs(string extension) : IPlatformInfo
    {
        public string Id => "testos";

        public string Description => "Test OS";

        public string Architecture => "Test64";

        public string ExecutableExtension => extension;
    }
}
