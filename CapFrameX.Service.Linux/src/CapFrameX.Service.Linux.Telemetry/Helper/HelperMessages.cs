using System.Buffers.Binary;
using System.Text;

namespace CapFrameX.Service.Linux.Telemetry.Helper;

/// <summary>One value the helper offers, as its catalogue describes it.</summary>
/// <param name="Id">What subscriptions and readings name it by; valid for one connection.</param>
/// <param name="Kind">What it is, and the unit of its readings.</param>
/// <param name="Source">Where it comes from.</param>
/// <param name="Package">The processor package it belongs to, -1 for none.</param>
/// <param name="Cpu">The logical CPU of a per-core value, -1 for none.</param>
/// <param name="IntervalMs">The shortest interval it is sampled at.</param>
/// <param name="Device">The PCI address of a GPU; empty for the processor.</param>
/// <param name="Name">The value within its source and device: <c>energy-pkg</c>, <c>rcs0-busy</c>.</param>
internal sealed record HelperValueInfo(
    uint Id,
    HelperValueKind Kind,
    HelperValueSource Source,
    int Package,
    int Cpu,
    uint IntervalMs,
    string Device,
    string Name)
{
    /// <summary>What a sensor names this value by.</summary>
    public HelperValueKey Key => new(Source, Device, Package, Cpu, Name);
}

/// <summary>
/// What a sensor names a value of the helper by: the catalogue's numbers are the helper's and only
/// hold for one connection; this stays.
/// </summary>
/// <param name="Source">Where it comes from.</param>
/// <param name="Device">The PCI address of a GPU; empty for the processor.</param>
/// <param name="Package">The processor package, -1 for none.</param>
/// <param name="Cpu">The logical CPU of a per-core value, -1 for none.</param>
/// <param name="Name">The value within its source and device.</param>
internal sealed record HelperValueKey(HelperValueSource Source, string Device, int Package, int Cpu, string Name)
{
    /// <summary>A RAPL domain of a package, through perf: <c>energy-pkg</c>, <c>energy-gpu</c>.</summary>
    public static HelperValueKey Rapl(int package, string eventName) => new(HelperValueSource.Rapl, string.Empty, package, -1, eventName);

    /// <summary>A value of a GPU's PMU.</summary>
    public static HelperValueKey Gpu(HelperValueSource source, string address, string name) => new(source, address, -1, -1, name);

    /// <inheritdoc />
    public override string ToString() =>
        $"{Source}{(Device.Length > 0 ? " " + Device : string.Empty)}{(Package >= 0 ? $" package {Package}" : string.Empty)}{(Cpu >= 0 ? $" cpu {Cpu}" : string.Empty)} {Name}";
}

/// <summary>One part of a catalogue: the first message answers the hello, more follow when it is long.</summary>
/// <param name="Accepted">Whether the helper speaks this protocol version.</param>
/// <param name="Access">What the helper reads: <see cref="HelperProtocol.AccessPerf"/>, <see cref="HelperProtocol.AccessRegisters"/>.</param>
/// <param name="Total">Values in the whole catalogue.</param>
/// <param name="First">Index of this part's first value.</param>
/// <param name="Values">This part's values.</param>
internal sealed record HelperCatalogPart(bool Accepted, uint Access, int Total, int First, IReadOnlyList<HelperValueInfo> Values);

/// <summary>One reading of a values message.</summary>
/// <param name="Id">The value.</param>
/// <param name="Status">Whether there is a number.</param>
/// <param name="Value">The number in the unit of the value's kind.</param>
internal readonly record struct HelperReading(uint Id, HelperReadingStatus Status, long Value);

/// <summary>A values message: the averages of one interval.</summary>
/// <param name="TimeNs">When the interval ended, on the helper's <c>CLOCK_MONOTONIC</c>.</param>
/// <param name="IntervalNs">How long it was; 0 in a subscription's first message.</param>
/// <param name="Sequence">Messages of the subscription before this one.</param>
/// <param name="IntervalMs">The interval granted.</param>
/// <param name="Readings">One per subscribed value.</param>
internal sealed record HelperValuesMessage(ulong TimeNs, ulong IntervalNs, uint Sequence, uint IntervalMs, IReadOnlyList<HelperReading> Readings);

