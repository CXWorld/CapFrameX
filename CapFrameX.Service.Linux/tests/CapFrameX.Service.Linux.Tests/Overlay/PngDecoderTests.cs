using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CapFrameX.Service.Linux.Overlay.Scenes;

namespace CapFrameX.Service.Linux.Tests.Overlay;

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

/// <summary>A picture the tests make up and encode as PNG, with every filter in turn.</summary>
internal sealed class TestPng
{
    private static readonly (int X, int Y, int StepX, int StepY)[] Adam7 =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    private readonly int _width;
    private readonly int _height;
    private readonly int _color;
    private readonly int _depth;
    private readonly bool _interlaced;
    private readonly int[] _samples;

    public TestPng(int width, int height, int color, int depth, bool interlaced, int[]? samples = null)
    {
        (_width, _height, _color, _depth, _interlaced) = (width, height, color, depth, interlaced);

        var random = new Random((width * 1000) + (color * 100) + depth);
        _samples = samples ?? [.. Enumerable.Range(0, width * height * Channels).Select(_ => random.Next(1 << depth))];

        if (color == 3)
        {
            Palette = new byte[3 << depth];
            random.NextBytes(Palette);
            Transparency = new byte[1 << (depth - 1)]; // of the first half; the rest is opaque
            random.NextBytes(Transparency);
        }
    }

    public byte[] Palette { get; init; } = [];

    public byte[] Transparency { get; init; } = [];

    /// <summary>How many bytes a data chunk holds at most.</summary>
    public int PieceSize { get; init; } = int.MaxValue;

    /// <summary>A further chunk before the data.</summary>
    public (string Type, byte[] Content)? Extra { get; init; }

    private int Channels => _color switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };

    /// <summary>The pixels as the overlay takes them, worked out from the samples.</summary>
    public byte[] Expected()
    {
        var pixels = new List<byte>();

        for (var pixel = 0; pixel < _width * _height; pixel++)
        {
            var sample = _samples.AsSpan(pixel * Channels, Channels);

            var (red, green, blue, alpha) = _color switch
            {
                0 => (Byte(sample[0]), Byte(sample[0]), Byte(sample[0]), 255),
                2 => (Byte(sample[0]), Byte(sample[1]), Byte(sample[2]), 255),
                3 => (Palette[sample[0] * 3], Palette[(sample[0] * 3) + 1], Palette[(sample[0] * 3) + 2], sample[0] < Transparency.Length ? Transparency[sample[0]] : 255),
                4 => (Byte(sample[0]), Byte(sample[0]), Byte(sample[0]), Byte(sample[1])),
                _ => (Byte(sample[0]), Byte(sample[1]), Byte(sample[2]), Byte(sample[3])),
            };

            foreach (var part in new[] { blue, green, red })
            {
                pixels.Add((byte)Math.Round(part * alpha / 255.0, MidpointRounding.AwayFromZero));
            }

            pixels.Add((byte)alpha);
        }

        return [.. pixels];

        int Byte(int value) => _depth switch { 16 => value >> 8, 8 => value, _ => value * 255 / ((1 << _depth) - 1) };
    }

    public byte[] Encode()
    {
        using var raw = new MemoryStream();

        foreach (var (x, y, stepX, stepY) in _interlaced ? Adam7 : [(0, 0, 1, 1)])
        {
            var columns = Enumerable.Range(0, _width).Where(column => column >= x && (column - x) % stepX == 0).ToArray();
            var rows = Enumerable.Range(0, _height).Where(row => row >= y && (row - y) % stepY == 0).ToArray();

            if (columns.Length == 0)
            {
                continue;
            }

            byte[]? above = null;

            foreach (var (row, index) in rows.Select((row, index) => (row, index)))
            {
                var line = Pack([.. columns.SelectMany(column => Enumerable.Range(0, Channels).Select(channel => _samples[(((row * _width) + column) * Channels) + channel]))]);

                raw.WriteByte((byte)(index % 5));
                raw.Write(Filter(index % 5, line, above ?? new byte[line.Length]));
                above = line;
            }
        }

        using var compressed = new MemoryStream();

        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw.GetBuffer(), 0, (int)raw.Length);
        }

        using var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, _width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), _height);
        (header[8], header[9], header[12]) = ((byte)_depth, (byte)_color, (byte)(_interlaced ? 1 : 0));
        Chunk(file, "IHDR", header);

        if (Palette.Length > 0)
        {
            Chunk(file, "PLTE", Palette);
        }

        if (Transparency.Length > 0)
        {
            Chunk(file, "tRNS", Transparency);
        }

        if (Extra is { } extra)
        {
            Chunk(file, extra.Type, extra.Content);
        }

        foreach (var piece in compressed.ToArray().Chunk(Math.Min(PieceSize, Math.Max(1, (int)compressed.Length))))
        {
            Chunk(file, "IDAT", piece);
        }

        Chunk(file, "IEND", []);

        return file.ToArray();
    }

    /// <summary>The samples of a row, the first one in the highest bits.</summary>
    private byte[] Pack(int[] samples)
    {
        var bits = new StringBuilder();

        foreach (var sample in samples)
        {
            bits.Append(Convert.ToString(sample, 2).PadLeft(_depth, '0'));
        }

        while (bits.Length % 8 != 0)
        {
            bits.Append('0');
        }

        return [.. Enumerable.Range(0, bits.Length / 8).Select(index => Convert.ToByte(bits.ToString(index * 8, 8), 2))];
    }

    private byte[] Filter(int kind, byte[] line, byte[] above)
    {
        var distance = Math.Max(1, Channels * _depth / 8);

        return [.. line.Select((value, index) =>
        {
            int left = index >= distance ? line[index - distance] : 0;
            int up = above[index];
            int corner = index >= distance ? above[index - distance] : 0;

            return (byte)(value - kind switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                _ => new[] { left, up, corner }.MinBy(candidate => Math.Abs(left + up - corner - candidate)),
            });
        })];
    }

    private static void Chunk(Stream file, string type, byte[] content)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, content.Length);
        file.Write(length);
        file.Write(Encoding.ASCII.GetBytes(type));
        file.Write(content);
        file.Write(new byte[4]); // the checksum, which the decoder leaves to the zlib stream's own
    }
}
