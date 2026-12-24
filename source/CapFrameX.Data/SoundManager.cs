using CapFrameX.Contracts.Configuration;
using CapFrameX.Extensions.NetStandard;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace CapFrameX.Data
{
    public class SoundManager
    {
        /// <summary>
        /// The sounds a mode can play. Simple mode has no announcement for "no process" and "more
        /// than one process" (<see cref="PlaySound"/> skips them).
        /// </summary>
        private static readonly (SoundMode Mode, Sound Sound)[] SoundFiles =
        {
            (SoundMode.Voice, Sound.CaptureStarted),
            (SoundMode.Simple, Sound.CaptureStarted),
            (SoundMode.Voice, Sound.CaptureStopped),
            (SoundMode.Simple, Sound.CaptureStopped),
            (SoundMode.Voice, Sound.MoreThanOneProcess),
            (SoundMode.Voice, Sound.NoProcess),
        };

        private readonly Dictionary<string, AudioFileReader> _audioFileDictionary
            = new Dictionary<string, AudioFileReader>(SoundFiles.Length);
        private readonly object _playbackLock = new object();
        private readonly IAppConfiguration _configuration;
        private readonly ILogger<SoundManager> _logger;

        /// <summary>Whoever takes a device out of this field (interlocked) disposes it.</summary>
        private WaveOut _activeDevice;

        public SoundMode SoundMode
        {
            get => Enum.TryParse(_configuration.HotkeySoundMode, out SoundMode soundMode) ? soundMode : SoundMode.Voice;
            set
            {
                _configuration.HotkeySoundMode = value.ConvertToString();
            }
        }

        public double Volume
        {
            get
            {
                switch (SoundMode)
                {
                    case SoundMode.Voice:
                        return _configuration.VoiceSoundLevel;
                    case SoundMode.Simple:
                        return _configuration.SimpleSoundLevel;
                    default:
                        return 0;
                }
            }
            set
            {
                switch (SoundMode)
                {
                    case SoundMode.Voice:
                        _configuration.VoiceSoundLevel = value;
                        break;
                    case SoundMode.Simple:
                        _configuration.SimpleSoundLevel = value;
                        break;
                    default:
                        break;
                }
            }
        }

        public string[] AvailableSoundModes => Enum.GetNames(typeof(SoundMode));

        public SoundManager(IAppConfiguration configuration, ILogger<SoundManager> logger)
        {
            _configuration = configuration;
            _logger = logger;

            foreach (var (mode, sound) in SoundFiles)
            {
                var path = GetSoundFilePath(mode, sound);
                try
                {
                    _audioFileDictionary.Add(path, new AudioFileReader(path));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while loading the sound file {Path}.", path);
                }
            }
        }

        /// <summary>
        /// The sound file of a mode, in the Sounds folder beside the executable. Never relative to
        /// the working directory: the autostart task of 1.8.x started CapFrameX in System32, as a
        /// shortcut with another "Start in" folder or a launcher still can, and then every sound
        /// failed to load (crash reports of 1.8.6.2).
        /// </summary>
        internal static string GetSoundFilePath(SoundMode mode, Sound sound)
            => Path.Combine(AppContext.BaseDirectory, "Sounds", mode.ConvertToString(), $"{sound.ConvertToString()}.mp3");

        public void PlaySound(Sound sound)
        {
            if ((SoundMode is SoundMode.Simple && (sound == Sound.MoreThanOneProcess || sound == Sound.NoProcess)) || SoundMode is SoundMode.None)
                return;

            var currentSoundMode = SoundMode;
            double currentVolume = Volume;
            var path = GetSoundFilePath(currentSoundMode, sound);

            // Missing when the file could not be loaded at construction time. Reported instead of
            // thrown, so a missing sound file cannot take an ongoing capture with it.
            if (!_audioFileDictionary.TryGetValue(path, out var audioFile))
            {
                _logger.LogError("No audio file loaded for {path}.", path);
                return;
            }

            // WaveOut (WaveOutEvent before NAudio 3) signals playback through its own thread and
            // needs no message pump, so this no longer runs through the dispatcher: playing a sound
            // is not the UI thread's business, and it used to block whoever asked for it —
            // including the hotkey path.
            try
            {
                lock (_playbackLock)
                {
                    // One announcement at a time. The readers are shared instances, so a second
                    // device playing the same file would fight over its position — and the
                    // previous device has to be released either way: every call used to leak a
                    // WaveOut handle plus its playback thread.
                    DisposeActiveDevice();

                    var outputDevice = new WaveOut();
                    try
                    {
                        outputDevice.PlaybackStopped += (_, __) => OnPlaybackStopped(outputDevice);
                        audioFile.Position = 0;
                        outputDevice.Init(audioFile);
                        outputDevice.Volume = (float)currentVolume;
                        // Before Play, so that PlaybackStopped always finds the device.
                        Volatile.Write(ref _activeDevice, outputDevice);
                        outputDevice.Play();
                    }
                    catch
                    {
                        // Nothing is playing, so nothing will raise PlaybackStopped to release it.
                        // Without this, an unavailable audio device leaks one handle per press.
                        Interlocked.CompareExchange(ref _activeDevice, null, outputDevice);
                        DisposeDevice(outputDevice);
                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error while playing sound {sound.ConvertToString()}.");
            }
        }

        /// <summary>
        /// Must not take <see cref="_playbackLock"/>: it can run on NAudio's playback thread, and
        /// <see cref="PlaySound"/> waits for that thread under the lock when it disposes the device.
        /// </summary>
        private void OnPlaybackStopped(WaveOut device)
        {
            // Otherwise a newer sound has already taken over and disposed this device.
            if (ReferenceEquals(Interlocked.CompareExchange(ref _activeDevice, null, device), device))
                DisposeDevice(device);
        }

        /// <summary>Caller holds <see cref="_playbackLock"/>.</summary>
        private void DisposeActiveDevice()
        {
            var device = Interlocked.Exchange(ref _activeDevice, null);

            if (device != null)
                DisposeDevice(device);
        }

        private void DisposeDevice(WaveOut device)
        {
            try
            {
                // Stops playback as well.
                device.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while releasing the audio output device.");
            }
        }
    }

    public enum Sound
    {
        Unknown,
        CaptureStarted,
        CaptureStopped,
        NoProcess,
        MoreThanOneProcess
    }

    public enum SoundMode
    {
        None,
        Simple,
        Voice
    }
}