/// <summary>What the helper sent that does not fit the protocol.</summary>
internal sealed class HelperProtocolException(string message) : Exception(message);

/// <summary>Writes the client's messages and reads the helper's, with every length checked.</summary>
internal static class HelperMessages
{
    /// <summary>The hello: magic and version.</summary>
    public static byte[] Hello()
    {
        var message = new byte[HelperProtocol.Header.Size + HelperProtocol.Hello.Size];

        WriteHeader(message, HelperMessageType.Hello, HelperProtocol.Hello.Size);
        Write(message, HelperProtocol.Header.Size + HelperProtocol.Hello.Magic.Offset, HelperProtocol.Magic);
        Write(message, HelperProtocol.Header.Size + HelperProtocol.Hello.ProtocolVersion.Offset, HelperProtocol.Version);

        return message;
    }

    /// <summary>A subscription to the ids at an interval; no ids ends the subscription.</summary>
    public static byte[] Subscribe(uint intervalMs, IReadOnlyList<uint> ids)
    {
        if (ids.Count > HelperProtocol.MaxSubscribed)
        {
            throw new ArgumentException($"At most {HelperProtocol.MaxSubscribed} values per subscription.", nameof(ids));
        }

        var payload = HelperProtocol.Subscribe.Size + (ids.Count * sizeof(uint));
        var message = new byte[HelperProtocol.Header.Size + payload];
        var body = HelperProtocol.Header.Size;

        WriteHeader(message, HelperMessageType.Subscribe, payload);
        Write(message, body + HelperProtocol.Subscribe.IntervalMs.Offset, intervalMs);
        Write(message, body + HelperProtocol.Subscribe.Count.Offset, (uint)ids.Count);

        for (var i = 0; i < ids.Count; i++)
        {
            Write(message, body + HelperProtocol.Subscribe.Size + (i * sizeof(uint)), ids[i]);
        }

        return message;
    }

    /// <summary>The end of the subscription.</summary>
    public static byte[] Unsubscribe()
    {
        var message = new byte[HelperProtocol.Header.Size];

        WriteHeader(message, HelperMessageType.Unsubscribe, 0);

        return message;
    }

    /// <summary>The type of a message and its payload, after the header was checked against its length.</summary>
    public static (HelperMessageType Type, ReadOnlyMemory<byte> Payload) Split(ReadOnlyMemory<byte> message)
    {
        var span = message.Span;

        if (span.Length < HelperProtocol.Header.Size || span.Length > HelperProtocol.MaxMessage)
        {
            throw new HelperProtocolException($"a message of {span.Length} bytes");
        }

        var type = (HelperMessageType)Read32(span, HelperProtocol.Header.Type.Offset);
        var size = Read32(span, HelperProtocol.Header.PayloadSize.Offset);

        if (size != span.Length - HelperProtocol.Header.Size)
        {
            throw new HelperProtocolException($"a message of {span.Length} bytes whose header says {size} follow");
        }

        return (type, message[HelperProtocol.Header.Size..]);
    }

    /// <summary>A part of the catalogue.</summary>
    public static HelperCatalogPart ParseCatalog(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < HelperProtocol.Catalog.Size)
        {
            throw new HelperProtocolException("a catalogue shorter than its header");
        }

        if (Read32(payload, HelperProtocol.Catalog.Magic.Offset) != HelperProtocol.Magic)
        {
            throw new HelperProtocolException("a catalogue without the protocol's magic");
        }

        var version = Read32(payload, HelperProtocol.Catalog.ProtocolVersion.Offset);
        var accepted = Read32(payload, HelperProtocol.Catalog.Accepted.Offset) != 0;

        if (accepted && version != HelperProtocol.Version)
        {
            throw new HelperProtocolException($"protocol version {version}, where this service speaks {HelperProtocol.Version}");
        }

        var total = Read32(payload, HelperProtocol.Catalog.Total.Offset);
        var first = Read32(payload, HelperProtocol.Catalog.First.Offset);
        var count = Read32(payload, HelperProtocol.Catalog.Count.Offset);

