using System.Buffers.Binary;
using System.IO.Compression;

namespace CapFrameX.Service.Linux.Overlay.Scenes;

/// <summary>A picture as the overlay layer takes it.</summary>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Pixels">B, G, R, A per pixel, the colours multiplied by A, rows from the top without gaps.</param>
public sealed record OverlayPicture(int Width, int Height, byte[] Pixels);

/// <summary>
/// Decodes PNG, the format every picture of the shipped designs has.
/// </summary>
/// <remarks>
/// Written here because the runtime has no image decoder on Linux, and because the picture of a
/// design somebody shared is foreign input: it is decoded in the service, in managed code, and not
/// in the game. Every colour type, bit depth and the interlaced order of the PNG specification are
/// read; colour profiles and gamma are ignored, as the Windows renderer ignores them. The size is
/// checked before anything is unpacked, and no more is unpacked than the size asks for.
/// </remarks>
public static class PngDecoder
{
    /// <summary>The largest width and height that is decoded: what the layer accepts.</summary>
    public const int MaximumSide = 2048;

    private static ReadOnlySpan<byte> Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    // Adam7: where each pass starts and how far its pixels are apart.
    private static readonly (int X, int Y, int StepX, int StepY)[] InterlacedPasses =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    private sealed class Image
    {
        public int Width;
        public int Height;
        public int BitDepth;
        public int ColorType;
        public bool Interlaced;
        public byte[] Palette = [];
        public byte[] Transparency = [];

        public int Channels => ColorType switch { 0 or 3 => 1, 2 => 3, 4 => 2, _ => 4 };
    }

