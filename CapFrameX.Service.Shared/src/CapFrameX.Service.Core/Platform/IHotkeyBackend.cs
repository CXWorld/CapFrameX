namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for the service's hotkeys. Availability is part of the contract because not every
/// platform offers them everywhere: on Linux they are read inside the game, and depend on what runs.
/// </summary>
public interface IHotkeyBackend : IAsyncDisposable
{
    /// <summary>Whether hotkeys work now, with a reason when they do not.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>What this backend's hotkeys are, for the list of capabilities: not every one is global.</summary>
    string Name => "Global hotkeys";

    /// <summary>
    /// Whether a registration is taken now. A backend whose hotkeys begin to work later, with a
    /// daemon or a game that is not there yet, takes it although <see cref="Availability"/> has a
    /// reason at the moment.
    /// </summary>
    bool AcceptsRegistrations => Availability.IsAvailable;

    /// <summary>The capture hotkey of a fresh installation on this platform.</summary>
    string DefaultCaptureGesture => "F11";

    /// <summary>
    /// Whether the program in front gets a pressed hotkey too. On Windows <c>RegisterHotKey</c> keeps
    /// it; read inside the game, it is the game's key as well.
    /// </summary>
    bool KeysReachTheGame => false;

    /// <summary>
    /// Registers a hotkey. The returned registration unregisters it when disposed.
    /// </summary>
    /// <param name="gesture">Platform-neutral gesture description, for example <c>Ctrl+F11</c>.</param>
    /// <param name="onPressed">Invoked when the gesture fires; never on the caller's thread.</param>
    /// <param name="cancellationToken">Cancels the registration attempt.</param>
    ValueTask<IAsyncDisposable> RegisterAsync(
        string gesture,
        Action onPressed,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Display name for a gesture, because key names and available modifiers differ per platform.
    /// </summary>
    /// <param name="gesture">Gesture to describe.</param>
    string Describe(string gesture);
}
