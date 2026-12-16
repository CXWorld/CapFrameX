using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>The capture's announcements: which file, how loud, and when.</summary>
public sealed class CaptureSoundsTests
{
    /// <summary>An installation with its files beside its binaries, as the Windows one has them.</summary>
    private static readonly IInstallation Installed = Installation.Describe(Path.Combine(Path.GetTempPath(), "cfx-base"));

    private sealed class RecordingPlayer : ISoundPlayer
    {
        private readonly Lock _gate = new();
        private readonly List<(string Path, double Volume)> _played = [];

        public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

        public IReadOnlyList<(string Path, double Volume)> Played
        {
            get
            {
                lock (_gate)
                {
                    return [.. _played];
                }
            }
        }

        public IReadOnlyList<string> Names => [.. Played.Select(entry => $"{Path.GetFileName(Path.GetDirectoryName(entry.Path))}/{Path.GetFileNameWithoutExtension(entry.Path)}")];

        public void Play(string path, double volume)
        {
            lock (_gate)
            {
                _played.Add((path, volume));
            }
        }
    }

    [Theory]
    [InlineData("voice", CaptureSound.CaptureStarted, "Voice/CaptureStarted.mp3")]
    [InlineData("voice", CaptureSound.NoProcess, "Voice/NoProcess.mp3")]
    [InlineData("sound", CaptureSound.CaptureStopped, "Simple/CaptureStopped.mp3")]
    [InlineData("sound", CaptureSound.MoreThanOneProcess, null)]
    [InlineData("none", CaptureSound.CaptureStarted, null)]
    public void Each_mode_has_the_files_1x_has(string mode, CaptureSound sound, string? expected)
    {
        var path = CaptureSounds.FilePath(mode, sound, "/base");

        Assert.Equal(expected is null ? null : Path.Combine("/base", "Sounds", expected.Replace('/', Path.DirectorySeparatorChar)), path);
    }

    [Fact]
    public void Every_file_ships_beside_the_service()
    {
        foreach (var mode in new[] { "voice", "sound" })
        {
            foreach (var sound in Enum.GetValues<CaptureSound>())
            {
                if (CaptureSounds.FilePath(mode, sound, AppContext.BaseDirectory) is { } path)
                {
                    Assert.True(File.Exists(path), $"{path} is missing from the output");
                }
            }
        }
    }

    [Fact]
    public void A_sound_plays_at_the_volume_of_the_settings()
    {
        var settings = new FakeCaptureSettings();
        var player = new RecordingPlayer();
        var sounds = new CaptureSounds(settings, player, installation: Installed);

        sounds.Play(CaptureSound.CaptureStopped);

        var played = Assert.Single(player.Played);
        Assert.EndsWith(Path.Combine("Voice", "CaptureStopped.mp3"), played.Path);
        Assert.Equal(0.25, played.Volume);
    }

    [Fact]
    public void Nothing_plays_with_the_sound_off_without_a_player_or_with_an_unavailable_one()
    {
        var settings = new FakeCaptureSettings();
        var player = new RecordingPlayer();
        settings.Set(new CaptureSettingsPatch(HotkeySound: "none"));
        new CaptureSounds(settings, player, installation: Installed).Play(CaptureSound.CaptureStarted);

        settings.Set(new CaptureSettingsPatch(HotkeySound: "voice"));
        player.Availability = PlatformAvailability.Unavailable("No audio device.");
        new CaptureSounds(settings, player, installation: Installed).Play(CaptureSound.CaptureStarted);
        new CaptureSounds(settings, installation: Installed).Play(CaptureSound.CaptureStarted);

        // The one preview: switching the sound back on while the player was still available.
        Assert.Single(player.Played);
    }

