using System.Collections.Concurrent;
using System.Diagnostics;

namespace CapFrameX.Service.Windows.Pmd.Tests;

/// <summary>A Powenetics at the other end of a serial port: sends its packets once it is told to, in heaps, as the port hands them over.</summary>
internal sealed class PlayedPowenetics : Stream
{
    private readonly BlockingCollection<byte[]> _heaps = [];
    private readonly List<byte> _told = [];
    private byte[] _rest = [];

    /// <summary>Whether it answers at all.</summary>
    public bool Answers { get; init; } = true;

    /// <summary>What it was told.</summary>
    public IReadOnlyList<byte> Told => _told;

    public bool IsClosed { get; private set; }

    /// <summary>A packet as the device sends it.</summary>
    /// <param name="number">Its number.</param>
    /// <param name="line">Millivolts and milliamperes of the line at an offset.</param>
    public static byte[] Packet(int number, Func<int, (int Millivolts, int Milliamperes)> line)
    {
        var packet = new byte[69];
        (packet[0], packet[1], packet[2], packet[3]) = (0xCA, 0xAC, (byte)(number >> 8), (byte)number);

        for (var offset = 2; offset <= 62; offset += 5)
        {
            var (volts, amperes) = line(offset);
            var at = offset + 2;
            (packet[at], packet[at + 1]) = ((byte)(volts >> 8), (byte)volts);
            (packet[at + 2], packet[at + 3], packet[at + 4]) = ((byte)(amperes >> 16), (byte)(amperes >> 8), (byte)amperes);
        }

        return packet;
    }

    public void Send(params byte[][] packets) => _heaps.Add([.. packets.SelectMany(packet => packet)]);

    /// <summary>Pulls it out.</summary>
    public void Fail() => _heaps.Add([]);

    public override void Write(byte[] buffer, int offset, int count)
    {
        _told.AddRange(buffer.AsSpan(offset, count));

        // "Send always", after "the calibration is fine".
        if (Answers && _told.Count == 8)
        {
            Send(Packet(0, _ => (12_000, 1_000)));
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_rest.Length == 0)
        {
            if (!_heaps.TryTake(out var heap, 100))
            {
                return IsClosed ? throw new ObjectDisposedException(nameof(PlayedPowenetics)) : 0;
            }

            _rest = heap.Length > 0 ? heap : throw new IOException("Device Error");
        }

        var taken = Math.Min(count, _rest.Length);
        _rest.AsSpan(0, taken).CopyTo(buffer.AsSpan(offset));
        _rest = _rest[taken..];

        return taken;
    }

    protected override void Dispose(bool disposing)
    {
        IsClosed = true;
        base.Dispose(disposing);
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>Waits until something is so.</summary>
    public static async Task Until(Func<bool> isSo)
    {
        for (var watch = Stopwatch.StartNew(); !isSo(); await Task.Delay(10))
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "It did not happen.");
        }
    }
}
