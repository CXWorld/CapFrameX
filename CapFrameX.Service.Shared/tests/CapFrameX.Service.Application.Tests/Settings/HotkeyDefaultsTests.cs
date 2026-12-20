using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Tests.Settings;

/// <summary>
/// The capture hotkey of a fresh installation is the platform's: on Linux the game gets the key too,
/// and many games take F11 for their fullscreen.
/// </summary>
public sealed class HotkeyDefaultsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-hotkey-defaults-" + Guid.NewGuid().ToString("N"));

    public HotkeyDefaultsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private SettingsStore Store(IHotkeyBackend? hotkeys) => new(
        new Paths(_root),
        new AnalysisSettings(),
        new RecordIndexOptions { CaptureDirectory = _root },
        new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
        new Events(),
        NullLogger<SettingsStore>.Instance,
        hotkeys);

    private void File(string json) => System.IO.File.WriteAllText(Path.Combine(_root, SettingsStore.FileName), json);

    [Fact]
    public void Without_a_word_of_the_host_it_is_F11_as_always()
    {
        Assert.Equal("F11", Store(null).Defaults.Capture.Hotkey);
        Assert.Equal("F11", Store(new Backend("F11")).Current.Capture.Hotkey);
    }

    [Fact]
    public void A_fresh_installation_and_its_defaults_have_the_platforms_hotkey()
    {
        var store = Store(new Backend("F10"));

        Assert.Equal("F10", store.Current.Capture.Hotkey);
        Assert.Equal("F10", store.Defaults.Capture.Hotkey);
        Assert.Equal("Alt+R", store.Defaults.Capture.ResetHistoryHotkey);
    }

    [Fact]
    public void A_file_without_the_hotkey_gets_the_platforms_and_a_chosen_one_stays()
    {
        File("""{ "capture": { "captureTimeSeconds": 30 } }""");
        var store = Store(new Backend("F10"));

        Assert.Equal(("F10", 30d), (store.Current.Capture.Hotkey, store.Current.Capture.CaptureTimeSeconds));

        File("""{ "analysis": { } }""");
        Assert.Equal("F10", Store(new Backend("F10")).Current.Capture.Hotkey);

        File("""{ "capture": { "hotkey": "F11" } }""");
        Assert.Equal("F11", Store(new Backend("F10")).Current.Capture.Hotkey);
    }

    private sealed class Backend(string defaultGesture) : IHotkeyBackend
    {
        public PlatformAvailability Availability => PlatformAvailability.Available;

        public string DefaultCaptureGesture => defaultGesture;

        public ValueTask<IAsyncDisposable> RegisterAsync(string gesture, Action onPressed, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public string Describe(string gesture) => gesture;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Paths(string root) : IAppPaths
    {
        public string ConfigurationDirectory => root;

        public string DataDirectory => root;

        public string CaptureDirectory => root;

        public string LogDirectory => root;

        public string RuntimeDirectory => root;

        public bool IsPortable => false;
    }

    private sealed class Events : IBridgeEventPublisher
    {
        public void Publish(string type, object payload, int version = 1)
        {
        }
    }
}
