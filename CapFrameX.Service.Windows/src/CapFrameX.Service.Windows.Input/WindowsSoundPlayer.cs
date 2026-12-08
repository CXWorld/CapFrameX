using System.Collections.Concurrent;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;

namespace CapFrameX.Service.Input;

/// <summary>
/// Plays the capture's announcements on Windows: NAudio's <c>WaveOut</c>, as CapFrameX 1.x's
/// <c>SoundManager</c> does.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Returns at once: <c>WaveOut</c> plays on a thread of its own and needs no message loop, so
/// a hotkey press is not held up by the sound it causes.</item>
/// <item>One sound at a time. A file's reader is loaded once and shared, so a second device playing
/// the same file would fight over its position - and the previous device is released either way,
/// which 1.x learned from a leak of one handle and one thread per press.</item>
/// <item>A file that cannot be read or a machine without an output device is logged, never thrown:
/// a sound must not take a capture with it.</item>
/// </list>
/// </remarks>
public sealed class WindowsSoundPlayer : ISoundPlayer, IDisposable
{
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, AudioFileReader?> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private WaveOut? _active;

    /// <summary>Creates the player; files are read when first played.</summary>
    /// <param name="logger">Records what could not be played.</param>
    public WindowsSoundPlayer(ILogger<WindowsSoundPlayer>? logger = null)
    {
        _logger = logger ?? NullLogger<WindowsSoundPlayer>.Instance;
    }

    /// <inheritdoc />
    public PlatformAvailability Availability => PlatformAvailability.Available;

    /// <summary>Reads a sound file, or <c>null</c> where it cannot be read; for tests and diagnostics.</summary>
    /// <param name="path">The file.</param>
    public TimeSpan? Duration(string path) => Load(path)?.TotalTime;

    /// <inheritdoc />
    public void Play(string path, double volume)
    {
        if (Load(path) is not { } file)
        {
            return;
        }

        try
        {
            lock (_gate)
            {
                ReleaseActive();

                var device = new WaveOut();

                try
                {
                    device.PlaybackStopped += (_, _) => OnStopped(device);
                    file.Position = 0;
                    device.Init(file);
                    device.Volume = (float)Math.Clamp(volume, 0, 1);
                    device.Play();
                }
                catch
                {
                    // Nothing plays, so nothing raises PlaybackStopped to release it.
                    Release(device);
                    throw;
                }

                _active = device;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "'{Path}' could not be played.", path);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            ReleaseActive();
        }

        foreach (var file in _files.Values)
        {
            file?.Dispose();
        }

        _files.Clear();
    }

    private AudioFileReader? Load(string path) => _files.GetOrAdd(path, key =>
    {
        try
        {
            return new AudioFileReader(key);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The sound file '{Path}' could not be read.", key);

            return null;
        }
    });

    private void OnStopped(WaveOut device)
    {
        lock (_gate)
        {
            // A newer sound has taken over and released this device already.
            if (!ReferenceEquals(_active, device))
            {
                return;
            }

            _active = null;
        }

        Release(device);
    }

    /// <summary>Releases the playing device; the caller holds the lock.</summary>
    private void ReleaseActive()
    {
        var device = _active;
        _active = null;

        if (device is not null)
        {
            Release(device);
        }
    }

    private void Release(WaveOut device)
    {
        try
        {
            // Stops playback as well.
            device.Dispose();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The audio output device could not be released.");
        }
    }
}
