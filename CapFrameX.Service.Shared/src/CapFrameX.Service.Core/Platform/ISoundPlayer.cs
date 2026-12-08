namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for short notification sounds: the capture's announcements when it starts and
/// stops, which tell a player in a fullscreen game that the hotkey worked.
/// </summary>
public interface ISoundPlayer
{
    /// <summary>Whether sounds can be played in this session, with a reason when they cannot.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>
    /// Plays a sound file and returns at once; a sound still playing is ended by the new one, so two
    /// quick presses do not talk over each other. Never throws: a sound that cannot be played is
    /// logged, because it must not take a capture with it.
    /// </summary>
    /// <param name="path">The sound file, from the installation; never a path a client sent.</param>
    /// <param name="volume">0 to 1.</param>
    void Play(string path, double volume);
}
