namespace CapFrameX.Service.Contracts.Settings;

/// <summary>How the frontend's window is laid out.</summary>
/// <remarks>
/// Kept by the service rather than in the page, like the appearance: the mode is what the next
/// start opens with, and the host and the frontend both have to find it there.
/// </remarks>
/// <param name="Mode">The app mode the window was last switched to; one of <see cref="AppModes"/>.</param>
public sealed record WindowSettingsDto(string Mode);

/// <summary>Changes to how the frontend's window is laid out.</summary>
/// <param name="Mode">One of <see cref="AppModes"/>.</param>
public sealed record WindowSettingsPatch(string? Mode = null);

/// <summary>
/// The app modes: reduced interfaces over the same application (UI plan 4a, issue 396).
/// </summary>
/// <remarks>
/// The service stores the choice and nothing else about it: which views a mode shows and how its
/// window is laid out is the frontend's, and what a mode does not show, nothing asks the service
/// for.
/// </remarks>
public static class AppModes
{
    /// <summary>Every view, in the full window.</summary>
    public const string Full = "full";

    /// <summary>A compact window for capturing.</summary>
    public const string Capture = "capture";

    /// <summary>A compact window for the in-game overlay and its sensors.</summary>
    public const string Overlay = "overlay";

    /// <summary>All of them.</summary>
    public static IReadOnlyList<string> All { get; } = [Full, Capture, Overlay];
}
