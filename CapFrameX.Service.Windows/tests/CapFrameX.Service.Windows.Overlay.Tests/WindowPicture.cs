using System.Runtime.InteropServices;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>What a window of a test program shows, as Windows composes it, and nothing of the desktop around it.</summary>
internal sealed partial class WindowPicture
{
    private readonly byte[] _pixels; // BGRA, from the top
    private readonly int _width;
    private readonly int _height;

    private WindowPicture(byte[] pixels, int width, int height) => (_pixels, _width, _height) = (pixels, width, height);

    /// <summary>Takes the client area of a window.</summary>
    public static WindowPicture Of(nint window)
    {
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
    public double Across(byte red, byte green, byte blue)
    {
        var columns = 0;

        for (var x = 0; x < _width; x++)
        {
            for (var y = 0; y < _height; y++)
            {
                var at = ((y * _width) + x) * 4;

                if (Math.Abs(_pixels[at + 2] - red) < 60 && Math.Abs(_pixels[at + 1] - green) < 60 && Math.Abs(_pixels[at] - blue) < 60)
                {
                    columns++;
                    break;
                }
            }
        }

        return (double)columns / _width;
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
