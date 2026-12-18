using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CapFrameX.Service.Rendering;

namespace CapFrameX.Service.Shared.Tests.Rendering;

/// <summary>The PNG decoder against pictures the tests encode themselves, in every form the format has.</summary>
public sealed class PngDecoderTests
{
    public static TheoryData<int, int, bool> Forms
    {
        get
        {
            var forms = new TheoryData<int, int, bool>();

            foreach (var (color, depths) in new (int, int[])[] { (0, [1, 2, 4, 8, 16]), (2, [8, 16]), (3, [1, 2, 4, 8]), (4, [8, 16]), (6, [8, 16]) })
            {
                foreach (var depth in depths)
                {
                    forms.Add(color, depth, false);
                    forms.Add(color, depth, true);
                }
            }

            return forms;
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void Every_form_of_the_format_gives_the_pixels_that_were_put_in(int color, int depth, bool interlaced)
    {
        foreach (var (width, height) in new[] { (1, 1), (3, 2), (5, 5), (17, 9), (33, 8) })
        {
            var png = new TestPng(width, height, color, depth, interlaced);
            var picture = PngDecoder.Decode(png.Encode());

            Assert.Equal((width, height), (picture.Width, picture.Height));
            Assert.Equal(png.Expected(), picture.Pixels);
        }
    }

    [Fact]
    public void A_colour_can_be_the_transparent_one()
    {
        var gray = new TestPng(4, 1, 0, 8, false, samples: [10, 20, 30, 20]) { Transparency = [0, 20] };
        Assert.Equal([10, 10, 10, 255, 0, 0, 0, 0, 30, 30, 30, 255, 0, 0, 0, 0], PngDecoder.Decode(gray.Encode()).Pixels);

        var rgb = new TestPng(2, 1, 2, 8, false, samples: [1, 2, 3, 1, 2, 4]) { Transparency = [0, 1, 0, 2, 0, 3] };
        Assert.Equal([0, 0, 0, 0, 4, 2, 1, 255], PngDecoder.Decode(rgb.Encode()).Pixels);
    }

    [Fact]
    public void Colours_are_multiplied_by_their_opacity()
    {
        var png = new TestPng(2, 1, 6, 8, false, samples: [255, 128, 0, 128, 200, 100, 50, 0]);

        Assert.Equal([0, 64, 128, 128, 0, 0, 0, 0], PngDecoder.Decode(png.Encode()).Pixels);
    }

    [Fact]
    public void Data_in_many_pieces_and_chunks_nobody_needs_are_read_past()
    {
        var png = new TestPng(17, 9, 6, 8, false) { PieceSize = 7, Extra = ("tEXt", [1, 2, 3]) };

        Assert.Equal(png.Expected(), PngDecoder.Decode(png.Encode()).Pixels);
    }

    [Fact]
    public void What_is_no_picture_or_a_damaged_one_is_refused()
    {
        var whole = new TestPng(17, 9, 6, 8, false).Encode();

        void Refused(byte[] data) => Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(data));

        Refused([]);
        Refused("\u0089PNG"u8.ToArray());
        Refused([.. "GIF89a"u8, .. whole]);
        Refused(new TestPng(17, 9, 6, 8, false) { Extra = ("ABCD", [1]) }.Encode()); // a chunk one has to know
        Refused(new TestPng(2, 2, 3, 8, false, samples: [0, 1, 200, 3]) { Palette = new byte[30] }.Encode()); // no such colour
        Refused(new TestPng(2, 2, 3, 8, false) { Palette = [] }.Encode());
        Refused(new TestPng(2, 2, 2, 4, false).Encode());
        Refused(new TestPng(2, 2, 5, 8, false).Encode());

        // Cut short anywhere, or with a byte of its structure changed, it is refused or - where the
        // damage is in a checksum nobody needs - read as before; it never reads beyond the data.
        for (var length = 0; length < whole.Length - 12; length++)
        {
            Assert.ThrowsAny<InvalidDataException>(() => PngDecoder.Decode(whole.AsSpan(0, length)));
        }

        for (var index = 0; index < whole.Length; index++)
        {
            var damaged = (byte[])whole.Clone();
            damaged[index] ^= 0xFF;

            try
            {
                PngDecoder.Decode(damaged);
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    [Fact]
    public void A_picture_that_claims_to_be_huge_is_refused_before_it_is_unpacked()
    {
        var png = new TestPng(1, 1, 6, 8, false).Encode();

        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), 2049);
        Assert.Contains("2049 x 1", Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(png)).Message);

        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(png));

        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), 0);
        Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(png));
    }
}
