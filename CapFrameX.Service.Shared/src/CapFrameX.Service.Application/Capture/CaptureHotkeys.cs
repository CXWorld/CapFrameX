using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The capture's global hotkeys: the capture hotkey starts and stops a capture, the reset hotkey
/// empties the run history - with the frontend closed, as 1.x does (Windows plan W8).
/// </summary>
/// <remarks>
/// <para>
/// Registered at service start through the host's <see cref="IHotkeyBackend"/>, and again whenever
/// the gestures change in the settings. A host without a backend, or with one that takes no
/// registration, registers nothing; the capability says why.
/// </para>
/// <para>
/// While the capture hotkey is registered, it keeps the process list watched: a press has to capture
/// the frames from the press on, and that needs PresentMon running and the target subscribed before
/// it - as PresentMon always ran in 1.x. Without a registered capture hotkey nothing is watched
/// until a view asks.
/// </para>
/// <para>
/// An empty gesture in the settings file means no hotkey. That is a choice and no fault.
/// </para>
/// </remarks>
public sealed class CaptureHotkeys : IHostedService, IAsyncDisposable
{
    private readonly IHotkeyBackend? _backend;
    private readonly CaptureOrchestrator _capture;
    private readonly RunHistory _history;
    private readonly CaptureProcessList _processes;
    private readonly ICaptureSettings _settings;
    private readonly CaptureSounds? _sounds;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<IAsyncDisposable> _registrations = [];
    private IDisposable? _lease;
    private (string Capture, string Reset) _registered = (string.Empty, string.Empty);
    private bool _started;
    private bool _stopped;

    /// <summary>Creates the binding.</summary>
    public CaptureHotkeys(
        CaptureOrchestrator capture,
        RunHistory history,
        CaptureProcessList processes,
        ICaptureSettings settings,
        IHotkeyBackend? backend = null,
        ILogger<CaptureHotkeys>? logger = null,
        CaptureSounds? sounds = null)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _backend = backend;
        _sounds = sounds;
        _logger = logger ?? NullLogger<CaptureHotkeys>.Instance;
    }

    /// <summary>What went wrong with the last registration, in words; empty when every hotkey the settings name is registered.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>Whether the capture hotkey is registered now.</summary>
    public bool CaptureHotkeyRegistered { get; private set; }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_backend is null)
        {
            return;
        }

        if (!_backend.AcceptsRegistrations)
        {
            _logger.LogInformation("Capture hotkeys: not registered - {Reason}", _backend.Availability.Reason);

            return;
        }

        _started = true;
        _settings.Changed += OnSettingsChanged;
        await ApplyAsync(_settings.Current, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Gives the hotkeys back whatever the token says. It says that the host's patience is over, which is no reason to keep
    /// them, and an exception here ends the service with a crash, as on 2026-12-23.
    /// </remarks>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            _settings.Changed -= OnSettingsChanged;
        }

        await _gate.WaitAsync(CancellationToken.None);

        try
        {
            _stopped = true;
            await ReleaseAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);

    private void OnSettingsChanged(CaptureSettingsDto settings)
    {
        if ((settings.Hotkey, settings.ResetHistoryHotkey) != _registered)
        {
            _ = ApplyAsync(settings, CancellationToken.None);
        }
    }

    /// <summary>Registers the gestures of the settings, replacing the ones before.</summary>
    private async Task ApplyAsync(CaptureSettingsDto settings, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            // A change of the settings that waited while the service began to stop.
            if (_stopped)
            {
                return;
            }

            await ReleaseAsync();

            var problems = new List<string>();

            if (await TryRegisterAsync(settings.Hotkey, "capture", OnCapturePressed, problems, cancellationToken))
            {
                CaptureHotkeyRegistered = true;
                _lease = _processes.Acquire();
            }

            await TryRegisterAsync(settings.ResetHistoryHotkey, "reset history", OnResetPressed, problems, cancellationToken);

            _registered = (settings.Hotkey, settings.ResetHistoryHotkey);
            Problems = problems;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> TryRegisterAsync(string gesture, string purpose, Action onPressed, List<string> problems, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(gesture))
        {
            _logger.LogInformation("Capture hotkeys: none for {Purpose}.", purpose);

            return false;
        }

        try
        {
            _registrations.Add(await _backend!.RegisterAsync(gesture, onPressed, cancellationToken));
            _logger.LogInformation("Capture hotkeys: {Gesture} registered for {Purpose}.", _backend.Describe(gesture), purpose);

            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            var problem = $"{gesture} could not be registered for {purpose}: {exception.Message}";
            problems.Add(problem);
            _logger.LogWarning("Capture hotkeys: {Problem}", problem);

            return false;
        }
    }

    private async Task ReleaseAsync()
    {
        foreach (var registration in _registrations)
        {
            await registration.DisposeAsync();
        }

        _registrations.Clear();
        _lease?.Dispose();
        _lease = null;
        CaptureHotkeyRegistered = false;
        _registered = (string.Empty, string.Empty);
    }

    private void OnCapturePressed()
    {
        _logger.LogInformation("Capture hotkeys: capture pressed in state {State}.", _capture.Status.State);
        _ = ToggleAsync();
    }

    private async Task ToggleAsync()
    {
        var result = await _capture.ToggleAsync();

        if (!result.Accepted)
        {
            _logger.LogInformation("Capture hotkeys: nothing to do - {Problem}", result.Problem);

            // Whoever pressed the hotkey is in a game and sees no view; the voice says why nothing
            // started, as in 1.x. A refusal for another reason - a capture still being processed -
            // has no announcement.
            if (result.Status.Target is null && result.Status.Available)
            {
                var candidates = _processes.Current.Processes.Count(process => !process.Ignored);
                _sounds?.Play(candidates > 1 ? CaptureSound.MoreThanOneProcess : CaptureSound.NoProcess);
            }
        }
    }

    private void OnResetPressed()
    {
        _logger.LogInformation("Capture hotkeys: run history reset.");
        _history.Reset();
    }
}
