using System.Buffers.Binary;
using System.Text;
using CapFrameX.Service.Linux.Telemetry.Helper;

namespace CapFrameX.Service.Linux.Tests.Telemetry.Helper;

/// <summary>
/// A telemetry helper in memory, behind the transport the client talks to: it answers a hello
/// with its catalogue, records what it is sent, and sends what a test tells it to - values,
/// nonsense, or the end of the connection. The messages are built from the protocol's layout,
/// which <see cref="HelperProtocolLayoutTests"/> holds to the C header.
/// </summary>
internal sealed class FakeHelperTransport : IHelperTransport
{
    /// <summary>Whether the socket exists.</summary>
    public bool Installed { get; set; } = true;

    /// <summary>What connecting throws, when it should fail although the socket exists.</summary>
    public HelperUnreachableException? Refusal { get; set; }

    /// <summary>The catalogue a hello is answered with.</summary>
    public List<HelperValueInfo> Catalogue { get; } = [];

    /// <summary>Whether a hello is answered at all; a helper that hangs does not.</summary>
    public bool Answers { get; set; } = true;

    /// <summary>Whether it says it speaks another protocol version.</summary>
    public bool OtherVersion { get; set; }

    /// <summary>Every connection made, the latest last.</summary>
    public List<FakeHelperConnection> Connections { get; } = [];

    /// <summary>The connection made last.</summary>
    public FakeHelperConnection Current => Connections[^1];

    /// <summary>How often <see cref="Exists"/> was asked.</summary>
    public int ExistsCalls { get; private set; }

    /// <summary>Adds a value to the catalogue, with the next id.</summary>
    public HelperValueInfo Offer(HelperValueKind kind, HelperValueKey key, uint intervalMs = 100)
    {
        var info = new HelperValueInfo((uint)Catalogue.Count, kind, key.Source, key.Package, key.Cpu, intervalMs, key.Device, key.Name);
        Catalogue.Add(info);

        return info;
    }

    /// <inheritdoc />
    public bool Exists(string path)
    {
        ExistsCalls++;

        return Installed;
    }

    /// <inheritdoc />
    public IHelperConnection Connect(string path)
    {
        if (!Installed)
        {
            throw new HelperUnreachableException($"its socket {path} does not exist", installed: false);
        }

        if (Refusal is not null)
        {
            throw Refusal;
        }

        var connection = new FakeHelperConnection(this);
        Connections.Add(connection);

        return connection;
    }

    /// <summary>The message a values message of the helper is: a header and the readings.</summary>
    public static byte[] Values(uint intervalMs, ulong intervalNs, params (uint Id, HelperReadingStatus Status, long Value)[] readings)
    {
        var payload = new byte[HelperProtocol.Values.Size + (readings.Length * HelperProtocol.Reading.Size)];

        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(HelperProtocol.Values.IntervalNs.Offset), intervalNs);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(HelperProtocol.Values.Count.Offset), (uint)readings.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(HelperProtocol.Values.IntervalMs.Offset), intervalMs);

        for (var i = 0; i < readings.Length; i++)
        {
            var at = HelperProtocol.Values.Size + (i * HelperProtocol.Reading.Size);

            BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(at + HelperProtocol.Reading.Value.Offset), readings[i].Value);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(at + HelperProtocol.Reading.Id.Offset), readings[i].Id);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(at + HelperProtocol.Reading.Status.Offset), (uint)readings[i].Status);
        }

        return Message(HelperMessageType.Values, payload);
    }

    /// <summary>A message: the header and a payload.</summary>
    public static byte[] Message(HelperMessageType type, byte[] payload)
    {
        var message = new byte[HelperProtocol.Header.Size + payload.Length];

        BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(HelperProtocol.Header.Type.Offset), (uint)type);
        BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(HelperProtocol.Header.PayloadSize.Offset), (uint)payload.Length);
        payload.CopyTo(message, HelperProtocol.Header.Size);

        return message;
    }

    /// <summary>The catalogue as the helper sends it, in parts of at most <see cref="HelperProtocol.MaxCatalogPerMessage"/>.</summary>
    public IEnumerable<byte[]> CatalogMessages()
    {
        var total = OtherVersion ? 0 : Catalogue.Count;
        var first = 0;

        do
        {
            var count = Math.Min(total - first, HelperProtocol.MaxCatalogPerMessage);
            var payload = new byte[HelperProtocol.Catalog.Size + (count * HelperProtocol.ValueInfo.Size)];
            var span = payload.AsSpan();

            BinaryPrimitives.WriteUInt32LittleEndian(span[HelperProtocol.Catalog.Magic.Offset..], HelperProtocol.Magic);
            BinaryPrimitives.WriteUInt32LittleEndian(span[HelperProtocol.Catalog.ProtocolVersion.Offset..], OtherVersion ? 2u : HelperProtocol.Version);
            BinaryPrimitives.WriteUInt32LittleEndian(span[HelperProtocol.Catalog.Accepted.Offset..], OtherVersion ? 0u : 1u);
            BinaryPrimitives.WriteUInt32LittleEndian(span[HelperProtocol.Catalog.Access.Offset..], HelperProtocol.AccessPerf);
            BinaryPrimitives.WriteUInt32LittleEndian(span[HelperProtocol.Catalog.Total.Offset..], (uint)total);
            BinaryPrimitives.WriteUInt32LittleEndian(span[HelperProtocol.Catalog.First.Offset..], (uint)first);
            BinaryPrimitives.WriteUInt32LittleEndian(span[HelperProtocol.Catalog.Count.Offset..], (uint)count);

            for (var i = 0; i < count; i++)
            {
                var value = Catalogue[first + i];
                var entry = span.Slice(HelperProtocol.Catalog.Size + (i * HelperProtocol.ValueInfo.Size), HelperProtocol.ValueInfo.Size);

                BinaryPrimitives.WriteUInt32LittleEndian(entry[HelperProtocol.ValueInfo.Id.Offset..], value.Id);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[HelperProtocol.ValueInfo.Kind.Offset..], (uint)value.Kind);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[HelperProtocol.ValueInfo.Source.Offset..], (uint)value.Source);
                BinaryPrimitives.WriteInt32LittleEndian(entry[HelperProtocol.ValueInfo.Package.Offset..], value.Package);
                BinaryPrimitives.WriteInt32LittleEndian(entry[HelperProtocol.ValueInfo.Cpu.Offset..], value.Cpu);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[HelperProtocol.ValueInfo.IntervalMs.Offset..], value.IntervalMs);
                Encoding.UTF8.GetBytes(value.Device).CopyTo(entry[HelperProtocol.ValueInfo.Device.Offset..]);
                Encoding.UTF8.GetBytes(value.Name).CopyTo(entry[HelperProtocol.ValueInfo.Name.Offset..]);
            }

            yield return Message(HelperMessageType.Catalog, payload);

            first += count;
        }
        while (first < total);
    }
}

