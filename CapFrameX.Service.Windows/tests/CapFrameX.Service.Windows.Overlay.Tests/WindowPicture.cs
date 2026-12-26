using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>What a window of a test program shows, as Windows composes it, and nothing of the desktop around it.</summary>
internal sealed partial class WindowPicture
{
    private readonly byte[] _pixels; // BGRA, from the top
    private readonly int _width;
    private readonly int _height;

    /// <summary>A picture of pixels that are there already.</summary>
    internal WindowPicture(byte[] pixels, int width, int height) => (_pixels, _width, _height) = (pixels, width, height);

    /// <summary>Takes the client area of a program that does not know of scaled displays, in the pixels it counts in itself.</summary>
    public static WindowPicture Of(nint window)
    {
        using var view = new View(Unaware);
        Assert.True(GetClientRect(window, out var area) && area is { Right: > 0, Bottom: > 0 }, "the program has no window");

        var header = new BitmapInfo { Size = 40, Width = area.Right, Height = -area.Bottom, Planes = 1, BitCount = 32 };
        var context = CreateCompatibleDC(0);
        var bitmap = CreateDIBSection(context, in header, 0, out var bits, 0, 0);
        var previous = SelectObject(context, bitmap);

        try
        {
            Assert.True(PrintWindow(window, context, 3)); // the client area alone, with what the GPU drew
            var pixels = new byte[area.Right * area.Bottom * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);

            return new WindowPicture(pixels, area.Right, area.Bottom);
        }
        finally
        {
            SelectObject(context, previous);
            DeleteObject(bitmap);
            DeleteDC(context);
        }
    }

    /// <summary>
    /// Takes what the screen shows of the upper left part of a window's client area: with every window above it, and so with the
    /// overlay's, in the pixels of the display. Never anything that is not ours: where another program's window lies over it, the
    /// test fails and nothing was taken. The lower corners are left out, since they are round and show what is behind them.
    /// </summary>
    public static WindowPicture OnScreen(nint window, int width, int height)
    {
        using var view = new View(PerMonitorAware);
        Assert.True(GetClientRect(window, out var area) && area.Right >= width && area.Bottom > height, "the program's window is too small");
        area = new Rect { Right = width, Bottom = height };
        var corner = default(Point);
        ClientToScreen(window, ref corner);
        NothingForeignOver(window, corner, area);

        var header = new BitmapInfo { Size = 40, Width = area.Right, Height = -area.Bottom, Planes = 1, BitCount = 32 };
        var screen = GetDC(0);
        var context = CreateCompatibleDC(screen);
        var bitmap = CreateDIBSection(context, in header, 0, out var bits, 0, 0);
        var previous = SelectObject(context, bitmap);

        try
        {
            Assert.True(BitBlt(context, 0, 0, area.Right, area.Bottom, screen, corner.X, corner.Y, 0x00CC0020));
            NothingForeignOver(window, corner, area); // nor did anything come meanwhile
            var pixels = new byte[area.Right * area.Bottom * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);

            return new WindowPicture(pixels, area.Right, area.Bottom);
        }
        finally
        {
            SelectObject(context, previous);
            DeleteObject(bitmap);
            DeleteDC(context);
            _ = ReleaseDC(0, screen);
        }
    }

    /// <summary>
    /// Has this process count in the pixels of the display from its start, as the service's manifest does for the service: the
    /// overlay's window is made on a thread of its own, which goes by the process. A test that began with it would change what
    /// the ones after it see, so it holds for all of them, and each picture says for itself how it looks.
    /// </summary>
    [ModuleInitializer]
    internal static void KnowScaledDisplays() => SetProcessDpiAwarenessContext(PerMonitorAware);