    [Fact]
    public void The_files_are_looked_for_in_the_resource_folder_of_the_installation()
    {
        // A Linux package keeps its shared files apart from its binaries; the announcements must
        // come from where the installation says they are, not from beside the service's assembly.
        var player = new RecordingPlayer();
        var packaged = Installation.Describe(
            Path.Combine(Path.GetTempPath(), "cfx", "lib"),
            manifest: new InstallationManifest(InstallationKind.System, "deb", Path.Combine("..", "share")));

        new CaptureSounds(new FakeCaptureSettings(), player, installation: packaged).Play(CaptureSound.CaptureStarted);

        Assert.Equal(
            Path.Combine(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "cfx", "share")), "Sounds", "Voice", "CaptureStarted.mp3"),
            Assert.Single(player.Played).Path);
    }

    [Fact]
    public void A_host_that_names_no_installation_has_no_files_to_play()
    {
        var player = new RecordingPlayer();

        new CaptureSounds(new FakeCaptureSettings(), player).Play(CaptureSound.CaptureStarted);

        Assert.Empty(player.Played);
    }

    [Fact]
    public void Changing_the_sound_or_its_volume_plays_a_preview_and_nothing_else_does()
    {
        var settings = new FakeCaptureSettings();
        var player = new RecordingPlayer();
        _ = new CaptureSounds(settings, player, installation: Installed);

        settings.Set(new CaptureSettingsPatch(HotkeySoundVolume: 60));
        settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 30));
        settings.Set(new CaptureSettingsPatch(HotkeySound: "sound"));

        Assert.Equal(["Voice/CaptureStarted", "Simple/CaptureStarted"], player.Names);
        Assert.Equal(0.6, player.Played[0].Volume);
    }

    [Fact]
    public async Task A_capture_announces_its_start_and_its_stop_and_a_hotkey_press_that_finds_nothing()
    {
        var time = new FakeTimeProvider();
        using var demand = new DemandRegistry(time, TimeSpan.FromSeconds(5));
        var source = new FakeFrameSource(time);
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());
        var settings = new FakeCaptureSettings();
        settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 0, StartDelaySeconds: 1));
        var player = new RecordingPlayer();
        var sounds = new CaptureSounds(settings, player, installation: Installed);
        await using var list = new CaptureProcessList(source, new CaptureIgnoreList(catalog), catalog, demand, time);
        var history = new RunHistory(new AnalysisSettings(), settings);
        await using var capture = new CaptureOrchestrator(
            source, list, history, settings, new RecordingWriter(), catalog, new RecordingEvents(), time, sounds: sounds);
        var backend = new PressableHotkeys();
        await using var hotkeys = new CaptureHotkeys(capture, history, list, settings, backend, sounds: sounds);
        await hotkeys.StartAsync(CancellationToken.None);

        // Nothing presents: the voice says so.
        backend.Press("F11");
        await Eventually.True(() => player.Names.Contains("Voice/NoProcess"), "no announcement of a missing process");

        // Two processes, neither clearly the game.
        source.Processes.Add(new PresentingProcess(1, "A"));
        source.Processes.Add(new PresentingProcess(2, "B"));
        await list.RefreshAsync();
        backend.Press("F11");
        await Eventually.True(() => player.Names.Contains("Voice/MoreThanOneProcess"), "no announcement of several processes");

        // One process: the start is announced when the delay is over, not at the press.
        source.Processes.RemoveAt(1);
        await list.RefreshAsync();
        await Eventually.True(() => capture.Status.State == CaptureStates.Armed);
        backend.Press("F11");
        Assert.DoesNotContain("Voice/CaptureStarted", player.Names);

        time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => player.Names.Contains("Voice/CaptureStarted"), "the start was not announced");

        backend.Press("F11");
        await Eventually.True(() => player.Names.Contains("Voice/CaptureStopped"), "the stop was not announced");
    }

    private sealed class PressableHotkeys : IHotkeyBackend
    {
        private readonly Dictionary<string, Action> _registered = [];

        public PlatformAvailability Availability => PlatformAvailability.Available;

        public ValueTask<IAsyncDisposable> RegisterAsync(string gesture, Action onPressed, CancellationToken cancellationToken = default)
        {
            _registered[gesture] = onPressed;

            return ValueTask.FromResult<IAsyncDisposable>(new Nothing());
        }

        public void Press(string gesture) => _registered[gesture]();

        public string Describe(string gesture) => gesture;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private sealed class Nothing : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