        if (count > HelperProtocol.MaxCatalogPerMessage
            || total > 65536
            || (ulong)first + count > total
            || payload.Length != HelperProtocol.Catalog.Size + ((int)count * HelperProtocol.ValueInfo.Size))
        {
            throw new HelperProtocolException($"a catalogue part of {payload.Length} bytes with {count} of {total} values from {first}");
        }

        var values = new HelperValueInfo[count];

        for (var i = 0; i < count; i++)
        {
            var entry = payload.Slice(HelperProtocol.Catalog.Size + (i * HelperProtocol.ValueInfo.Size), HelperProtocol.ValueInfo.Size);

            values[i] = new HelperValueInfo(
                Read32(entry, HelperProtocol.ValueInfo.Id.Offset),
                (HelperValueKind)Read32(entry, HelperProtocol.ValueInfo.Kind.Offset),
                (HelperValueSource)Read32(entry, HelperProtocol.ValueInfo.Source.Offset),
                (int)Read32(entry, HelperProtocol.ValueInfo.Package.Offset),
                (int)Read32(entry, HelperProtocol.ValueInfo.Cpu.Offset),
                Read32(entry, HelperProtocol.ValueInfo.IntervalMs.Offset),
                Text(entry, HelperProtocol.ValueInfo.Device),
                Text(entry, HelperProtocol.ValueInfo.Name));
        }

        return new HelperCatalogPart(accepted, Read32(payload, HelperProtocol.Catalog.Access.Offset), (int)total, (int)first, values);
    }

    /// <summary>A values message.</summary>
    public static HelperValuesMessage ParseValues(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < HelperProtocol.Values.Size)
        {
            throw new HelperProtocolException("a values message shorter than its header");
        }

        var count = Read32(payload, HelperProtocol.Values.Count.Offset);

        if (count > HelperProtocol.MaxSubscribed || payload.Length != HelperProtocol.Values.Size + ((int)count * HelperProtocol.Reading.Size))
        {
            throw new HelperProtocolException($"a values message of {payload.Length} bytes with {count} readings");
        }

        var readings = new HelperReading[count];

        for (var i = 0; i < count; i++)
        {
            var reading = payload.Slice(HelperProtocol.Values.Size + (i * HelperProtocol.Reading.Size), HelperProtocol.Reading.Size);

            readings[i] = new HelperReading(
                Read32(reading, HelperProtocol.Reading.Id.Offset),
                (HelperReadingStatus)Read32(reading, HelperProtocol.Reading.Status.Offset),
                BinaryPrimitives.ReadInt64LittleEndian(reading[HelperProtocol.Reading.Value.Offset..]));
        }

        return new HelperValuesMessage(
            BinaryPrimitives.ReadUInt64LittleEndian(payload[HelperProtocol.Values.TimeNs.Offset..]),
            BinaryPrimitives.ReadUInt64LittleEndian(payload[HelperProtocol.Values.IntervalNs.Offset..]),
            Read32(payload, HelperProtocol.Values.Sequence.Offset),
            Read32(payload, HelperProtocol.Values.IntervalMs.Offset),
            readings);
    }

    /// <summary>A reading in the unit the catalogue reports its kind in: watts, percent, MHz, volts.</summary>
    public static double ToCatalogueUnit(HelperValueKind kind, long value) => kind switch
    {
        HelperValueKind.Power => value / 100d,
        HelperValueKind.Share => value / 10d,
        HelperValueKind.Voltage => value / 1000d,
        _ => value,
    };

    private static void WriteHeader(byte[] message, HelperMessageType type, int payloadSize)
    {
        Write(message, HelperProtocol.Header.Type.Offset, (uint)type);
        Write(message, HelperProtocol.Header.PayloadSize.Offset, (uint)payloadSize);
    }

    private static void Write(byte[] message, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(offset), value);

    private static uint Read32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

    private static string Text(ReadOnlySpan<byte> entry, HelperField field)
    {
        var bytes = entry.Slice(field.Offset, field.Size);
        var end = bytes.IndexOf((byte)0);

        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