    /// <summary>Where another picture of the same window differs from this one; <c>null</c> where it does nowhere.</summary>
    /// <param name="before">The other one.</param>
    public (int Left, int Top, int Right, int Bottom)? Differs(WindowPicture before)
    {
        Assert.Equal((before._width, before._height), (_width, _height));
        var (left, top, right, bottom) = (_width, _height, -1, -1);

        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                var at = ((y * _width) + x) * 4;

                if (Math.Abs(_pixels[at] - before._pixels[at]) + Math.Abs(_pixels[at + 1] - before._pixels[at + 1]) + Math.Abs(_pixels[at + 2] - before._pixels[at + 2]) > 60)
                {
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
                }
            }
        }

        return right < 0 ? null : (left, top, right, bottom);
    }

    /// <summary>Where a window's client area begins on its display, in pixels.</summary>
    public static (int X, int Y) Corner(nint window)
    {
        using var view = new View(PerMonitorAware);
        var corner = default(Point);
        ClientToScreen(window, ref corner);

        return (corner.X, corner.Y);
    }

    /// <summary>
    /// Looks at a grid of points whether the window there is the program's or one of this process. The overlay's own is passed over by
    /// the mouse and by this question alike.
    /// </summary>
    private static void NothingForeignOver(nint window, Point corner, Rect area)
    {
        const int step = 20;

        for (var y = 0; y < area.Bottom + step; y += step)
        {
            for (var x = 0; x < area.Right + step; x += step)
            {
                var there = WindowFromPoint(new Point { X = corner.X + Math.Min(x, area.Right - 1), Y = corner.Y + Math.Min(y, area.Bottom - 1) });
                var top = GetAncestor(there, 2);

                if (top != window && (GetWindowThreadProcessId(top, out var owner) == 0 || owner != Environment.ProcessId))
                {
                    Assert.Fail("Another program's window lies over the test program, so the screen does not show the test alone. No picture was taken.");
                }
            }
        }
    }

    private const nint Unaware = -1;
    private const nint PerMonitorAware = -4;

    /// <summary>How this thread counts pixels, until it is put back.</summary>
    private readonly struct View(nint context) : IDisposable
    {
        private readonly nint _before = SetThreadDpiAwarenessContext(context);

        public void Dispose() => SetThreadDpiAwarenessContext(_before);
    }

    public int Width => _width;

    public int Height => _height;

    /// <summary>The share of a part of the picture that differs from its lower left corner, where no design of the tests reaches.</summary>
    public double Drawn(double left, double top, double right, double bottom)
    {
        var plain = ((_height - 4) * _width + 4) * 4;
        int all = 0, drawn = 0;

        for (var y = (int)(top * _height); y < (int)(bottom * _height); y++)
        {
            for (var x = (int)(left * _width); x < (int)(right * _width); x++)
            {
                var at = ((y * _width) + x) * 4;
                all++;
                drawn += Enumerable.Range(0, 3).Any(channel => Math.Abs(_pixels[at + channel] - _pixels[plain + channel]) > 12) ? 1 : 0;
            }
        }

        return (double)drawn / all;
    }

    /// <summary>The share of the picture's columns that have a colour somewhere, give or take what smooths a line's edge.</summary>
    public double Across(byte red, byte green, byte blue, int within = 60)
    {
        var columns = 0;

        for (var x = 0; x < _width; x++)
        {
            for (var y = 0; y < _height; y++)
            {
                var at = ((y * _width) + x) * 4;

                if (Math.Abs(_pixels[at + 2] - red) < within && Math.Abs(_pixels[at + 1] - green) < within && Math.Abs(_pixels[at] - blue) < within)
                {
                    columns++;
                    break;
                }
            }
        }

        return (double)columns / _width;
    }

    /// <summary>
    /// The rectangle a plain ground of a colour covers: the columns and rows that have more than a few pixels of it. <c>null</c>
    /// where there is none.
    /// </summary>
    public (int Left, int Top, int Right, int Bottom)? Ground(byte red, byte green, byte blue, int within = 6)
    {
        var columns = new int[_width];
        var rows = new int[_height];

        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                var at = ((y * _width) + x) * 4;

                if (Math.Abs(_pixels[at + 2] - red) < within && Math.Abs(_pixels[at + 1] - green) < within && Math.Abs(_pixels[at] - blue) < within)
                {
                    columns[x]++;
                    rows[y]++;
                }
            }
        }

        const int few = 40;
        var (left, top) = (Array.FindIndex(columns, count => count > few), Array.FindIndex(rows, count => count > few));

        return left < 0 || top < 0
            ? null
            : (left, top, Array.FindLastIndex(columns, count => count > few) + 1, Array.FindLastIndex(rows, count => count > few) + 1);
    }

    /// <summary>
    /// How many white lines run through the middle of the picture from side to side: the upper and lower edge of a chart as wide
    /// as the picture, and its grid. One the curve lies on does not count, so there may be one or two fewer than were drawn.
    /// </summary>
    public int LinesAcross()
    {
        var lines = 0;
        var before = false;

        for (var y = 0; y < _height; y++)
        {
            int all = 0, white = 0;

            for (var x = _width / 10; x < _width * 9 / 10; x++)
            {
                var at = ((y * _width) + x) * 4;
                all++;
                white += _pixels.AsSpan(at, 3).ContainsAnyExceptInRange((byte)171, (byte)255) ? 0 : 1;
            }

            var line = white > all * 0.9;
            lines += line && !before ? 1 : 0;
            before = line;
        }

        return lines;
    }

    public void Save(string path)
    {
        using var file = new BinaryWriter(File.Create(path));
        file.Write("BM"u8);
        file.Write(54 + _pixels.Length);
        file.Write(0);
        file.Write(54);
        file.Write(40);
        file.Write(_width);
        file.Write(-_height);
        file.Write((short)1);
        file.Write((short)32);
        file.Write(new byte[24]);
        file.Write(_pixels);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant, Colors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref Point point);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint context);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint which);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out Rect area);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint window, nint context, uint flags);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint context);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint context, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint context, nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint context);
}
