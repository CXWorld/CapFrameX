using CapFrameX.Capture.Contracts;
using CapFrameX.Configuration;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Logging;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Contracts.Update;
using CapFrameX.Data;
using CapFrameX.MVVM.Dialogs;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.ViewModel;
using Hardcodet.Wpf.TaskbarNotification;
using MaterialDesignThemes.Wpf;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using Prism.Ioc;
using Prism.Navigation.Regions;
using Prism.Navigation.Regions.Behaviors;
using System;
using System.IO;
using System.Reactive.Subjects;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The main window asks before it closes with unsaved changes of the overlay profile. It was brought to
    /// the front while its Closing event was still raised, which WPF refuses with an exception: nobody was
    /// asked, and the window never closed again.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class ShellClosingTest
    {
        private readonly Mock<IOverlayProfileChangeTracker> _changes = new Mock<IOverlayProfileChangeTracker>();
        private readonly Mock<IUpdateService> _updates = new Mock<IUpdateService>();
        private UpdateViewModel _updateViewModel;
        private string _folder;
        private Shell _shell;
        private TaskbarIcon _tray;
        private bool _closed;

        [TestInitialize]
        public void Initialize()
        {
            ProvideRegions();
            _folder = Path.Combine(Path.GetTempPath(), "cfx-shell-closing-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _changes.SetupGet(changes => changes.HasPendingChanges).Returns(true);
            var paths = new Mock<IPathService>();
            paths.SetupGet(path => path.ConfigFolder).Returns(_folder);
            _updates.SetupGet(service => service.StatusStream)
                .Returns(new BehaviorSubject<UpdateStatus>(new UpdateStatus(EUpdateState.ReadyToInstall, new UpdatePackageInfo { Version = new Version(1, 9, 5, 0) }, 1d)));
            _updates.SetupGet(service => service.AvailablePackages).Returns(Array.Empty<UpdatePackageInfo>());
            _updates.Setup(service => service.StartInstallAfterExit()).Returns(true);
            _updateViewModel = new UpdateViewModel(_updates.Object, Mock.Of<IAppConfiguration>(), Mock.Of<IAppVersionProvider>(),
                NullLogger<UpdateViewModel>.Instance, () => false);
            _shell = new Shell(Mock.Of<ISettingsStorage>(), Mock.Of<IAppConfiguration>(), paths.Object, _updateViewModel, new EventAggregator(),
                _changes.Object, new Lazy<IOverlayEntryProvider>(Mock.Of<IOverlayEntryProvider>), new Lazy<CaptureManager>(CreateCaptureManager));
            _tray = (TaskbarIcon)_shell.FindName("SystemTray");
            _tray.Visibility = Visibility.Collapsed;
            _shell.Closed += (_, _) => _closed = true;
            // Cloaked, so the test does not appear on the screen.
            MainWindowReveal.ShowCloaked(_shell, WindowState.Normal, TimeSpan.FromMinutes(5));
            WaitUntil(() => _shell.IsLoaded);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _changes.SetupGet(changes => changes.HasPendingChanges).Returns(false);
            _tray.Dispose();
            _shell.Close();
            WaitUntil(() => _closed);
            Directory.Delete(_folder, true);
            ContainerLocator.ResetContainer();
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void UnsavedOverlayProfile_IsAskedForAndTheWindowCloses(bool inTheTray)
        {
            if (inTheTray)
                _shell.Hide();

            _shell.Close();

            Answer(UnsavedOverlayProfileDialogResult.ExitWithoutSaving);
            Assert.IsTrue(WaitUntil(() => _closed), "The window stayed open.");
        }

        [TestMethod]
        public void ClosingCanBeCancelledAndRepeated()
        {
            _shell.Close();
            Answer(UnsavedOverlayProfileDialogResult.Cancel);
            WaitUntil(() => false, TimeSpan.FromSeconds(1));
            Assert.IsFalse(_closed);

            _shell.Close();
            Answer(UnsavedOverlayProfileDialogResult.ExitWithoutSaving);
            Assert.IsTrue(WaitUntil(() => _closed), "The window stayed open.");
        }

        // An update used to shut the app down over the question, and the changes were gone.
        [TestMethod]
        public void DownloadedUpdate_StartsTheInstallerOnlyOnceTheUserAgreed()
        {
            _updateViewModel.TryInstallStagedUpdate();
            Answer(UnsavedOverlayProfileDialogResult.Cancel);
            WaitUntil(() => false, TimeSpan.FromSeconds(1));
            Assert.IsFalse(_closed);
            _updates.Verify(service => service.StartInstallAfterExit(), Times.Never);

            _updateViewModel.TryInstallStagedUpdate();
            Answer(UnsavedOverlayProfileDialogResult.ExitWithoutSaving);
            Assert.IsTrue(WaitUntil(() => _closed), "The window stayed open.");
            _updates.Verify(service => service.StartInstallAfterExit(), Times.Once);
        }

        // The settings, where an update is started, lie above every dialog of the window.
        [TestMethod]
        public void OpenSettings_DoNotCoverTheQuestion()
        {
            var settings = new PopupBox { StaysOpen = true, PopupContent = new Border { Width = 100, Height = 100 } };
            ((Grid)_shell.Content).Children.Add(settings);
            Assert.IsTrue(WaitUntil(() => settings.IsLoaded));
            settings.IsPopupOpen = true;

            _updateViewModel.TryInstallStagedUpdate();

            Answer(UnsavedOverlayProfileDialogResult.ExitWithoutSaving, () => Assert.IsFalse(settings.IsPopupOpen));
            Assert.IsTrue(WaitUntil(() => _closed), "The window stayed open.");
        }

        [TestMethod]
        public void ClosingByHandAfterACancelledUpdate_DoesNotStartTheInstaller()
        {
            int exits = 0;
            _shell.CloseApplication(() => ++exits > 0);
            Answer(UnsavedOverlayProfileDialogResult.Cancel);
            WaitUntil(() => false, TimeSpan.FromSeconds(1));

            _shell.Close();
            Answer(UnsavedOverlayProfileDialogResult.ExitWithoutSaving);

            Assert.IsTrue(WaitUntil(() => _closed), "The window stayed open.");
            Assert.AreEqual(0, exits);
        }

        // Someone who is being asked because of the X wants to leave, not to update.
        [TestMethod]
        public void UpdateReadyWhileTheWindowAsks_DoesNotStartTheInstaller()
        {
            int exits = 0;
            _shell.Close();
            _shell.CloseApplication(() => ++exits > 0);

            Answer(UnsavedOverlayProfileDialogResult.ExitWithoutSaving);

            Assert.IsTrue(WaitUntil(() => _closed), "The window stayed open.");
            Assert.AreEqual(0, exits);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void InstallerThatDoesNotStart_KeepsTheWindowOpen(bool unsavedChanges)
        {
            _changes.SetupGet(changes => changes.HasPendingChanges).Returns(unsavedChanges);
            _shell.CloseApplication(() => false);
            if (unsavedChanges)
                Answer(UnsavedOverlayProfileDialogResult.ExitWithoutSaving);

            WaitUntil(() => false, TimeSpan.FromSeconds(1));
            Assert.IsFalse(_closed);

            _changes.SetupGet(changes => changes.HasPendingChanges).Returns(false);
            _shell.Close();
            Assert.IsTrue(WaitUntil(() => _closed), "The window can no longer be closed.");
        }

        [TestMethod]
        public void ClosingForAnUpdateWithoutChanges_ClosesAtOnce()
        {
            _changes.SetupGet(changes => changes.HasPendingChanges).Returns(false);
            int exits = 0;

            _shell.CloseApplication(() => ++exits > 0);

            Assert.IsTrue(WaitUntil(() => _closed), "The window stayed open.");
            Assert.AreEqual(1, exits);
        }

        private void Answer(UnsavedOverlayProfileDialogResult answer, Action check = null)
        {
            var host = (DialogHost)_shell.FindName("ShellDialogHost");
            Assert.IsTrue(WaitUntil(() => host.IsOpen && host.CurrentSession != null), "Nobody was asked about the unsaved changes.");
            Assert.IsTrue(_shell.IsVisible);
            check?.Invoke();
            host.CurrentSession.Close(answer);
            WaitUntil(() => !host.IsOpen);
        }

        // The regions of the window stay empty.
        private static void ProvideRegions()
        {
            var container = new Mock<IContainerExtension>();
            var mappings = new RegionAdapterMappings();
            mappings.RegisterMapping(typeof(ContentControl), new ContentControlRegionAdapter(new RegionBehaviorFactory(container.Object)));
            container.Setup(provider => provider.Resolve(typeof(DelayedRegionCreationBehavior))).Returns(() => new DelayedRegionCreationBehavior(mappings));
            ContainerLocator.SetContainerExtension(container.Object);
        }

        private static CaptureManager CreateCaptureManager()
        {
            var capture = new Mock<ICaptureService>();
            capture.SetupGet(service => service.IsCaptureModeActiveStream).Returns(new Subject<bool>());
            return new CaptureManager(capture.Object, Mock.Of<ISensorService>(), Mock.Of<IOverlayService>(), null, null,
                NullLogger<CaptureManager>.Instance, Mock.Of<IAppConfiguration>(), Mock.Of<IRTSSService>(), Mock.Of<ISensorConfig>(),
                null, null, null, Mock.Of<ILogEntryManager>());
        }

        private static bool WaitUntil(Func<bool> condition, TimeSpan? timeout = null)
        {
            var end = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
            while (!condition() && DateTime.UtcNow < end)
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
                Dispatcher.PushFrame(frame);
                timer.Stop();
            }
            return condition();
        }
    }
}