    /// <summary>Decodes a picture.</summary>
    /// <param name="data">The file.</param>
    /// <exception cref="InvalidDataException">It is not a PNG, is damaged, or is larger than <see cref="MaximumSide"/>.</exception>
    public static OverlayPicture Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < Signature.Length || !data[..Signature.Length].SequenceEqual(Signature))
        {
            throw new InvalidDataException("It is not a PNG.");
        }

        var image = new Image();
        using var compressed = new MemoryStream();

        ReadChunks(data[Signature.Length..], image, compressed);

        var pixels = new byte[image.Width * image.Height * 4];
        compressed.Position = 0;

        try
        {
            using var unpacked = new ZLibStream(compressed, CompressionMode.Decompress);

            foreach (var (x, y, stepX, stepY) in image.Interlaced ? InterlacedPasses : [(0, 0, 1, 1)])
            {
                var width = (image.Width - x + stepX - 1) / stepX;
                var height = (image.Height - y + stepY - 1) / stepY;

                // A small picture has passes without a pixel, which are not in the file either.
                if (width > 0 && height > 0)
                {
                    ReadPass(unpacked, image, width, height, (column, row) => ((y + (row * stepY)) * image.Width) + x + (column * stepX), pixels);
                }
            }
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("The picture ends early.", exception);
        }

        return new OverlayPicture(image.Width, image.Height, pixels);
    }

    private static void ReadChunks(ReadOnlySpan<byte> data, Image image, MemoryStream compressed)
    {
        var first = true;

        while (data.Length >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(data);

            if (length > data.Length - 12)
            {
                throw new InvalidDataException("A part of the picture is longer than the file.");
            }

            var type = data.Slice(4, 4);
            var content = data.Slice(8, (int)length);

            if (first != type.SequenceEqual("IHDR"u8))
            {
                throw new InvalidDataException("The picture does not begin with its header.");
            }

            first = false;

            if (type.SequenceEqual("IHDR"u8))
            {
                ReadHeader(content, image);
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                image.Palette = content.Length is > 0 and <= 768 && content.Length % 3 == 0
                    ? content.ToArray()
                    : throw new InvalidDataException("The palette of the picture is damaged.");
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                image.Transparency = content.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(content);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
            else if ((type[0] & 0x20) == 0)
            {
                throw new InvalidDataException("The picture needs something this service does not know.");
            }

            data = data[(12 + (int)length)..];
        }

        if (first || compressed.Length == 0 || (image.ColorType == 3 && image.Palette.Length == 0))
        {
            throw new InvalidDataException("The picture is incomplete.");
        }
    }

    private static void ReadHeader(ReadOnlySpan<byte> content, Image image)
    {
        if (content.Length != 13)
        {
            throw new InvalidDataException("The header of the picture is damaged.");
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(content);
        var height = BinaryPrimitives.ReadUInt32BigEndian(content[4..]);

        if (width is 0 or > MaximumSide || height is 0 or > MaximumSide)
        {
            throw new InvalidDataException($"The picture is {width} x {height} pixels; at most {MaximumSide} x {MaximumSide} are shown.");
        }

        image.Width = (int)width;
        image.Height = (int)height;
        image.BitDepth = content[8];
        image.ColorType = content[9];

        var known = (image.ColorType, image.BitDepth) is (0, 1 or 2 or 4 or 8 or 16) or (2 or 4 or 6, 8 or 16) or (3, 1 or 2 or 4 or 8);

        if (!known || content[10] != 0 || content[11] != 0 || content[12] > 1)
        {
            throw new InvalidDataException("The picture is of a kind the PNG specification does not know.");
        }

        image.Interlaced = content[12] == 1;
    }

    private static void ReadPass(Stream unpacked, Image image, int width, int height, Func<int, int, int> target, byte[] pixels)
    {
        var bitsPerPixel = image.Channels * image.BitDepth;
        var stride = ((width * bitsPerPixel) + 7) / 8;
        var distance = Math.Max(1, bitsPerPixel / 8);
        var previous = new byte[stride];
        var current = new byte[stride];
        Span<byte> filter = stackalloc byte[1];

        for (var row = 0; row < height; row++)
        {
            unpacked.ReadExactly(filter);
            unpacked.ReadExactly(current);
            Unfilter(filter[0], current, previous, distance);

            for (var column = 0; column < width; column++)
            {
                Write(image, current, column, pixels.AsSpan(target(column, row) * 4, 4));
            }

            (previous, current) = (current, previous);
        }
    }

    private static void Unfilter(byte filter, byte[] current, byte[] previous, int distance)
    {
        for (var index = 0; index < current.Length; index++)
        {
            int left = index >= distance ? current[index - distance] : 0;
            int above = previous[index];
            int corner = index >= distance ? previous[index - distance] : 0;

            current[index] += filter switch
            {
                0 => 0,
                1 => (byte)left,
                2 => (byte)above,
                3 => (byte)((left + above) / 2),
                4 => (byte)Paeth(left, above, corner),
                _ => throw new InvalidDataException("A row of the picture is damaged."),
            };
        }
    }

    private static int Paeth(int left, int above, int corner)
    {
        var estimate = left + above - corner;
        var toLeft = Math.Abs(estimate - left);
        var toAbove = Math.Abs(estimate - above);
        var toCorner = Math.Abs(estimate - corner);

        return toLeft <= toAbove && toLeft <= toCorner ? left : toAbove <= toCorner ? above : corner;
    }

    /// <summary>One sample as it stands in the file: 1 to 16 bits.</summary>
    private static int Sample(byte[] row, int index, int depth) => depth switch
    {
        8 => row[index],
        16 => (row[index * 2] << 8) | row[(index * 2) + 1],
        _ => (row[index * depth / 8] >> (8 - depth - (index * depth % 8))) & ((1 << depth) - 1),
    };

    private static byte ToByte(int sample, int depth) => depth switch
    {
        8 => (byte)sample,
        16 => (byte)(sample >> 8),
        _ => (byte)(sample * 255 / ((1 << depth) - 1)),
    };

    private static void Write(Image image, byte[] row, int column, Span<byte> pixel)
    {
        var depth = image.BitDepth;
        var start = column * image.Channels;
        var transparency = image.Transparency;
        byte red, green, blue, alpha = 255;

        if (image.ColorType == 3)
        {
            var entry = Sample(row, start, depth);

            if (entry * 3 >= image.Palette.Length)
            {
                throw new InvalidDataException("The picture names a colour its palette does not have.");
            }

            (red, green, blue) = (image.Palette[entry * 3], image.Palette[(entry * 3) + 1], image.Palette[(entry * 3) + 2]);
            alpha = entry < transparency.Length ? transparency[entry] : (byte)255;
        }
        else if (image.ColorType is 0 or 4)
        {
            var gray = Sample(row, start, depth);

            red = green = blue = ToByte(gray, depth);

            if (image.ColorType == 4)
            {
                alpha = ToByte(Sample(row, start + 1, depth), depth);
            }
            else if (transparency.Length == 2 && gray == BinaryPrimitives.ReadUInt16BigEndian(transparency))
            {
                alpha = 0;
            }
        }
        else
        {
            var (r, g, b) = (Sample(row, start, depth), Sample(row, start + 1, depth), Sample(row, start + 2, depth));

            (red, green, blue) = (ToByte(r, depth), ToByte(g, depth), ToByte(b, depth));

            if (image.ColorType == 6)
            {
                alpha = ToByte(Sample(row, start + 3, depth), depth);
            }
            else if (transparency.Length == 6
                && r == BinaryPrimitives.ReadUInt16BigEndian(transparency)
                && g == BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2))
                && b == BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(4)))
            {
                alpha = 0;
            }
        }

        pixel[0] = (byte)(((blue * alpha) + 127) / 255);
        pixel[1] = (byte)(((green * alpha) + 127) / 255);
        pixel[2] = (byte)(((red * alpha) + 127) / 255);
        pixel[3] = alpha;
    }
}
