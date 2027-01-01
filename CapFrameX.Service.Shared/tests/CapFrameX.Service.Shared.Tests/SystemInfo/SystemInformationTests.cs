using System.Runtime.CompilerServices;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Records;
using CapFrameX.Service.Shared.Tests.Capture;
using CapFrameX.Service.Shared.Tests.Overlay;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.SystemInfo;

/// <summary>
/// What is known of the PC: read once, in the background, with the first question; and a WMI that answers late, or never, keeps
/// neither a capture back nor loses it.
/// </summary>
public sealed class SystemInformationTests
{
    private static readonly SystemDescription Board = new()
    {
        Mainboard = "ASUS ROG MAXIMUS XI HERO", Memory = "32GB (2x16GB) 6000MT/s", OperatingSystem = "Microsoft Windows 11 Pro Build 26200",
    };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));

    private static SensorDescriptor Hardware(string kind, string name, string? driver = null, bool integrated = false) =>
        new($"/{name}/load/0", "Load", name, "%") { HardwareId = "/" + name, HardwareKind = kind, HardwareDriver = driver, IsIntegrated = integrated };

    private static SensorDescriptor Cpu => Hardware(SensorHardwareKinds.Cpu, "AMD Ryzen 7 9800X3D");

    private SystemInformation Create(Provider provider, params SensorDescriptor[] sensors) =>
        new(provider, _ => Task.FromResult<IReadOnlyList<SensorDescriptor>>(sensors), _time);

    [Fact]
    public async Task It_is_read_with_the_first_question_and_only_once()
    {
        var provider = new Provider(Board);
        var system = Create(provider, Cpu);

        // Not with the start of the service, in the background neither.
        await Task.Delay(100);
        Assert.Equal(0, provider.Readings);

        system.Prepare();
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => system.DescribeAsync(null, null)));
        _time.Advance(TimeSpan.FromDays(2));
        var description = await system.DescribeAsync(null, null);

        Assert.Equal(1, provider.Readings);
        Assert.Equal(Board.Mainboard, description.Mainboard);
        Assert.Equal(Board.Memory, description.Memory);
        Assert.Equal(Board.OperatingSystem, description.OperatingSystem);
        Assert.Equal("AMD Ryzen 7 9800X3D", description.Processor);
    }

    [Fact]
    public async Task A_part_that_takes_long_keeps_the_others_back_no_longer_than_the_patience()
    {
        var provider = new Provider(new SystemDescription { DeviceName = "GAMING" }, Board) { Waits = new TaskCompletionSource() };
        var system = Create(provider, Cpu);

        var asked = system.DescribeAsync(null, null);
        await Eventually.True(() => system.Now() is { DeviceName: not null, Processor: not null });
        Assert.False(asked.IsCompleted);
        _time.Advance(SystemInformation.Patience);

        var description = await asked.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(("GAMING", "AMD Ryzen 7 9800X3D", (string?)null), (description.DeviceName, description.Processor, description.Mainboard));

        // It comes in the end, and the next capture has it. Nothing was asked a second time meanwhile.
        provider.Waits.SetResult();
        await Eventually.True(() => system.Now().Mainboard is not null);
        Assert.Equal(1, provider.Readings);
    }

    [Fact]
    public async Task What_was_left_open_is_asked_again_but_not_every_time()
    {
        var provider = new Provider(new SystemDescription { DeviceName = "GAMING", OperatingSystem = Board.OperatingSystem });
        var system = Create(provider, Cpu);

        await system.DescribeAsync(null, null);
        await system.DescribeAsync(null, null);
        Assert.Equal(1, provider.Readings);

        // WMI is well again.
        provider.Parts = [Board];
        _time.Advance(SystemInformation.RetryAfter);

        Assert.Equal(Board.Mainboard, (await system.DescribeAsync(null, null)).Mainboard);
        Assert.Equal(2, provider.Readings);
    }

    [Fact]
    public async Task An_error_costs_what_it_concerns_and_nothing_else()
    {
        var provider = new Provider(new SystemDescription { DeviceName = "GAMING" }) { Fails = true };
        var withoutSensors = new SystemInformation(new Provider(Board), _ => throw new InvalidOperationException("No driver."), _time);

        var description = await Create(provider, Cpu).DescribeAsync("Radeon RX 9070 XT", "25.11.1");

        Assert.Equal(("GAMING", "AMD Ryzen 7 9800X3D"), (description.DeviceName, description.Processor));
        Assert.Equal(("Radeon RX 9070 XT", "25.11.1"), (description.GraphicsCard, description.GraphicsDriver));
        Assert.Equal(Board.Mainboard, (await withoutSensors.DescribeAsync(null, null)).Mainboard);
    }

    [Fact]
    public async Task The_graphics_card_is_the_one_the_game_ran_on_with_its_driver()
    {
        var system = Create(
            new Provider(Board with { GraphicsCard = "Microsoft Basic Display Adapter" }),
            Cpu,
            Hardware(SensorHardwareKinds.Gpu, "AMD Radeon(TM) Graphics", "Adrenalin 25.11.1", integrated: true),
            Hardware(SensorHardwareKinds.Gpu, "NVIDIA GeForce RTX 5080", "595.71"));

        // Nobody knows which: as 1.x, the one that is no part of the processor, although it is listed second.
        var unknown = await system.DescribeAsync(null, null);
        Assert.Equal(("NVIDIA GeForce RTX 5080", "595.71"), (unknown.GraphicsCard, unknown.GraphicsDriver));

        // The layer says it, in its driver's words and with its driver's number.
        var known = await system.DescribeAsync("AMD Radeon Graphics (RADV RAPHAEL_MENDOCINO)", "Mesa 25.1.5");
        Assert.Equal(("AMD Radeon(TM) Graphics", "Mesa 25.1.5"), (known.GraphicsCard, known.GraphicsDriver));
    }

    [Fact]
    public async Task Without_any_sensors_the_systems_own_names_stand_in()
    {
        var system = Create(new Provider(Board with { Processor = "AMD Ryzen 7 9800X3D 8-Core Processor", GraphicsCard = "Radeon RX 9070 XT" }));

        var description = await system.DescribeAsync(null, null);

        Assert.Equal(("AMD Ryzen 7 9800X3D 8-Core Processor", "Radeon RX 9070 XT"), (description.Processor, description.GraphicsCard));
    }

    [Fact]
    public async Task Whoever_looks_is_told_what_there_is_and_whether_it_is_all()
    {
        var provider = new Provider(new SystemDescription { ResizableBar = "Enabled" }, Board with { HardwareScheduling = "Enabled" })
        {
            Waits = new TaskCompletionSource(), Changing = new SystemDescription { GameMode = "Disabled" },
        };
        var system = Create(provider, Cpu);

        var asked = system.LookAsync();
        await Eventually.True(() => system.Now().ResizableBar is not null);
        _time.Advance(SystemInformation.Patience);
        var (first, complete) = await asked.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(("Enabled", null, "Disabled", false), (first.ResizableBar, first.HardwareScheduling, first.GameMode, complete));

        provider.Waits.SetResult();
        provider.Changing = new SystemDescription { GameMode = "Enabled" };
        (first, complete) = await system.LookAsync();
        Assert.Equal(("Enabled", "Enabled", "Enabled", true), (first.ResizableBar, first.HardwareScheduling, first.GameMode, complete));
    }

    [Fact]
    public async Task What_the_user_can_change_is_asked_for_every_time()
    {
        var provider = new Provider(Board with { GameMode = "Enabled" }) { Changing = new SystemDescription { GameMode = "Enabled" } };
        var system = Create(provider, Cpu);
        Assert.Equal("Enabled", (await system.DescribeAsync(null, null)).GameMode);

        provider.Changing = new SystemDescription { GameMode = "Disabled" };

        Assert.Equal("Disabled", (await system.DescribeAsync(null, null)).GameMode);
        Assert.Equal(1, provider.Readings);
    }

    [Fact]
    public async Task A_capture_names_the_PC_in_the_fields_of_1x()
    {
        using var folder = new TemporaryFolder();
        var writer = new LegacyCaptureRecordWriter(new RecordIndexOptions { CaptureDirectory = folder.CaptureDirectory }, new RecordFileWriter());
        var gpu = Hardware(SensorHardwareKinds.Gpu, "NVIDIA GeForce RTX 5080", "595.71");
        var system = Create(
            new Provider(Board with { DeviceName = "GAMING", ResizableBar = "Partial", HardwareScheduling = "Enabled" })
            {
                Changing = new SystemDescription { GameMode = "Disabled" },
            },
            Cpu, gpu);

        var path = await CaptureAsync(system, new FilesOnly(writer));

        var info = (await new RecordFileReader().ReadAsync(path!)).Session!.Info;
        Assert.Equal("AMD Ryzen 7 9800X3D", info.Processor);
        Assert.Equal("NVIDIA GeForce RTX 5080", info.GPU);
        Assert.Equal("595.71", info.GPUDriverVersion);
        Assert.Equal("32GB (2x16GB) 6000MT/s", info.SystemRam);
        Assert.Equal("ASUS ROG MAXIMUS XI HERO", info.Motherboard);
        Assert.Equal("Microsoft Windows 11 Pro Build 26200", info.OS);
        Assert.Equal("GAMING", info.DeviceName);
        Assert.Equal(("Partial", "Disabled", "Enabled"), (info.ResizableBar, info.WinGameMode, info.HAGS));

        // Names as 1.x's reader and every version since look for them.
        var text = await File.ReadAllTextAsync(path!);
        Assert.All(
            new[] { "Processor", "GPU", "GPUDriverVersion", "SystemRam", "Motherboard", "OS", "DeviceName", "ResizableBar", "WinGameMode", "HAGS" },
            name => Assert.Contains($"\"{name}\":", text));
    }

    [Fact]
    public async Task A_PC_that_never_answers_costs_a_capture_two_seconds_and_nothing_else()
    {
        var provider = new Provider(new SystemDescription { DeviceName = "GAMING" }, Board) { Waits = new TaskCompletionSource() };
        var writer = new RecordingWriter();

        await CaptureAsync(Create(provider, Cpu), writer, () => _time.Advance(SystemInformation.Patience));

        var record = Assert.Single(writer.Requests);
        Assert.Equal("AMD Ryzen 7 9800X3D", record.Machine!.Processor);
        Assert.Null(record.Machine.Mainboard);
    }

    /// <summary>A capture of two seconds through the real orchestrator.</summary>
    private async Task<string?> CaptureAsync(SystemInformation system, ICaptureRecordWriter writer, Action? then = null)
    {
        const int pid = 4242;
        using var demand = new DemandRegistry(_time, TimeSpan.FromSeconds(5));
        var source = new FakeFrameSource(_time);
        var settings = new FakeCaptureSettings();
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());
        await using var list = new CaptureProcessList(source, new CaptureIgnoreList(catalog), catalog, demand, _time);
        var written = new Written(writer);
        await using var capture = new CaptureOrchestrator(
            source, list, new RunHistory(new AnalysisSettings(), settings), settings, written, catalog, new RecordingEvents(), _time, system: system);

        source.Processes.Add(new PresentingProcess(pid, "Game", "DXGI") { Activity = Activities.Of() });
        using var lease = list.Acquire();
        await Eventually.True(() => capture.Status.State == CaptureStates.Armed && source.SubscriptionsOf(pid).Count == 1);

        // Whatever the PC says, or does not, the capture starts at once.
        Assert.Equal(CaptureStates.Capturing, (await capture.StartAsync()).Status.State);
        source.Present(pid, 10, TimeSpan.FromSeconds(2));
        await Eventually.True(() => capture.FramesReceived >= 200);
        await capture.StopAsync();
        source.Present(pid, 10, CaptureOrchestrator.GatherLateFrames);

        var clock = System.Diagnostics.Stopwatch.StartNew();

        while (!capture.Work.IsCompleted)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "the capture was never written");
            await Task.Delay(20);
            then?.Invoke();
        }

        Assert.StartsWith("Run 1 saved", capture.Status.Message);

        return written.Path;
    }

    private sealed class Written(ICaptureRecordWriter inner) : ICaptureRecordWriter
    {
        public string? Path { get; private set; }

        public async Task<StoredCapture?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default)
        {
            var stored = await inner.WriteAsync(request, cancellationToken);
            Path = stored?.FilePath;

            return stored;
        }
    }

    private sealed class Provider(params SystemDescription[] parts) : ISystemInfoProvider
    {
        public int Readings;

        public IReadOnlyList<SystemDescription> Parts { get; set; } = parts;

        /// <summary>What every part but the first waits for.</summary>
        public TaskCompletionSource? Waits { get; init; }

        public bool Fails { get; init; }

        public SystemDescription Changing { get; set; } = new();

        public async IAsyncEnumerable<SystemDescription> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Readings);

            for (var i = 0; i < Parts.Count; i++)
            {
                if (i > 0 && Waits is not null)
                {
                    await Waits.Task;
                }

                yield return Parts[i];
            }

            if (Fails)
            {
                throw new InvalidOperationException("WMI is broken.");
            }
        }

        public SystemDescription ReadChanging() => Changing;
    }
}
