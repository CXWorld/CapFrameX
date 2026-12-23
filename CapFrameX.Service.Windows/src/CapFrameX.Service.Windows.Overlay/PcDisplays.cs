#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>The displays of this PC as Windows lists them, under the names 1.9 shows (<c>DISPLAY1</c>).</summary>
internal static class PcDisplays
{
    private const uint Primary = 1;
    private const string Prefix = @"\\.\";

    /// <summary>The displays there are now, in Windows' order. The sizes are in pixels, since the service knows scaled displays.</summary>
    public static IReadOnlyList<OverlayDisplay> All()
    {
        var displays = new List<OverlayDisplay>();

        EnumDisplayMonitors(
            0,
            0,
            (nint monitor, nint _, nint _, nint _) =>
            {
                var information = new MonitorInformation { Size = Marshal.SizeOf<MonitorInformation>() };

                if (GetMonitorInfoW(monitor, ref information))
                {
                    var name = information.Device.StartsWith(Prefix, StringComparison.Ordinal) ? information.Device[Prefix.Length..] : information.Device;
                    var area = information.Monitor;

                    displays.Add(new OverlayDisplay(information.Device, name, area.Right - area.Left, area.Bottom - area.Top, (information.Flags & Primary) != 0));
                }

                return true;
            },
            0);

        return displays;
    }

    private delegate bool MonitorSeen(nint monitor, nint context, nint area, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInformation
    {
        public int Size;
        public Rect Monitor, WorkArea;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint context, nint clip, MonitorSeen seen, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool GetMonitorInfoW(nint monitor, ref MonitorInformation information);
}
