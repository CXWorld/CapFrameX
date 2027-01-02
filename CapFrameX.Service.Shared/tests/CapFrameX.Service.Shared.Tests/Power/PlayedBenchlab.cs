using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;

namespace CapFrameX.Service.Shared.Tests.Power;

/// <summary>What the maker of the BENCHLAB has written down of one firmware (<c>benchlab-contracts.json</c>, taken out of his files).</summary>
public sealed record BenchlabContract(
    string Contract, int Vendor, int Product, int Firmware, int Welcome, int VendorData, int Sensors, int Powers, int Lines, int LineLength, int Voltage, int Current, int Power)
{
    /// <summary>Every firmware there is one of.</summary>
    public static IReadOnlyList<BenchlabContract> All { get; } = Read();

    /// <summary>One of them.</summary>
    public static BenchlabContract Of(int product, int firmware) => All.Single(contract => contract.Product == product && contract.Firmware == firmware);

    public override string ToString() => Contract;

    private static IReadOnlyList<BenchlabContract> Read()
    {
        using var stream = typeof(BenchlabContract).Assembly.GetManifestResourceStream("benchlab-contracts.json")!;
        using var document = JsonDocument.Parse(stream);

        return document.RootElement.GetProperty("contracts").Deserialize<BenchlabContract[]>(JsonSerializerOptions.Web)!;
    }
}

/// <summary>A BENCHLAB at the other end of a serial port. It knows three questions and keeps silent about all others, as the real one does.</summary>
public sealed class PlayedBenchlab : Stream
{
    private readonly BenchlabContract _contract;
    private readonly (int Millivolts, int Milliamperes, int Milliwatts)[] _lines;
    private readonly Queue<byte[]> _packets = new();
    private readonly List<byte> _asked = [];
    private bool _gone;

    /// <param name="contract">Which model and firmware it is.</param>
    public PlayedBenchlab(BenchlabContract contract)
    {
        _contract = contract;
        _lines = [.. Enumerable.Range(1, contract.Lines).Select(line => (12_000 + line, line * 1_000, line * 12_000))];
    }

    /// <summary>What it says to a question instead of its answer; for a device that is broken or another one.</summary>
    public Func<byte, byte[], byte[]>? Instead { get; init; }

    /// <summary>The number it gives for itself, where that is another one than its contract's.</summary>
    public (int Product, int Firmware)? Claims { get; init; }

    /// <summary>What it was asked.</summary>
    public IReadOnlyList<byte> Asked
    {
        get
        {
            lock (_packets)
            {
                return [.. _asked];
            }
        }
    }

    public bool IsClosed { get; private set; }

    /// <summary>Whether it has stopped answering.</summary>
    public bool IsSilent { get; set; }

    /// <summary>What a line says from now on.</summary>
    public void Set(int line, int millivolts, int milliamperes, int milliwatts)
    {
        lock (_packets)
        {
            _lines[line] = (millivolts, milliamperes, milliwatts);
        }
    }

    /// <summary>What it answers to a question; nothing to one it does not know.</summary>
    public byte[] Answer(byte question)
    {
        switch (question)
        {
            case 0x00:
                return [.. "BENCHLAB"u8, .. new byte[_contract.Welcome - 8]];

            case 0x0E:
                var (product, firmware) = Claims ?? (_contract.Product, _contract.Firmware);

                return new[] { (byte)_contract.Vendor, (byte)product, (byte)firmware, (byte)0xFF }[.._contract.VendorData];

            case 0x01:
                // Something everywhere, so that a wrong place does not read as nothing.
                var answer = Enumerable.Repeat((byte)0x5A, _contract.Sensors).ToArray();

                for (var line = 0; line < _lines.Length; line++)
                {
                    var at = answer.AsSpan(_contract.Powers + (line * _contract.LineLength));
                    BinaryPrimitives.WriteInt16LittleEndian(at[_contract.Voltage..], (short)_lines[line].Millivolts);
                    BinaryPrimitives.WriteInt32LittleEndian(at[_contract.Current..], _lines[line].Milliamperes);
                    BinaryPrimitives.WriteInt32LittleEndian(at[_contract.Power..], _lines[line].Milliwatts);
                }

                return answer;

            default:
                return [];
        }
    }

    /// <summary>Sends something nobody asked for.</summary>
    public void Push(byte[] bytes)
    {
        lock (_packets)
        {
            // As USB hands it over.
            foreach (var packet in bytes.Chunk(64))
            {
                _packets.Enqueue(packet);
            }

            Monitor.PulseAll(_packets);
        }
    }

    /// <summary>Pulls it out.</summary>
    public void Fail()
    {
        lock (_packets)
        {
            _gone = true;
            Monitor.PulseAll(_packets);
        }
    }

    public override int ReadTimeout { get; set; } = 500;

    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (_packets)
        {
            for (var since = Stopwatch.GetTimestamp(); ;)
            {
                ObjectDisposedException.ThrowIf(IsClosed, this);

                if (_gone)
                {
                    throw new IOException("Input/output error");
                }

                if (_packets.TryDequeue(out var packet))
                {
                    packet.CopyTo(buffer, offset);

                    return packet.Length;
                }

                var left = ReadTimeout - (int)Stopwatch.GetElapsedTime(since).TotalMilliseconds;

                if (left <= 0)
                {
                    return 0;
                }

                Monitor.Wait(_packets, left);
            }
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        lock (_packets)
        {
            if (_gone)
            {
                throw new IOException("Input/output error");
            }

            var question = buffer[offset];
            _asked.Add(question);

            if (!IsSilent)
            {
                var answer = Answer(question);
                Push(Instead?.Invoke(question, answer) ?? answer);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        lock (_packets)
        {
            IsClosed = true;
            Monitor.PulseAll(_packets);
        }

        base.Dispose(disposing);
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override bool CanTimeout => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
