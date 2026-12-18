using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CapFrameX.Service.Shared.Tests.Rendering;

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
