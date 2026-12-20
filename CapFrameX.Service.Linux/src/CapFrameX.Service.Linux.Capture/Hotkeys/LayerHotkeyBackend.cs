using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Linux.Capture.Hotkeys;

/// <summary>
/// Hotkeys on Linux: read inside the game by the CapFrameX Vulkan layer, while the game has the
/// focus. They need nothing of the desktop, which is why they work on every one of them (Linux plan,
/// section 6); what they cannot do is work while another window has the focus.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A registration is taken whether or not anything serves it at that moment: the daemon and the
/// games come and go while the service runs, and the link tells each of them the hotkeys.
/// <see cref="Availability"/> says how it stands now.</item>
/// <item>This keeps no connection. The link runs while somebody watches the processes, which the
/// registered capture hotkey itself does.</item>
/// <item>As on Windows, holding a key is one press and presses closer than <see cref="Debounce"/>
/// count once. That also covers one press that two processes report, a game and a helper that draws
/// into the game's window.</item>
/// <item>A press is handed to the thread pool: it arrives on the reader of the frames.</item>
/// </list>
/// </remarks>
public sealed class LayerHotkeyBackend : IHotkeyBackend
{
    /// <summary>Presses of one hotkey closer than this count once.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly ILayerHotkeys _layers;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly List<Registration> _registrations = [];
    private uint _lastId;
    private bool _disposed;

    /// <summary>Creates the backend; it registers nothing yet.</summary>
    /// <param name="layers">The link to the layers.</param>
    /// <param name="time">The clock presses are told apart with; the system clock by default.</param>
    /// <param name="logger">Records registrations and presses.</param>
    public LayerHotkeyBackend(ILayerHotkeys layers, TimeProvider? time = null, ILogger<LayerHotkeyBackend>? logger = null)
    {
        _layers = layers ?? throw new ArgumentNullException(nameof(layers));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<LayerHotkeyBackend>.Instance;
        _layers.HotkeyPressed += OnPressed;
    }

    /// <inheritdoc />
    public string Name => "Hotkeys while the game has the focus";

    /// <inheritdoc />
    public bool AcceptsRegistrations => true;

    /// <summary>
    /// F10 and not F11: the game gets the key too, and Unreal games switch between fullscreen and a
    /// window on F11 with any modifier. F10 changed nothing in The Last Caretaker and has no frame
    /// longer than 7 ms around it; Scroll Lock and Pause did neither, and many notebooks have neither.
    /// </summary>
    public string DefaultCaptureGesture => "F10";

    /// <inheritdoc />
    public bool KeysReachTheGame => true;

    /// <inheritdoc />
    public PlatformAvailability Availability
    {
        get
        {
            if (_layers.Availability is { IsAvailable: false } link)
            {
                return PlatformAvailability.Unavailable($"Hotkeys are read inside the game, by way of the capture daemon. {link.Reason}");
            }

            if (_layers.DaemonKnowsHotkeys == false)
            {
                return PlatformAvailability.Unavailable(
                    "The CapFrameX capture daemon that runs is from before the hotkeys. Restart it with "
                    + "'systemctl --user restart capframex-daemon'; if that does not help, install CapFrameX again.");
            }

            var processes = _layers.HotkeyProcesses;

            // One game whose keys are read is enough, and without any game nothing is wrong.
            return processes.Count == 0 || processes.Any(process => process.State is LayerHotkeyState.Read or LayerHotkeyState.Unknown)
                ? PlatformAvailability.Available
                : PlatformAvailability.Unavailable(Reason(processes[0]));
        }
    }

    /// <inheritdoc />
    public string Describe(string gesture) => HotkeyGesture.TryNormalize(gesture, out var normalized) ? normalized : gesture;

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable> RegisterAsync(string gesture, Action onPressed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onPressed);
        cancellationToken.ThrowIfCancellationRequested();

        if (!HotkeyGesture.TryParse(gesture, out var parsed) || !LinuxKeys.TryTranslate(parsed, 0, out var hotkey))
        {
            throw new ArgumentException($"'{gesture}' is not a hotkey the layers can read.", nameof(gesture));
        }

        Registration registration;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_registrations.Any(other => other.Gesture == parsed))
            {
                throw new InvalidOperationException($"{parsed} is already used for another hotkey.");
            }

            if (_registrations.Count == LayerProtocol.MaxHotkeys)
            {
                throw new InvalidOperationException($"No more than {LayerProtocol.MaxHotkeys} hotkeys can be registered.");
            }

            registration = new Registration(this, parsed, hotkey with { Id = ++_lastId }, onPressed);
            _registrations.Add(registration);
            Announce();
        }

        _logger.LogInformation("Hotkey {Gesture} registered; the layers read it while their game has the focus.", parsed);

        return ValueTask.FromResult<IAsyncDisposable>(registration);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                _layers.HotkeyPressed -= OnPressed;
                _registrations.Clear();
                Announce();
            }
        }

        return ValueTask.CompletedTask;
    }

    private static string Reason(LayerHotkeyProcess process) => process switch
    {
        { State: LayerHotkeyState.Outdated } =>
            $"{process.Name} runs with a CapFrameX layer from before the hotkeys. Restart {process.Name}; if that does "
            + "not help, install CapFrameX again.",
        { HasKnownWindow: false } =>
            $"The window of {process.Name} is neither an X11 nor a Wayland window, so its keys cannot be read.",
        _ => $"The window system does not let the CapFrameX layer read the keys of {process.Name}.",
    };

    /// <summary>Tells the link the hotkeys there are. Called under the lock.</summary>
    private void Announce() => _layers.SetHotkeys([.. _registrations.Select(registration => registration.Hotkey)]);

    private void OnPressed(LayerHotkeyPress press)
    {
        Registration? registration;

        lock (_gate)
        {
            // A press may cross the message that its hotkey is not wanted any more.
            registration = _registrations.Find(candidate => candidate.Hotkey.Id == press.Id);

            if (registration is null)
            {
                return;
            }

            var now = _time.GetTimestamp();

            if (registration.LastPress is { } last && _time.GetElapsedTime(last, now) < Debounce)
            {
                _logger.LogDebug(
                    "Hotkey {Gesture}: a second press within {Debounce} ms, from PID {ProcessId}, is ignored.",
                    registration.Gesture,
                    Debounce.TotalMilliseconds,
                    press.ProcessId);

                return;
            }

            registration.LastPress = now;
        }

        _logger.LogInformation("Hotkey {Gesture} pressed in PID {ProcessId}.", registration.Gesture, press.ProcessId);

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                registration.OnPressed();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogError(exception, "The action of hotkey {Gesture} failed.", registration.Gesture);
            }
        });
    }

    private sealed class Registration(LayerHotkeyBackend backend, HotkeyGesture gesture, LayerHotkey hotkey, Action onPressed) : IAsyncDisposable
    {
        public HotkeyGesture Gesture { get; } = gesture;

        public LayerHotkey Hotkey { get; } = hotkey;

        public Action OnPressed { get; } = onPressed;

        public long? LastPress { get; set; }

        public ValueTask DisposeAsync()
        {
            lock (backend._gate)
            {
                if (backend._registrations.Remove(this))
                {
                    backend.Announce();
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
