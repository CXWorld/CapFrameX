using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Data;
using CapFrameX.Monitoring.Contracts;
using Microsoft.Extensions.Logging;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CapFrameX.Overlay
{
    /// <summary>
    /// The program behind "Preview" on the Overlay page: vkcube, a small Vulkan window. RTSS draws into
    /// every program, the CapFrameX renderers do not: they follow the target CapFrameX selected, so the
    /// preview reports its process (<see cref="IProcessService.PreviewProcessId"/>). The hook-free overlay
    /// is a window at a corner of the display, so the preview's window is moved below it. A preview on
    /// the ignore list could never be the target, so opening it takes it off.
    /// </summary>
    public sealed class OverlayPreviewApp
    {
        internal const string ExecutableName = "vkcube.exe";

        // --present_mode 2 = VK_PRESENT_MODE_FIFO_KHR (V-Sync, ~60fps)
        private const string Arguments = "--present_mode 2 --width 520 --height 820";
        private const int WindowTimeoutMs = 5000;
        private const int WindowPollMs = 50;

        private readonly IProcessService _processService;
        private readonly IAppConfiguration _appConfiguration;
        private readonly ProcessList _processList;
        private readonly CaptureManager _captureManager;
        private readonly ILogger<OverlayPreviewApp> _logger;
        private readonly object _placementLock = new object();
        private volatile Process _process;

        public OverlayPreviewApp(IRTSSService processService, IAppConfiguration appConfiguration,
            ProcessList processList, CaptureManager captureManager, ILogger<OverlayPreviewApp> logger)
        {
            _processService = processService;
            _appConfiguration = appConfiguration;
            _processList = processList;
            _captureManager = captureManager;
            _logger = logger;

            // An open preview follows a switch to the hook-free overlay and a new place of it.
            _appConfiguration.OnValueChanged
                .Where(x => x.key == nameof(IAppConfiguration.OverlayRenderer)
                         || x.key == nameof(IAppConfiguration.OsdAnchor)
                         || x.key == nameof(IAppConfiguration.HookFreeDisplayDeviceName))
                .Subscribe(_ => PlaceWindowInBackground());
        }

        public void Start()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "3d-test-app", ExecutableName);
            if (!File.Exists(path))
            {
                _logger.LogWarning("Overlay preview: {path} is missing", path);
                return;
            }

            StopIgnoring();

            try
            {
                var process = Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    Arguments = Arguments,
                    UseShellExecute = false
                });
                if (process != null)
                    Follow(process);
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                _logger.LogWarning(ex, "Overlay preview: {path} could not be started", path);
            }
        }

        /// <summary>
        /// Takes the preview off the ignore list, as "Remove from ignore list" on the Capture page does.
        /// Neither the bundled list nor the server's can do it: both only add what is missing. PresentMon
        /// gets the list on its command line, hence the restart, and a running capture is left alone.
        /// </summary>
        internal void StopIgnoring()
        {
            var entry = _processList.FindProcessByName(ExecutableName);
            if (entry == null || !entry.IsBlacklisted)
                return;

            if (_captureManager.IsCapturing || _captureManager.DelayCountdownRunning || _captureManager.LockCaptureService)
            {
                _logger.LogInformation("Overlay preview: {process} stays on the ignore list during a capture", entry.Name);
                return;
            }

            _logger.LogInformation("Overlay preview: {process} was on the ignore list and is taken off it", entry.Name);
            entry.Whitelist();
            _ = _processList.Save();
            _captureManager.RestartCaptureService();
        }

        // The preview started last is the one that counts.
        internal void Follow(Process process)
        {
            int processId = process.Id;
            _process = process;
            _processService.PreviewProcessId = processId;
            process.Exited += (_, _) =>
            {
                // Windows reuses process IDs.
                if (_processService.PreviewProcessId == processId)
                    _processService.PreviewProcessId = 0;
            };
            // Raises Exited at once when the process has already ended.
            process.EnableRaisingEvents = true;
            PlaceWindowInBackground();
        }

        private void PlaceWindowInBackground()
        {
            if (_process != null && _appConfiguration.OverlayRenderer == EOverlayRenderer.HookFree)
                Task.Run(PlaceWindow);
        }

        private void PlaceWindow()
        {
            try
            {
                lock (_placementLock)
                {
                    IntPtr window = WaitForWindow(_process);
                    if (window == IntPtr.Zero || _appConfiguration.OverlayRenderer != EOverlayRenderer.HookFree)
                        return;

                    Rectangle display = GetDisplayBounds(_appConfiguration.HookFreeDisplayDeviceName);
                    // Windows resizes the window when it reaches a display of another scaling.
                    Size size = default;
                    for (int pass = 0; pass < 2 && GetWindowRect(window, out Rect rect) && rect.Size != size; pass++)
                    {
                        size = rect.Size;
                        Point position = GetWindowPosition(display, size, _appConfiguration.OsdAnchor);
                        SetWindowPos(window, IntPtr.Zero, position.X, position.Y, 0, 0, SwpNoSize | SwpNoActivate);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Overlay preview: the window could not be placed below the hook-free overlay");
            }
        }

        private static IntPtr WaitForWindow(Process process)
        {
            for (int waitedMs = 0; waitedMs < WindowTimeoutMs && !process.HasExited; waitedMs += WindowPollMs)
            {
                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero)
                    return process.MainWindowHandle;
                Thread.Sleep(WindowPollMs);
            }
            return IntPtr.Zero;
        }

        /// <summary>
        /// The corner of the display the hook-free overlay is anchored to (<see cref="IAppConfiguration.OsdAnchor"/>).
        /// It measures from the display's edges and ignores the taskbar, so the window does as well.
        /// </summary>
        internal static Point GetWindowPosition(Rectangle display, Size window, int anchor)
        {
            int x = anchor switch
            {
                1 or 3 => display.Right - window.Width,
                4 => display.Left + (display.Width - window.Width) / 2,
                _ => display.Left
            };
            int y = anchor is 2 or 3 ? display.Bottom - window.Height : display.Top;

            // A window larger than the display keeps its title bar on it.
            return new Point(Math.Max(x, display.Left), Math.Max(y, display.Top));
        }

        // The renderer falls back to the primary display in the same way (DisplayMonitorResolver).
        private static Rectangle GetDisplayBounds(string deviceName)
        {
            var screen = Screen.AllScreens.FirstOrDefault(candidate =>
                string.Equals(candidate.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            return (screen ?? Screen.PrimaryScreen).Bounds;
        }

        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoActivate = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public Size Size => new Size(Right - Left, Bottom - Top);
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr window, out Rect rect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
