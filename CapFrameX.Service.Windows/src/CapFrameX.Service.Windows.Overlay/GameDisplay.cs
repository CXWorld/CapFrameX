#nullable enable

using System;
using System.Runtime.InteropServices;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>The display a game is on, by the largest window it shows.</summary>
internal sealed class GameDisplay
{
    private const uint NearestMonitor = 2;
    private const uint OwnerWindow = 4;

    private int _processId;
    private nint _window;
    private string? _display;

    /// <summary>
    /// The display's device name (<c>\\.\DISPLAY1</c>); the last one while the game is minimized, <c>null</c> where it has shown no
    /// window yet.
    /// </summary>
    public string? Of(int processId)
    {
        if (processId != _processId)
        {
            (_processId, _window, _display) = (processId, 0, null);
        }

        // The window is looked for again only when it is gone; where it is, is asked every time.
        if (_window == 0 || !IsWindowVisible(_window) || !Owns(processId, _window))
        {
            _window = LargestWindow(processId);
        }

        if (_window != 0 && !IsIconic(_window))
        {
            var information = new MonitorInformation { Size = Marshal.SizeOf<MonitorInformation>() };

            if (GetMonitorInfoW(MonitorFromWindow(_window, NearestMonitor), ref information))
            {
                _display = information.Device;
            }
        }

        return _display;
    }

    private static bool Owns(int processId, nint window)
    {
        _ = GetWindowThreadProcessId(window, out var owner);

        return owner == processId;
    }

    private static nint LargestWindow(int processId)
    {
        nint largest = 0;
        long area = 0;

        EnumWindows(
            (window, _) =>
            {
                if (Owns(processId, window) && IsWindowVisible(window) && GetWindow(window, OwnerWindow) == 0 && GetWindowRect(window, out var rect))
                {
                    var size = (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);

                    if (size > area)
                    {
                        (largest, area) = (window, size);
                    }
                }

                return true;
            },
            0);

        return largest;
    }

    private delegate bool WindowSeen(nint window, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInformation
    {
        public int Size;
        public Rect Monitor, WorkArea;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowSeen seen, nint parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint relation);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInformation information);
}
