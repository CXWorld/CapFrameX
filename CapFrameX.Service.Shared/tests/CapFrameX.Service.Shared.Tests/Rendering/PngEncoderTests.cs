using CapFrameX.Service.Rendering;

namespace CapFrameX.Service.Shared.Tests.Rendering;

/// <summary>What the encoder writes, read back by the decoder, which has its own tests.</summary>
public sealed class PngEncoderTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(17, 5)]
    [InlineData(256, 64)]
    public void A_picture_comes_back_as_it_was(int width, int height)
    {
        var pixels = new byte[width * height * 4];

        for (var index = 0; index < pixels.Length; index += 4)
        {
            // Every transparency, with colours that stay below it as multiplied ones do.
            var alpha = index / 4 % 256;

            pixels[index] = (byte)(alpha * (index % 7) / 7);
            pixels[index + 1] = (byte)(alpha * (index % 11) / 11);
            pixels[index + 2] = (byte)(index % 3 == 0 ? alpha : 0);
            pixels[index + 3] = (byte)alpha;
        }

        var picture = PngDecoder.Decode(PngEncoder.Encode(new OverlayPicture(width, height, pixels)));

        Assert.Equal((width, height), (picture.Width, picture.Height));
        Assert.Equal(pixels.Length, picture.Pixels.Length);

        for (var index = 0; index < pixels.Length; index++)
        {
            // A PNG holds the colours without the transparency in them, in whole numbers: multiplied
            // again they are the same or the next one.
            Assert.InRange(picture.Pixels[index] - pixels[index], -1, 1);
        }

        // The transparency itself is exact.
        Assert.All(Enumerable.Range(0, width * height), pixel => Assert.Equal(pixels[(pixel * 4) + 3], picture.Pixels[(pixel * 4) + 3]));
    }

    [Fact]
    public void An_opaque_picture_is_exact()
    {
        var pixels = Enumerable.Range(0, 40 * 30 * 4).Select(index => index % 4 == 3 ? (byte)255 : (byte)(index * 31)).ToArray();

        Assert.Equal(pixels, PngDecoder.Decode(PngEncoder.Encode(new OverlayPicture(40, 30, pixels))).Pixels);
    }
}
