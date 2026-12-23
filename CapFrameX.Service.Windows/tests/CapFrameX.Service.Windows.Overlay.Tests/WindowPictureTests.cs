namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>What the tests that open windows read out of their pictures, on pictures made here.</summary>
public sealed class WindowPictureTests
{
    private const int Width = 200;

    [Theory]
    [InlineData(6, null, 8)]
    [InlineData(6, 60, 7)] // the curve lies on a line
    [InlineData(0, 60, 2)] // the edges alone, as when the grid was missing
    public void The_lines_of_a_wide_chart_are_counted(int grid, int? curve, int lines)
    {
        var picture = new byte[Width * 120 * 4];

        for (var y = 0; y < 120; y++)
        {
            // A chart from row 20 to 110, its grid every 10 rows from 30 on, on a grey ground.
            var line = y is 20 or 110 || (y % 10 == 0 && y >= 30 && y < 30 + (grid * 10));
            var (blue, green, red) = curve is { } at && Math.Abs(y - at) <= 1 ? (90, 255, 200) : line ? (255, 255, 255) : y is > 20 and < 110 ? (184, 59, 10) : (84, 70, 72);

            for (var x = 0; x < Width; x++)
            {
                // White letters in the ground reach nowhere from side to side.
                var letters = y is > 4 and < 12 && x % 3 == 0;
                (picture[((y * Width) + x) * 4], picture[(((y * Width) + x) * 4) + 1], picture[(((y * Width) + x) * 4) + 2]) =
                    letters ? ((byte)255, (byte)255, (byte)255) : ((byte)blue, (byte)green, (byte)red);
            }
        }

        Assert.Equal(lines, new WindowPicture(picture, Width, 120).LinesAcross());
    }

    [Fact]
    public void The_place_of_an_overlay_is_that_of_its_ground()
    {
        var picture = new byte[Width * 120 * 4];
        Array.Fill(picture, (byte)80);
        Assert.Null(new WindowPicture(picture, Width, 120).Ground(16, 16, 16));

        // From 30, 20 to 170, 100, with a curve across it and a speck of the same colour beside it.
        for (var at = 0; at < Width * 120; at++)
        {
            var (x, y) = (at % Width, at / Width);
            var shade = y is 60 or 61 ? 200 : 16;

            if (x is >= 30 and < 170 && y is >= 20 and < 100)
            {
                Array.Fill(picture, (byte)shade, at * 4, 4);
            }
            else if (x < 5 && y < 5)
            {
                Array.Fill(picture, (byte)16, at * 4, 4);
            }
        }

        Assert.Equal((30, 20, 170, 100), new WindowPicture(picture, Width, 120).Ground(16, 16, 16));
    }
}
