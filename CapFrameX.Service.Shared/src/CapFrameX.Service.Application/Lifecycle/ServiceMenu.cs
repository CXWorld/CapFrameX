using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Lifecycle;

/// <summary>
/// What the service's tray icon says and does. A line of the menu is a command of the API or a hotkey under another finger: the
/// same orchestrator, the same coordinator, the same end.
/// </summary>
/// <remarks>
/// Opening the menu reads what is known and asks for nothing. It takes no lease, so it starts no PresentMon, and it does not
/// create the overlay where no design is active. Without a watched process there is therefore nothing to capture, and the line
/// is grey, as the hotkey does nothing then.
/// <para>"Open" is the main line, so a click on the icon itself does the same (on Windows: <c>TrayIcon</c>).</para>
/// </remarks>
internal sealed class ServiceMenu(
    IServiceProvider services, OverlaySelection selection, IHostApplicationLifetime lifetime, ILogger<ServiceMenu> logger)
{
    /// <summary>
    /// How long a second "Open" is the same one. A double click is two clicks on the icon, and the window needs a moment to be seen.
    /// </summary>
    internal static readonly TimeSpan SameOpen = TimeSpan.FromSeconds(1);

    private int _opening;

    /// <summary>The lines' names, which are not shown.</summary>
    internal const string Open = "open", StartCapture = "capture.start", StopCapture = "capture.stop", ShowOverlay = "overlay.show",
        HideOverlay = "overlay.hide", Exit = "exit";

    /// <summary>Every text of the menu, in the one place a translation would go.</summary>
    internal static class Texts
    {
        public const string Name = "CapFrameX";
        public const string Open = "Open CapFrameX";
        public const string StartCapture = "Start capture";
        public const string StopCapture = "Stop capture";
        public const string CancelCapture = "Cancel capture";
        public const string Overlay = "Show overlay";
        public const string Exit = "Exit";
        public const string NoGame = "no game";

        public static string Ready(string game) => $"ready to capture {game}";

        public static string Capturing(string game) => $"capturing {game}";
    }

    /// <summary>The menu for a platform's icon.</summary>
    public TrayMenu Menu => new(Items, Tip, id => _ = ChooseAsync(id));

    private IPlatformLifecycle? Lifecycle => services.GetService<IPlatformLifecycle>();

    private CaptureOrchestrator Capture => services.GetRequiredService<CaptureOrchestrator>();

    /// <summary>The overlay, where a design is active; without one it is not even created.</summary>
    private OverlayCoordinator? Overlay =>
        selection.Read().ProfileId is { Length: > 0 } ? services.GetService<OverlayCoordinator>() : null;

    /// <summary>The lines as they are now.</summary>
    internal IReadOnlyList<TrayMenuItem> Items()
    {
        var capture = Capture.Status;
        var overlay = Overlay?.State;
        var shown = overlay is { Visible: true } && overlay.State != OverlayStates.Off;

        return
        [
            new TrayMenuItem(Open, Texts.Open, Enabled: Lifecycle is { Window.IsAvailable: true }, IsDefault: true),
            TrayMenuItem.Divider,
            capture.State switch
            {
                CaptureStates.Capturing => new TrayMenuItem(StopCapture, Texts.StopCapture),
                CaptureStates.Delay => new TrayMenuItem(StopCapture, Texts.CancelCapture),
                _ => new TrayMenuItem(StartCapture, Texts.StartCapture, capture.State == CaptureStates.Armed && capture.Available),
            },
            new TrayMenuItem(
                shown ? HideOverlay : ShowOverlay,
                Texts.Overlay,
                Enabled: overlay is { Available: true, ProfileId: not null } && !SwitchedOff(overlay),
                Checked: shown),
            TrayMenuItem.Divider,
            new TrayMenuItem(Exit, Texts.Exit),
        ];
    }

    /// <summary>The line beside the icon.</summary>
    internal string Tip()
    {
        var capture = Capture.Status;
        var game = capture.Target?.ProcessName;

        return $"{Texts.Name} - " + capture.State switch
        {
            _ when !capture.Available && capture.UnavailableReason is { } reason => reason,
            CaptureStates.Capturing or CaptureStates.Delay when game is not null => Texts.Capturing(game),
            _ when game is not null => Texts.Ready(game),
            _ => Texts.NoGame,
        };
    }

    /// <summary>
    /// Does what a line said when it was read. A capture that ended by itself while the menu was open is not started anew by a
    /// "Stop capture", which a toggle would do.
    /// </summary>
    internal async Task ChooseAsync(string id)
    {
        // Off the thread the menu was drawn on.
        await Task.Yield();

        try
        {
            logger.LogInformation("Tray: {Command}.", id);

            var problem = id switch
            {
                Open => OpenWindow(),
                StartCapture => (await Capture.StartAsync()).Problem,
                StopCapture => (await Capture.StopAsync()).Problem,
                ShowOverlay => await ShowAsync(true),
                HideOverlay => await ShowAsync(false),
                Exit => End(),
                _ => null,
            };

            if (problem is not null)
            {
                logger.LogInformation("Tray: nothing to do - {Problem}", problem);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            logger.LogWarning(exception, "Tray: {Command} failed.", id);
        }
    }

    private string? OpenWindow()
    {
        if (Lifecycle is not { } lifecycle)
        {
            return "there is no window on this platform.";
        }

        if (Interlocked.Exchange(ref _opening, 1) != 0)
        {
            return "it is being opened already.";
        }

        try
        {
            lifecycle.OpenWindow();
        }
        finally
        {
            _ = Task.Delay(SameOpen, services.GetService<TimeProvider>() ?? TimeProvider.System)
                .ContinueWith(_ => Volatile.Write(ref _opening, 0), TaskScheduler.Default);
        }

        return null;
    }

    private async Task<string?> ShowAsync(bool visible) =>
        Overlay is { } overlay ? (await overlay.SetAsync(new OverlayActiveRequest(Visible: visible))).Problem : null;

    private string? End()
    {
        // The window goes with it.
        if (services.GetService<IAppPaths>() is { } paths)
        {
            ServiceExitFile.Leave(paths);
        }

        lifetime.StopApplication();

        return null;
    }

    /// <summary>Switched off in the settings: a design may be active, and showing it would show nothing.</summary>
    private static bool SwitchedOff(OverlayStateDto overlay) => overlay is { State: OverlayStates.Off, ProfileId: not null };
}