/// <summary>One connection to the helper in memory.</summary>
internal sealed class FakeHelperConnection(FakeHelperTransport helper) : IHelperConnection
{
    private readonly Queue<byte[]> _toClient = new();

    /// <summary>Every message the client sent.</summary>
    public List<byte[]> Sent { get; } = [];

    /// <summary>Whether the client closed it.</summary>
    public bool Disposed { get; private set; }

    /// <summary>Whether the helper closed it.</summary>
    public bool ClosedByHelper { get; private set; }

    /// <summary>The subscriptions the client sent, interval and ids, in order.</summary>
    public List<(uint IntervalMs, uint[] Ids)> Subscriptions { get; } = [];

    /// <summary>The latest subscription.</summary>
    public (uint IntervalMs, uint[] Ids) Subscription => Subscriptions[^1];

    /// <summary>Queues a message for the client.</summary>
    public void Push(byte[] message) => _toClient.Enqueue(message);

    /// <summary>The helper leaves: the client reads the end of the connection.</summary>
    public void CloseFromHelper() => ClosedByHelper = true;

    /// <inheritdoc />
    public void Send(ReadOnlySpan<byte> message)
    {
        if (ClosedByHelper || Disposed)
        {
            throw new IOException("Broken pipe");
        }

        Sent.Add(message.ToArray());

        var type = (HelperMessageType)BinaryPrimitives.ReadUInt32LittleEndian(message);

        if (type == HelperMessageType.Hello && helper.Answers)
        {
            foreach (var part in helper.CatalogMessages())
            {
                _toClient.Enqueue(part);
            }
        }
        else if (type == HelperMessageType.Subscribe)
        {
            var body = message[HelperProtocol.Header.Size..];
            var count = BinaryPrimitives.ReadUInt32LittleEndian(body[HelperProtocol.Subscribe.Count.Offset..]);
            var ids = new uint[count];

            for (var i = 0; i < count; i++)
            {
                ids[i] = BinaryPrimitives.ReadUInt32LittleEndian(body[(HelperProtocol.Subscribe.Size + (i * 4))..]);
            }

            Subscriptions.Add((BinaryPrimitives.ReadUInt32LittleEndian(body[HelperProtocol.Subscribe.IntervalMs.Offset..]), ids));
        }
    }

    /// <inheritdoc />
    public int Receive(Span<byte> buffer, TimeSpan wait)
    {
        if (_toClient.TryDequeue(out var message))
        {
            message.CopyTo(buffer);

            return message.Length;
        }

        return ClosedByHelper ? 0 : -1;
    }

    /// <inheritdoc />
    public void Dispose() => Disposed = true;
}
