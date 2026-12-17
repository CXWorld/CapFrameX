using System.Runtime.InteropServices;
using System.Text;

namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Where a field lies in a structure of the protocol, and how its bytes become a value.
/// </summary>
/// <remarks>
/// Offset and size in one value, so that what <c>LayerProtocolLayoutTests</c> compares with the C
/// layout is what the readers use: every read takes exactly the field, and reading it as a type of
/// another size throws instead of taking half of it or a part of its neighbour. Integers are in
/// the byte order of the machine, as the protocol defines them.
/// </remarks>
/// <param name="Offset">Offset of the field from the start of its structure, in bytes.</param>
/// <param name="Size">Size of the field, in bytes.</param>
public readonly record struct LayerField(int Offset, int Size)
{
    /// <summary>Reads the field as a signed 32-bit integer.</summary>
    /// <param name="source">The structure.</param>
    public int ReadInt32(ReadOnlySpan<byte> source) => MemoryMarshal.Read<int>(source.Slice(Offset, SizeOf(sizeof(int))));

    /// <summary>Reads the field as an unsigned 32-bit integer.</summary>
    /// <param name="source">The structure.</param>
    public uint ReadUInt32(ReadOnlySpan<byte> source) => MemoryMarshal.Read<uint>(source.Slice(Offset, SizeOf(sizeof(uint))));

    /// <summary>Reads the field as an unsigned 64-bit integer.</summary>
    /// <param name="source">The structure.</param>
    public ulong ReadUInt64(ReadOnlySpan<byte> source) => MemoryMarshal.Read<ulong>(source.Slice(Offset, SizeOf(sizeof(ulong))));

    /// <summary>
    /// Reads the field as text: up to its first zero byte, or all of it when the sender left no
    /// room for one, and never beyond it. Bytes that are no UTF-8 become replacement characters
    /// rather than an exception - a path on Linux is bytes, and a game may be named in any of them.
    /// </summary>
    /// <param name="source">The structure.</param>
    public string ReadText(ReadOnlySpan<byte> source)
    {
        var field = source.Slice(Offset, Size);
        var end = field.IndexOf((byte)0);

        return Encoding.UTF8.GetString(end < 0 ? field : field[..end]);
    }

    /// <summary>Writes a signed 32-bit integer into the field.</summary>
    /// <param name="destination">The structure.</param>
    /// <param name="value">The value.</param>
    public void Write(Span<byte> destination, int value) => MemoryMarshal.Write(destination.Slice(Offset, SizeOf(sizeof(int))), in value);

    /// <summary>Writes an unsigned 32-bit integer into the field.</summary>
    /// <param name="destination">The structure.</param>
    /// <param name="value">The value.</param>
    public void Write(Span<byte> destination, uint value) => MemoryMarshal.Write(destination.Slice(Offset, SizeOf(sizeof(uint))), in value);

    /// <summary>Writes an unsigned 64-bit integer into the field.</summary>
    /// <param name="destination">The structure.</param>
    /// <param name="value">The value.</param>
    public void Write(Span<byte> destination, ulong value) => MemoryMarshal.Write(destination.Slice(Offset, SizeOf(sizeof(ulong))), in value);

    /// <summary>The field's size, which has to be the one of the type it is read or written as.</summary>
    private int SizeOf(int typeSize) =>
        Size == typeSize
            ? typeSize
            : throw new InvalidOperationException($"A protocol field of {Size} bytes cannot hold a value of {typeSize} bytes.");
}
