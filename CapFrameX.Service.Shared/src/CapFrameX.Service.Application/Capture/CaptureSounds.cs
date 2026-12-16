using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Capture;

/// <summary>What the capture announces.</summary>
public enum CaptureSound
{
    /// <summary>A capture started recording.</summary>
    CaptureStarted,

    /// <summary>A capture stopped recording.</summary>
    CaptureStopped,

    /// <summary>The hotkey was pressed and no process presents.</summary>
    NoProcess,

    /// <summary>The hotkey was pressed and several processes present, none of them clearly the game.</summary>
    MoreThanOneProcess,
}

/// <summary>
/// The capture's announcements, by the hotkey sound settings: which file, how loud, and whether at all.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The files and the rules are CapFrameX 1.x's (<c>SoundManager</c>): <c>Sounds/Voice</c> speaks all
/// four announcements, <c>Sounds/Simple</c> - the setting's <c>sound</c> - has a tone for start and
/// stop only, <c>none</c> plays nothing. The files ship with the service, in the resource folder of
/// its installation (<see cref="IInstallation.ResourceDirectory"/>): beside the binaries as they did
/// beside 1.x, or where a package keeps its shared files.</item>
/// <item>Changing the sound or its volume plays the start announcement at once, as 1.x did, so the
/// slider can be set by ear.</item>
/// <item>A host without an <see cref="ISoundPlayer"/> stays silent.</item>
/// </list>
/// </remarks>
public sealed class CaptureSounds
{
    private readonly ICaptureSettings _settings;
    private readonly ISoundPlayer? _player;
    private readonly string? _baseDirectory;
    private readonly ILogger _logger;
    private (string Sound, int Volume) _last;

    /// <summary>Creates the announcements.</summary>
    /// <param name="settings">The capture settings, with the hotkey sound and its volume.</param>
    /// <param name="player">The host's player; <c>null</c> on a host without one.</param>
    /// <param name="logger">Records what could not be played.</param>
    /// <param name="installation">
    /// Says where the shipped files are. A host without one has no sounds to find, and stays silent.
    /// </param>
    public CaptureSounds(
        ICaptureSettings settings,
        ISoundPlayer? player = null,
        ILogger<CaptureSounds>? logger = null,
        IInstallation? installation = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _player = player;
        _logger = logger ?? NullLogger<CaptureSounds>.Instance;
        _baseDirectory = installation?.ResourceDirectory;

        var current = settings.Current;
        _last = (current.HotkeySound, current.HotkeySoundVolume);
        settings.Changed += OnSettingsChanged;
    }

    /// <summary>The file of an announcement in a sound mode, or <c>null</c> where the mode has none.</summary>
    /// <param name="mode">The setting: <c>none</c>, <c>sound</c> or <c>voice</c>.</param>
    /// <param name="sound">The announcement.</param>
    /// <param name="baseDirectory">Where the <c>Sounds</c> folder is.</param>
    public static string? FilePath(string mode, CaptureSound sound, string baseDirectory)
    {
        var folder = mode.ToLowerInvariant() switch
        {
            "voice" => "Voice",
            "sound" => "Simple",
            _ => null,
        };

        // The tones say "started" and "stopped"; only a voice can say why nothing started.
        if (folder is null || (folder == "Simple" && sound is CaptureSound.NoProcess or CaptureSound.MoreThanOneProcess))
        {
            return null;
        }

        return Path.Combine(baseDirectory, "Sounds", folder, sound + ".mp3");
    }

    /// <summary>Plays an announcement, if the settings ask for one; returns at once.</summary>
    /// <param name="sound">The announcement.</param>
    public void Play(CaptureSound sound)
    {
        if (_player is null || _baseDirectory is null || !_player.Availability.IsAvailable)
        {
            return;
        }

        var settings = _settings.Current;

        if (FilePath(settings.HotkeySound, sound, _baseDirectory) is not { } path)
        {
            return;
        }

        try
        {
            _player.Play(path, Math.Clamp(settings.HotkeySoundVolume / 100d, 0, 1));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The port promises not to throw; a player that does still must not end a capture.
            _logger.LogWarning(exception, "The sound {Sound} could not be played.", sound);
        }
    }

    private void OnSettingsChanged(CaptureSettingsDto settings)
    {
        var now = (settings.HotkeySound, settings.HotkeySoundVolume);

        if (now == _last)
        {
            return;
        }

        _last = now;
        Play(CaptureSound.CaptureStarted);
    }
}
