namespace CapFrameX.Service.Contracts.Settings;

/// <summary>How the frontend's window is laid out.</summary>
/// <remarks>
/// Kept by the service rather than in the page, like the appearance: the mode is what the next
/// start opens with, and the host and the frontend both have to find it there.
/// </remarks>
/// <param name="Mode">The app mode the window was last switched to; one of <see cref="AppModes"/>.</param>
/// <param name="RememberPlacement">
/// Whether the desktop program opens the window of each mode where the user left it, on each display. The places
/// themselves are that program's: they mean nothing to anybody else.
/// </param>
public sealed record WindowSettingsDto(string Mode, bool RememberPlacement = true);

/// <summary>Changes to how the frontend's window is laid out.</summary>
/// <param name="Mode">One of <see cref="AppModes"/>.</param>
/// <param name="RememberPlacement">Whether the window opens where the user left it.</param>
public sealed record WindowSettingsPatch(string? Mode = null, bool? RememberPlacement = null);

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
