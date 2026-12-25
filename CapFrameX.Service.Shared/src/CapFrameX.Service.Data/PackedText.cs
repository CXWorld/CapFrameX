using System.Buffers;
using System.IO.Compression;
using System.Text;

namespace CapFrameX.Service.Data;

/// <summary>
/// The measurements of a capture as the database keeps them: text, packed with Zstandard. The one place that packs and unpacks.
/// </summary>
/// <remarks>
/// <para>
/// Only what is read with a capture is packed, never what the list shows or searches. Nothing in SQL can look into it, but whether there
/// is something, and how much, it can say (<c>IS NOT NULL</c>, <c>length</c>).
/// </para>
/// <para>
/// The fastest of the usual levels: columns of numbers it leaves a quarter of, as the next ones do at half the speed (measured with real
/// captures, 2026-12-25). Each part ends with a checksum: without it seven turned bits out of ten, of 1,500 that were tried, gave other
/// numbers and no error.
/// </para>
/// <para>
/// A database from before the packing has the text itself there. It is told apart by its first letter, and read as it is.
/// </para>
/// </remarks>
public static class PackedText
{
    private const int Level = 1;

    /// <summary>What every packed part begins with.</summary>
    private static ReadOnlySpan<byte> Mark => [0x28, 0xB5, 0x2F, 0xFD];

    /// <summary>Packs a part; nothing stays nothing.</summary>
    /// <param name="text">The part.</param>
    public static byte[]? Pack(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var plain = Encoding.UTF8.GetBytes(text);
        var room = new byte[ZstandardEncoder.GetMaxCompressedLength(plain.Length)];

        using var encoder = new ZstandardEncoder(new ZstandardCompressionOptions { Quality = Level, AppendChecksum = true });

        // So that whoever unpacks it knows how much room it takes.
        encoder.SetSourceLength(plain.Length);

        if (encoder.Compress(plain, room, out var read, out var written, isFinalBlock: true) != OperationStatus.Done || read != plain.Length)
        {
            throw new InvalidOperationException("A part of a capture could not be packed.");
        }

        return room[..written];
    }

    /// <summary>The text of a part, letter by letter as it was packed; nothing where there is none.</summary>
    /// <param name="part">What the database has.</param>
    /// <exception cref="InvalidDataException">It is damaged.</exception>
    public static string? Unpack(byte[]? part)
    {
        if (part is null or { Length: 0 })
        {
            return null;
        }

        if (part[0] is (byte)'{' or (byte)'[')
        {
            return Encoding.UTF8.GetString(part);
        }

        if (!part.AsSpan().StartsWith(Mark))
        {
            throw new InvalidDataException("It is neither packed nor text.");
        }

        if (!ZstandardDecoder.TryGetMaxDecompressedLength(part, out var length) || length < 0 || length > Array.MaxLength)
        {
            throw new InvalidDataException("It does not say how long it is.");
        }

        var plain = new byte[length];
        using var decoder = new ZstandardDecoder();

        return decoder.Decompress(part, plain, out _, out var written) == OperationStatus.Done && written == length
            ? Encoding.UTF8.GetString(plain)
            : throw new InvalidDataException("It is not what was packed.");
    }
}
