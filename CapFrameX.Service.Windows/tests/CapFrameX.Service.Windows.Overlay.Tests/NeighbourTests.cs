using CapFrameX.Overlay;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>What the overlay finds on the PC beside the game: version 1, the layer's registration, the log.</summary>
public sealed class NeighbourTests
{
    [Fact]
    public void Version_1_is_found_by_its_mutex_and_gone_with_it()
    {
        var name = $"CfxOverlayTest_{Guid.NewGuid():N}"; // never version 1's own

        Assert.False(LegacyApplication.IsRunning(name));

        using (new Mutex(true, name))
        {
            Assert.True(LegacyApplication.IsRunning(name));
        }

        Assert.False(LegacyApplication.IsRunning(name));
    }

    [Fact]
    public void The_displays_of_this_PC_are_the_ones_the_window_is_put_on()
    {
        var displays = PcDisplays.All();

        Assert.Single(displays, display => display.Primary);
        Assert.All(displays, display => Assert.True(display is { Width: >= 640, Height: >= 480 } && display.Id.EndsWith(display.Name, StringComparison.Ordinal), display.ToString()));
        Assert.Equal(displays.Select((_, index) => index), displays.Select(display => CapFrameX.OSD.Integration.DisplayMonitorResolver.GetMonitorIndex(display.Id)));
        Assert.All(displays, display => Assert.True(HookFreeRenderer.Displays.OfThisPc().IsThere(display.Id)));
        Assert.False(HookFreeRenderer.Displays.OfThisPc().IsThere(@"\\.\DISPLAY99"));
    }

    private static VulkanLayerRegistryEntry Entry(VulkanLayerRegistryLocation location, VulkanLayerLibraryBitness bitness, bool enabled = true) =>
        new(location, $@"C:\layers\{location}\cfx_osd_vklayer.json", enabled, manifestReadable: true, bitness, "3", @"C:\layers\cfx_osd_vklayer.dll");

    private static readonly VulkanLayerRegistryEntry For64 = Entry(VulkanLayerRegistryLocation.Machine64, VulkanLayerLibraryBitness.X64);
    private static readonly VulkanLayerRegistryEntry For32 = Entry(VulkanLayerRegistryLocation.Machine32, VulkanLayerLibraryBitness.X86);

    [Fact]
    public void A_registration_for_games_of_both_kinds_has_no_problem() => Assert.Null(LayerRegistration.Describe(() => [For64, For32]));

    [Fact]
    public void What_is_wrong_with_a_registration_is_said()
    {
        Assert.Contains("is not registered", LayerRegistration.Describe(() => []));
        Assert.Contains("is not registered", LayerRegistration.Describe(() => [Entry(VulkanLayerRegistryLocation.Machine64, VulkanLayerLibraryBitness.X64, enabled: false)]));
        Assert.Contains("for 64-bit games only", LayerRegistration.Describe(() => [For64]));
        Assert.Contains("for 32-bit games only", LayerRegistration.Describe(() => [For32]));

        // The loader takes the first layer of a name, whether it can load it or not.
        var damaged = LayerRegistration.Describe(() => [For64, For32, Entry(VulkanLayerRegistryLocation.CurrentUser, VulkanLayerLibraryBitness.X64)]);
        Assert.Contains("damaged", damaged);
        Assert.Contains(@"C:\layers\CurrentUser\cfx_osd_vklayer.json", damaged);
        Assert.DoesNotContain("VulkanLayerRegistrationProbe_", damaged); // a text, not its key

        Assert.Contains("no rights", LayerRegistration.Describe(() => throw new UnauthorizedAccessException("no rights")));
    }

    [Fact]
    public void Lines_of_version_1_reach_the_services_log_word_for_word()
    {
        var lines = new List<(LogLevel, string)>();
        var sink = new HostLogSink(new ListLogger(lines));
        var logger = new Serilog.LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();

        logger.Information("HookOverlay: placement channel '{name}' created", @"Local\x");
        logger.Warning("HookOverlay: target PID {pid} blocked by target policy ({reason})", 12, "{braces}");

        Assert.Equal(
            [
                (LogLevel.Information, @"HookOverlay: placement channel 'Local\x' created"),
                (LogLevel.Warning, "HookOverlay: target PID 12 blocked by target policy ({braces})"),
            ],
            lines);
    }

    private sealed class ListLogger(List<(LogLevel, string)> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Add((logLevel, formatter(state, exception)));
    }
}
