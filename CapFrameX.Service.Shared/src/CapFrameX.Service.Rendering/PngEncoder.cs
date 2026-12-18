using System.Buffers.Binary;
using System.IO.Compression;

namespace CapFrameX.Service.Rendering;

/// <summary>Writes a picture of the renderer as PNG, with its transparency.</summary>
/// <remarks>
/// For the preview of an editor, several times a second: quick to write rather than as small as possible.
/// </remarks>
public static class PngEncoder
{
    private static ReadOnlySpan<byte> Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] CrcTable = CreateCrcTable();

    /// <summary>Encodes a picture.</summary>
    /// <param name="picture">The picture, its colours multiplied by its transparency.</param>
    public static byte[] Encode(OverlayPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        var stride = picture.Width * 4;

        using var file = new MemoryStream(picture.Pixels.Length / 8 + 256);
        file.Write(Signature);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, picture.Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], picture.Height);
        header[8] = 8; // bits per channel
        header[9] = 6; // red, green, blue, alpha
        header[10] = header[11] = header[12] = 0;
        WriteChunk(file, "IHDR"u8, header);

        using var data = new MemoryStream(picture.Pixels.Length / 8 + 64);

        using (var compressed = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
        {
            // A row is written as what differs from the row above: most of a panel is one colour.
            var row = new byte[stride];
            var above = new byte[stride];
            var line = new byte[stride + 1];
            line[0] = 2;

            for (var y = 0; y < picture.Height; y++)
            {
                Straighten(picture.Pixels.AsSpan(y * stride, stride), row);

                for (var index = 0; index < stride; index++)
                {
                    line[index + 1] = (byte)(row[index] - above[index]);
                }

                compressed.Write(line);
                (row, above) = (above, row);
            }
        }

        WriteChunk(file, "IDAT"u8, data.GetBuffer().AsSpan(0, (int)data.Length));
        WriteChunk(file, "IEND"u8, []);

        return file.ToArray();
    }

    /// <summary>B, G, R, A with the colours multiplied by A, to R, G, B, A without.</summary>
    private static void Straighten(ReadOnlySpan<byte> source, Span<byte> target)
    {
        for (var index = 0; index < source.Length; index += 4)
        {
            var alpha = source[index + 3];

            if (alpha == 255)
            {
                target[index] = source[index + 2];
                target[index + 1] = source[index + 1];
                target[index + 2] = source[index];
            }
            else if (alpha == 0)
            {
                target[index] = target[index + 1] = target[index + 2] = 0;
            }
            else
            {
                target[index] = Straight(source[index + 2], alpha);
                target[index + 1] = Straight(source[index + 1], alpha);
                target[index + 2] = Straight(source[index], alpha);
            }

            target[index + 3] = alpha;
        }
    }

    private static byte Straight(int value, int alpha) => (byte)Math.Min(255, ((value * 255) + (alpha / 2)) / alpha);

    private static void WriteChunk(Stream file, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];

        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        file.Write(number);
        file.Write(type);
        file.Write(data);

        BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(uint.MaxValue, type), data));
        file.Write(number);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            crc = CrcTable[(byte)(crc ^ value)] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];

        for (uint index = 0; index < table.Length; index++)
        {
            var value = index;

            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            }

            table[index] = value;
        }

        return table;
    }
}
