using CapFrameX.Configuration;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.MVVM;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Data;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.MVVM.Dialogs;
using CapFrameX.View.UITracker;
using CapFrameX.ViewModel;
using MaterialDesignThemes.Wpf;
using Prism.Events;
using Serilog;
using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace CapFrameX
{
    ///// <summary>
    ///// Interaction logic for Shell.xaml
    /// </summary>
    public partial class Shell : Window, IShell
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);

        [DllImport("user32.dll")]
        private static extern bool EnableMenuItem(IntPtr hMenu, uint uIDEnableItem, uint uEnable);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private const uint SC_CLOSE = 0xF060;
        private const uint MF_BYCOMMAND = 0x00000000;
        private const uint MF_GRAYED = 0x00000001;
        private const uint MF_ENABLED = 0x00000000;

        private void SetCloseButtonEnabled(bool enabled)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var hMenu = GetSystemMenu(hwnd, false);

            EnableMenuItem(hMenu, SC_CLOSE, MF_BYCOMMAND | (enabled ? MF_ENABLED : MF_GRAYED));
        }

        public ContentControl GlobalScreenshotArea => ScreenshotArea;

        public bool IsGpuAccelerationActive { get; set; }

        private bool _isShuttingDown = false;
        private bool _isReadyToClose = false;
        private Func<bool> _beforeExit;
        private bool _isTaskbarIconRefreshed = false;
        private WindowState _shownWindowState;
        private View.OverlayDesignerWindow[] _closingDesigners;

        private readonly ISettingsStorage _settingsStorage;
        private readonly IAppConfiguration _appConfiguration;
        private readonly IPathService _pathService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IOverlayProfileChangeTracker _overlayProfileChangeTracker;
        private readonly Lazy<IOverlayEntryProvider> _overlayEntryProvider;
        private readonly Lazy<CaptureManager> _captureManager;

        private bool? _lastPublishedContentVisibility;

        private GridLength ColumnAWidthSaved { get; set; }

        public Shell(ISettingsStorage settingsStorage, IAppConfiguration appConfiguration,
            IPathService pathService,
            UpdateViewModel updateViewModel, IEventAggregator eventAggregator,
            IOverlayProfileChangeTracker overlayProfileChangeTracker,
            Lazy<IOverlayEntryProvider> overlayEntryProvider, Lazy<CaptureManager> captureManager)
        {
            _eventAggregator = eventAggregator;
            _appConfiguration = appConfiguration;
            _overlayProfileChangeTracker = overlayProfileChangeTracker;
            _overlayEntryProvider = overlayEntryProvider;
            _captureManager = captureManager;
            using (StartupPerformanceLogger.Measure("Shell XAML and resource initialization"))
            {
                InitializeComponent();
            }

            _settingsStorage = settingsStorage;
            _pathService = pathService;
            Closing += Shell_Closing;

            // Only the DialogHost gets the update view model; the regions bring their own view
            // models along, so nothing else in the shell is affected by this DataContext.
            UpdateDialogHost.DataContext = updateViewModel;
            updateViewModel.CloseApplication = CloseApplication;

            if (PortableModeDetector.IsPortableMode)
            {
                Title = "CapFrameX Portable";
            }

            using (StartupPerformanceLogger.Measure("Shell window state tracker initialization"))
            {
                // Start tracking the Window instance.
                var windowStateTracker = new WindowStateTracker(_pathService.ConfigFolder);
                windowStateTracker.Tracker.Track(this);
                RememberShownWindowState();
                StateChanged += Resize;

                // Both hooks are needed: plain minimize only changes WindowState,
                // minimize to tray additionally calls Hide() (IsVisible).
                StateChanged += (s, e) => PublishContentVisibility();
                IsVisibleChanged += (s, e) => PublishContentVisibility();

                // Start tracking column width
                var columnAWidthTracker = new ColumnWidthTracker(this, _pathService.ConfigFolder);
                var columnBWidthTracker = new ColumnWidthTracker(this, _pathService.ConfigFolder);

                columnAWidthTracker.Tracker.Track(LeftColumn);
                columnBWidthTracker.Tracker.Track(RightColumn);
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            HwndSource source = (HwndSource)PresentationSource.FromVisual(this);

            if (source != null)
            {
                //source.AddHook(new HwndSourceHook(HandleMessages));
                source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                FitRestoreBoundsToWorkArea(source.Handle);
            }

            base.OnSourceInitialized(e);
            IconHelper.RemoveIcon(this);
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);

            if (_isTaskbarIconRefreshed)
                return;

            _isTaskbarIconRefreshed = true;
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                new Action(() => IconHelper.RefreshTaskbarIcon(this)));
        }

        /// <summary>
        /// Keeps the restored window inside the work area of its monitor. The saved size may come
        /// from a larger display or a lower scaling (the default of 1488x768 too): on a 1920x1080
        /// display at 150 % the work area is 1280x672, and the window hung over its edges.
        /// </summary>
        private void FitRestoreBoundsToWorkArea(IntPtr hwnd)
        {
            try
            {
                var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
                    return;

                var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
                var workArea = new Rect(
                    info.rcWork.Left / dpi.DpiScaleX,
                    info.rcWork.Top / dpi.DpiScaleY,
                    (info.rcWork.Right - info.rcWork.Left) / dpi.DpiScaleX,
                    (info.rcWork.Bottom - info.rcWork.Top) / dpi.DpiScaleY);
                if (workArea.IsEmpty || workArea.Width <= 0 || workArea.Height <= 0)
                    return;

                if (!double.IsNaN(Width) && Width > workArea.Width)
                    Width = Math.Max(MinWidth, workArea.Width);
                if (!double.IsNaN(Height) && Height > workArea.Height)
                    Height = Math.Max(MinHeight, workArea.Height);

                double width = double.IsNaN(Width) ? ActualWidth : Width;
                double height = double.IsNaN(Height) ? ActualHeight : Height;
                if (!double.IsNaN(Left) && Left + width > workArea.Right)
                    Left = Math.Max(workArea.Left, workArea.Right - width);
                if (!double.IsNaN(Top) && Top + height > workArea.Bottom)
                    Top = Math.Max(workArea.Top, workArea.Bottom - height);
                if (!double.IsNaN(Left) && Left < workArea.Left)
                    Left = workArea.Left;
                if (!double.IsNaN(Top) && Top < workArea.Top)
                    Top = workArea.Top;
            }
            catch (Exception ex)
            {
                Log.Logger.Warning(ex, "Could not fit the main window into the work area.");
            }
        }

        private void RememberShownWindowState()
        {
            if (WindowState != WindowState.Minimized)
                _shownWindowState = WindowState;
        }

        /// <summary>
        /// Shows the window as it was before it was minimized or hidden in the tray.
        /// </summary>
        public void BringToFront()
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = _shownWindowState;
            Activate();
        }

        private void Resize(object sender, EventArgs e)
        {
            RememberShownWindowState();

            if (WindowState == WindowState.Minimized && (ConfigurationProvider.AppConfiguration?.MinimizeToTray ?? true))
            {
                Hide();
            }
        }

        /// <summary>
        /// Lets view models pause work whose output nobody can see (e.g. the info tab's
        /// live telemetry). Visibility is the criterion, not focus: CapFrameX running on
        /// a second monitor with a game focused on the first display must keep updating.
        /// </summary>
        private void PublishContentVisibility()
        {
            bool isContentVisible = IsVisible && WindowState != WindowState.Minimized;
            if (_lastPublishedContentVisibility == isContentVisible)
                return;

            _lastPublishedContentVisibility = isContentVisible;
            _eventAggregator.GetEvent<PubSubEvent<AppMessages.ShellVisibilityChanged>>()
                .Publish(new AppMessages.ShellVisibilityChanged(isContentVisible));
        }

        private void SystemTray_TrayLeftMouseDownClick(object sender, RoutedEventArgs e)
        {
            if (!IsVisible || WindowState == WindowState.Minimized)
                BringToFront();
            else if (ConfigurationProvider.AppConfiguration?.MinimizeToTray ?? true)
                Hide();
            else
                WindowState = WindowState.Minimized;
        }

        private void ShowMainWindow_Click(object sender, RoutedEventArgs e)
        {
            BringToFront();
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void GridSplitter_PreviewMouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // Drag-resizing keeps the column's MinWidth floor (so the control area
            // can't be squeezed below its default width), but the double-click
            // hide/show toggle deliberately bypasses that floor to fully collapse it.
            if (LeftColumn.ActualWidth > 8)
            {
                ColumnAWidthSaved = LeftColumn.Width;
                LeftColumn.MinWidth = 8;
                LeftColumn.Width = new GridLength(8, GridUnitType.Pixel);
            }
            else
            {
                LeftColumn.Width = ColumnAWidthSaved;
                LeftColumn.MinWidth = 400;
            }
        }

        /// <summary>
        /// Closes the window as its X does, with all its questions. <paramref name="beforeExit"/> runs once
        /// nothing holds the exit back any more; if it returns false, the window stays open.
        /// </summary>
        public void CloseApplication(Func<bool> beforeExit)
        {
            // The window is already closing; that attempt decides.
            if (_isShuttingDown)
                return;

            _beforeExit = beforeExit;
            Close();
        }

        /// <returns>False if the window has to stay open.</returns>
        private bool RunBeforeExit()
        {
            var beforeExit = _beforeExit;
            _beforeExit = null;
            return beforeExit == null || beforeExit();
        }

        private async void Shell_Closing(object sender, CancelEventArgs e)
        {
            if (_isReadyToClose)
            {
                // Allow the window to close normally
                return;
            }

            if (_isShuttingDown)
            {
                // Already waiting for save; prevent multiple attempts to close
                e.Cancel = true;
                return;
            }

            bool saveOverlayProfile = false;
            bool closeWasDeferred = false;
            // Owned windows do not receive a cancellable Closing event when their owner
            // closes. Resolve designer edits before the shell starts its shutdown sequence.
            var designers = OwnedWindows.OfType<View.OverlayDesignerWindow>()
                .Where(window => window.RequiresCloseConfirmation).ToArray();
            if (designers.Length > 0)
            {
                await BeginDeferredClose(e);
                closeWasDeferred = true;
                foreach (var designer in designers)
                {
                    try
                    {
                        if (!await designer.PrepareCloseAsync())
                        {
                            AbortDeferredClose();
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Error(ex, "Error while resolving overlay designer changes during shutdown.");
                        AbortDeferredClose();
                        return;
                    }
                }
            }
            if (_overlayProfileChangeTracker.HasPendingChanges)
            {
                await BeginDeferredClose(e);
                closeWasDeferred = true;

                BringToFront();

                UnsavedOverlayProfileDialogResult result;
                try
                {
                    result = await ShowUnsavedOverlayProfileDialogAsync();
                }
                catch (Exception ex)
                {
                    Log.Logger.Error(ex, "Error while showing the unsaved overlay profile dialog.");
                    AbortDeferredClose();
                    return;
                }

                if (result == UnsavedOverlayProfileDialogResult.Cancel)
                {
                    AbortDeferredClose();
                    return;
                }

                saveOverlayProfile = result == UnsavedOverlayProfileDialogResult.SaveAndExit;
            }

            if (_captureManager.Value.IsBusy)
            {
                await BeginDeferredClose(e);
                closeWasDeferred = true;
                try
                {
                    await Task.Run(_captureManager.Value.FinishCapture);
                }
                catch (Exception ex)
                {
                    Log.Logger.Error(ex, "Error while finishing the running capture during shutdown.");
                }
            }

            Task pendingSave = Task.CompletedTask;
            if (_settingsStorage is JsonSettingsStorage jsonStorage)
            {
                pendingSave = jsonStorage.WaitForPendingSaveAsync();
            }

            if (!saveOverlayProfile && pendingSave.IsCompleted)
            {
                if (closeWasDeferred)
                    CompleteDeferredClose();
                else
                    e.Cancel = !RunBeforeExit();

                return;
            }

            if (!closeWasDeferred)
                await BeginDeferredClose(e);

            if (saveOverlayProfile)
            {
                try
                {
                    await _overlayEntryProvider.Value.SaveOverlayEntriesToJson(
                        _appConfiguration.OverlayEntryConfigurationFile);
                }
                catch (Exception ex)
                {
                    Log.Logger.Error(ex, "Error while saving the overlay profile during shutdown.");
                }

                if (_overlayProfileChangeTracker.HasPendingChanges)
                {
                    try
                    {
                        await ShowOverlayProfileSaveErrorDialogAsync();
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Error(ex, "Error while showing the overlay profile save failure dialog.");
                    }

                    AbortDeferredClose();
                    return;
                }
            }

            try
            {
                await pendingSave;
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while waiting for settings to save.");
            }

            CompleteDeferredClose();
        }

        private async Task<UnsavedOverlayProfileDialogResult> ShowUnsavedOverlayProfileDialogAsync()
        {
            object result = await ShellDialogHost.ShowDialog(new UnsavedOverlayProfileDialog());

            return result is UnsavedOverlayProfileDialogResult dialogResult
                ? dialogResult
                : UnsavedOverlayProfileDialogResult.Cancel;
        }

        private async Task ShowOverlayProfileSaveErrorDialogAsync()
        {
            var dialog = new MessageDialog
            {
                DataContext = new
                {
                    MessageText = CxLang.T("Shell_OverlayProfileCouldNotBeSaved")
                }
            };

            await ShellDialogHost.ShowDialog(dialog);
        }

        private async Task BeginDeferredClose(CancelEventArgs e)
        {
            e.Cancel = true;
            _isShuttingDown = true;
            if (_closingDesigners == null)
            {
                // DialogHost is local to one window. Freeze every designer, including clean
                // ones, while prompts and settings saves in the shell await user input or I/O.
                _closingDesigners = OwnedWindows.OfType<View.OverlayDesignerWindow>().ToArray();
                foreach (var designer in _closingDesigners)
                    designer.SetOwnerClosing(true);
            }
            SetCloseButtonEnabled(false);
            ClosePopups(this);

            // Show() and Close() throw while the Closing event is still being raised.
            await System.Windows.Threading.Dispatcher.Yield();
        }

        // They lie above every dialog of the window, and an update is started from the settings popup.
        private static void ClosePopups(DependencyObject parent)
        {
            if (parent is PopupBox popup)
                popup.IsPopupOpen = false;

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                ClosePopups(VisualTreeHelper.GetChild(parent, i));
        }

        private void AbortDeferredClose()
        {
            _beforeExit = null;
            _isShuttingDown = false;
            if (_closingDesigners != null)
            {
                foreach (var designer in _closingDesigners)
                    designer.SetOwnerClosing(false);
                _closingDesigners = null;
            }
            SetCloseButtonEnabled(true);
        }

        private void CompleteDeferredClose()
        {
            if (!RunBeforeExit())
            {
                AbortDeferredClose();
                return;
            }

            _isReadyToClose = true;
            _isShuttingDown = false;
            SetCloseButtonEnabled(true);

            Close();  // Retry closing after asynchronous saves complete
        }
    }
}
