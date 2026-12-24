using CapFrameX.Contracts.Configuration;
using CapFrameX.Data;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using NAudio.Wave;
using System;
using System.IO;
using System.Threading;

namespace CapFrameX.Test.Data
{
    /// <summary>
    /// The sound files are found beside the executable, not in the working directory: the
    /// autostart task of 1.8.x started CapFrameX in System32, and every sound failed to load
    /// (crash reports of 1.8.6.2).
    /// </summary>
    [TestClass]
    [DoNotParallelize] // changes the working directory of the process
    public class SoundManagerTest
    {
        [TestMethod]
        public void EverySoundFileLoadsWhateverTheWorkingDirectory()
        {
            var previousDirectory = Directory.GetCurrentDirectory();
            var foreignDirectory = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), "cfx-sound-cwd-" + Guid.NewGuid().ToString("N")));
            var logger = new Mock<ILogger<SoundManager>>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();

            try
            {
                Directory.SetCurrentDirectory(foreignDirectory.FullName);

                _ = new SoundManager(configuration.Object, logger.Object);
            }
            finally
            {
                Directory.SetCurrentDirectory(previousDirectory);
                foreignDirectory.Delete(recursive: true);
            }

            logger.Verify(log => log.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Never);
        }

        [TestMethod]
        public void TheSoundFilesLieInTheSoundsFolderBesideTheExecutable()
        {
            var soundFolder = Path.Combine(AppContext.BaseDirectory, "Sounds");

            foreach (var mode in new[] { SoundMode.Simple, SoundMode.Voice })
            {
                foreach (var sound in new[] { Sound.CaptureStarted, Sound.CaptureStopped })
                {
                    var path = SoundManager.GetSoundFilePath(mode, sound);

                    StringAssert.StartsWith(path, soundFolder);
                    Assert.IsTrue(File.Exists(path), path);
                }
            }

            Assert.IsTrue(File.Exists(SoundManager.GetSoundFilePath(SoundMode.Voice, Sound.NoProcess)));
            Assert.IsTrue(File.Exists(SoundManager.GetSoundFilePath(SoundMode.Voice, Sound.MoreThanOneProcess)));
        }

        /// <summary>
        /// Captures start and stop on a thread without a synchronization context, where NAudio
        /// raises PlaybackStopped on its playback thread. Since NAudio 3.4 Dispose waits for that
        /// thread, so a handler waiting for the caller of PlaySound would block both forever.
        /// </summary>
        [TestMethod]
        public void ASoundReplacesAPlayingOneWithoutBlocking()
        {
            if (WaveOut.DeviceCount == 0)
                Assert.Inconclusive("No audio output device.");

            var logger = new Mock<ILogger<SoundManager>>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            configuration.Object.HotkeySoundMode = nameof(SoundMode.Voice);
            configuration.Object.VoiceSoundLevel = 0;
            var soundManager = new SoundManager(configuration.Object, logger.Object);

            var worker = new Thread(() =>
            {
                for (int i = 0; i < 5; i++)
                {
                    soundManager.PlaySound(Sound.CaptureStarted);
                    soundManager.PlaySound(Sound.CaptureStopped);
                }
            })
            { IsBackground = true };
            worker.Start();

            Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(20)), "PlaySound did not return.");
            logger.Verify(log => log.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Never);
        }
    }
}
