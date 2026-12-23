using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>
/// CapFrameX's icon in the size a display asks for: 16 pixels at 100 %, 20, 24, 28 and 32 up to 200 %.
/// </summary>
/// <remarks>
/// The file holds most of them as they were drawn. For the others (28 at 175 %, 36 at 225 %) the picture of 128 pixels is made
/// smaller here, each pixel the mean of those it covers; Windows would take the nearest one and drop lines.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static partial class TrayIconImage
{
    private const string Resource = "CapFrameX.Service.Windows.Platform.cx_icon_BUC.ico";
    private const int HeaderSize = 40;

    /// <summary>The size of a small icon on the main display, where the notification area is.</summary>
    public static int SizeOfMainDisplay()
    {
        var display = MonitorFromPoint(0, 1);

        return GetSystemMetricsForDpi(49, GetDpiForMonitor(display, 0, out var dpi, out _) == 0 ? dpi : 96);
    }

    /// <summary>Creates the icon; the caller destroys it.</summary>
    /// <param name="size">Its width and height in pixels.</param>
    public static nint Create(int size)
    {
        var picture = Picture(size);
        var icon = CreateIconFromResourceEx(picture, (uint)picture.Length, true, 0x00030000, size, size, 0);

        return icon != 0 ? icon : throw new Win32Exception(Marshal.GetLastPInvokeError(), $"The icon could not be made in {size} pixels.");
    }

    /// <summary>The picture in that size as an icon file holds one: header, colours from the bottom up, mask.</summary>
    internal static byte[] Picture(int size)
    {
        using var stream = typeof(TrayIconImage).Assembly.GetManifestResourceStream(Resource)!;
        var file = new byte[stream.Length];
        stream.ReadExactly(file);

        byte[]? large = null;

        for (var i = 0; i < BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4)); i++)
        {
            var entry = file.AsSpan(6 + 16 * i);
            var bytes = file.AsSpan(BinaryPrimitives.ReadInt32LittleEndian(entry[12..]), BinaryPrimitives.ReadInt32LittleEndian(entry[8..]));

            if (entry[0] == size)
            {
                return bytes.ToArray();
            }

            if (entry[0] == 128)
            {
                large = bytes.ToArray();
            }
        }

        return Shrink(large!, 128, size);
    }

    private static byte[] Shrink(byte[] source, int from, int to)
    {
        var maskStride = (to + 31) / 32 * 4;
        var result = new byte[HeaderSize + to * to * 4 + maskStride * to];

        source.AsSpan(0, HeaderSize).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), to);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), to * 2);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20), to * to * 4);

        var step = (double)from / to;

        for (var y = 0; y < to; y++)
        {
            for (var x = 0; x < to; x++)
            {
                double blue = 0, green = 0, red = 0, alpha = 0;

                for (var v = (int)(y * step); v < Math.Min(from, Math.Ceiling((y + 1) * step)); v++)
                {
                    for (var u = (int)(x * step); u < Math.Min(from, Math.Ceiling((x + 1) * step)); u++)
                    {
                        var share = (Math.Min(v + 1, (y + 1) * step) - Math.Max(v, y * step)) * (Math.Min(u + 1, (x + 1) * step) - Math.Max(u, x * step));
                        var pixel = source.AsSpan(HeaderSize + (v * from + u) * 4, 4);
                        var weight = share * pixel[3];

                        blue += pixel[0] * weight;
                        green += pixel[1] * weight;
                        red += pixel[2] * weight;
                        alpha += weight;
                    }
                }

                var target = result.AsSpan(HeaderSize + (y * to + x) * 4, 4);

                if (alpha > 0)
                {
                    target[0] = (byte)Math.Round(blue / alpha);
                    target[1] = (byte)Math.Round(green / alpha);
                    target[2] = (byte)Math.Round(red / alpha);
                    target[3] = (byte)Math.Round(alpha / (step * step));
                }
            }
        }

        return result;
    }

    // POINT {0, 0} by value is one register of zeros.
    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(long point, uint flags);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateIconFromResourceEx(
        [In] byte[] bits, uint size, [MarshalAs(UnmanagedType.Bool)] bool icon, uint version, int width, int height, uint flags);
}
