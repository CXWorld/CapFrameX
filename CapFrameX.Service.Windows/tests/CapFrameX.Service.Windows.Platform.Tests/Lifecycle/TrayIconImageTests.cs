using System.Buffers.Binary;
using System.Runtime.InteropServices;
using CapFrameX.Service.Windows.Platform.Lifecycle;

namespace CapFrameX.Service.Windows.Platform.Tests.Lifecycle;

/// <summary>CapFrameX's icon in the size each scaling of a display asks for.</summary>
public sealed class TrayIconImageTests
{
    [Theory]
    [InlineData(16)] // 100 %
    [InlineData(20)] // 125 %
    [InlineData(24)] // 150 %
    [InlineData(28)] // 175 %, which the file does not hold
    [InlineData(32)] // 200 %
    [InlineData(36)] // 225 %, neither
    public void It_is_made_in_exactly_that_size(int size)
    {
        var icon = TrayIconImage.Create(size);

        try
        {
            Assert.True(GetIconInfo(icon, out var info));
            Assert.NotEqual(0, GetObject(info.Colours, Marshal.SizeOf<Bitmap>(), out var bitmap));
            Assert.Equal((size, size, 32), (bitmap.Width, bitmap.Height, bitmap.BitsPerPixel));
            DeleteObject(info.Colours);
            DeleteObject(info.Mask);
        }
        finally
        {
            DestroyIcon(icon);
        }
    }

    [Theory]
    [InlineData(28)]
    [InlineData(36)]
    public void A_size_that_is_made_smaller_shows_the_same_picture(int size)
    {
        // As much of it is covered as in the picture it comes from, in the same colours.
        var (share, red, green, blue) = Mean(TrayIconImage.Picture(size), size);
        var (from, fromRed, fromGreen, fromBlue) = Mean(TrayIconImage.Picture(128), 128);

        Assert.InRange(share - from, -0.01, 0.01);
        Assert.InRange(red - fromRed, -3, 3);
        Assert.InRange(green - fromGreen, -3, 3);
        Assert.InRange(blue - fromBlue, -3, 3);

        // And the right way up: the X is green, on the right; the C white, on the left; the ground around them blue.
        AssertPixel(size, 0.64, 0.50, (red, green, blue) => green > 200 && blue < 100);
        AssertPixel(size, 0.17, 0.50, (red, green, blue) => red > 180 && green > 180 && blue > 180);
        AssertPixel(size, 0.50, 0.08, (red, green, blue) => blue > 200 && red < 60);
        AssertPixel(size, 0.82, 0.70, (red, green, blue) => green > 200 && blue < 100);

        // Most of it looks the same upside down, but here the arm of the X lies below and the C above.
        AssertPixel(size, 0.50, 0.58, (red, green, blue) => green > 170 && blue < 120);
        AssertPixel(size, 0.50, 0.42, (red, green, blue) => blue > 150);
    }

    private static void AssertPixel(int size, double x, double y, Func<int, int, int, bool> expected)
    {
        // Rows are kept from the bottom up.
        var pixel = TrayIconImage.Picture(size).AsSpan(40 + 4 * ((size - 1 - (int)(y * size)) * size + (int)(x * size)), 4);

        Assert.True(expected(pixel[2], pixel[1], pixel[0]), $"({pixel[2]}, {pixel[1]}, {pixel[0]}) at {x}, {y} in {size} pixels");
    }

    [Fact]
    public void The_main_display_asks_for_a_size_there_is()
    {
        Assert.InRange(TrayIconImage.SizeOfMainDisplay(), 16, 64);
    }

    private static (double Share, double Red, double Green, double Blue) Mean(byte[] picture, int size)
    {
        double alpha = 0, red = 0, green = 0, blue = 0;

        Assert.Equal(size, BinaryPrimitives.ReadInt32LittleEndian(picture.AsSpan(4)));

        for (var i = 0; i < size * size; i++)
        {
            var pixel = picture.AsSpan(40 + 4 * i, 4);

            blue += pixel[0] * pixel[3];
            green += pixel[1] * pixel[3];
            red += pixel[2] * pixel[3];
            alpha += pixel[3];
        }

        return (alpha / 255 / size / size, red / alpha, green / alpha, blue / alpha);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int X;
        public int Y;
        public nint Mask;
        public nint Colours;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int Stride;
        public ushort Planes;
        public ushort BitsPerPixel;
        public nint Bits;
    }

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint icon, out IconInfo info);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetObject(nint handle, int size, out Bitmap bitmap);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
}
