#nullable enable

using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using CapFrameX.PMD.Powenetics;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using RJCP.IO.Ports;

namespace CapFrameX.Service.Windows.Pmd;

/// <summary>A Powenetics v2 at a serial port.</summary>
/// <remarks>
/// <para>
/// The device sends about a thousand packets a second, each with a number and no time. When a packet was sent is worked out by 1.9's
/// <see cref="PoweneticsPacketClock"/>, which is compiled in unchanged.
/// </para>
/// <para>
/// <b>Not 1.9's driver</b> (<c>PoweneticsUSBDriver</c>): it reads in an event of the port and throws on what goes wrong there. That is a thread of the
/// library's with nobody to catch it, so a device pulled out at the wrong moment ends the program - here a service with a capture in it. This one reads in a
/// thread of its own, and an error is the end of the measurement. The bytes mean the same, which a test compares.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class PoweneticsMeter : IPowerMeter
{
    /// <summary>How long the device may take to say something.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    private static readonly byte[] CalibrationIsFine = [0xCA, 0xAC, 0xBD, 0x01];
    private static readonly byte[] SendAlways = [0xCA, 0xAC, 0xBD, 0x90];

    private readonly ILogger _logger;
    private readonly Func<string, Stream> _open;
    private readonly Func<IReadOnlyList<string>> _ports;

    /// <summary>Creates it; opens nothing.</summary>
    /// <param name="logger">Records what goes wrong.</param>
    public PoweneticsMeter(ILogger<PoweneticsMeter>? logger = null)
        : this(Open, SerialPorts, logger)
    {
    }

    internal PoweneticsMeter(Func<string, Stream> open, Func<IReadOnlyList<string>> ports, ILogger<PoweneticsMeter>? logger = null)
    {
        _open = open;
        _ports = ports;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <inheritdoc />
    public string Id => "powenetics";

    /// <inheritdoc />
    public string Name => "Powenetics v2";

    /// <inheritdoc />
    public PlatformAvailability Availability => PlatformAvailability.Available;

    /// <inheritdoc />
    public bool NeedsPort => true;

    /// <inheritdoc />
    public IReadOnlyList<int> SampleMilliseconds { get; } = [1, 2, 5, 10, 20, 50, 100, 200, 250, 500];

    /// <inheritdoc />
    public int DefaultSampleMilliseconds => 10;

    /// <inheritdoc />
    public IReadOnlyList<string> GetPorts() => _ports();

    /// <inheritdoc />
    public async Task<IPowerMeasurement> StartAsync(
        PowerMeterOptions options, Action<PowerSample> take, Action<string> ended, CancellationToken cancellationToken = default)
    {
        var port = options.Port ?? throw new PowerMeterException($"Choose the serial port {Name} is at.");
        Stream stream;

        try
        {
            stream = await Task.Run(() => _open(port), cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            throw new PowerMeterException($"{port} could not be opened. Does another program use it?", exception);
        }

        var measurement = new Measurement(stream, options.SampleMilliseconds, take, ended, _logger);

        try
        {
            await measurement.BeginAsync(cancellationToken).WaitAsync(Patience, cancellationToken);
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or InvalidOperationException)
        {
            await measurement.DisposeAsync();

            throw new PowerMeterException($"Nothing at {port} answers like a {Name}.", exception);
        }
        catch
        {
            await measurement.DisposeAsync();

            throw;
        }

        return measurement;
    }

    private static Stream Open(string port)
    {
        var stream = new SerialPortStream(port, 921600, 8, Parity.None, StopBits.One) { ReadTimeout = 500, WriteTimeout = 500 };

        try
        {
            stream.Open();
        }
        catch
        {
            stream.Dispose();

            throw;
        }

        return stream;
    }

    /// <summary>The serial ports Windows has now, COM2 before COM10.</summary>
    private static IReadOnlyList<string> SerialPorts()
    {
        using var map = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");

        return [.. (map?.GetValueNames() ?? [])
            .Select(name => map!.GetValue(name) as string)
            .OfType<string>()
            .Where(name => name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name.Length)
            .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The lines of the device: where each lies in a packet, and what it feeds.</summary>
    /// <remarks>The slot feeds the graphics card and hangs on the ATX cable, so the whole is without it. As in 1.9.</remarks>
    internal static readonly (string Name, int Offset, bool Gpu, bool Cpu, bool Whole)[] Lines =
    [
        ("PCIe slot 12 V", 57, true, false, false),
        ("PCIe slot 3.3 V", 52, true, false, false),
        ("PCIe 1", 62, true, false, true),
        ("PCIe 2", 47, true, false, true),
        ("PCIe 3", 42, true, false, true),
        ("EPS 1", 22, false, true, true),
        ("EPS 2", 37, false, true, true),
        ("EPS 3", 32, false, true, true),
        ("ATX 12 V", 12, false, false, true),
        ("ATX 5 V", 17, false, false, true),
        ("ATX 3.3 V", 2, false, false, true),
        ("ATX 5 V standby", 7, false, false, true),
    ];

    private const int AtxStandby = 11;
    private const int Atx33 = 10;

    /// <summary>One packet: volts and amperes of every line.</summary>
    /// <param name="data">The packet after its two leading bytes.</param>
    /// <param name="volts">Takes the volts.</param>
    /// <param name="amperes">Takes the amperes.</param>
    internal static void Read(ReadOnlySpan<byte> data, Span<float> volts, Span<float> amperes)
    {
        for (var line = 0; line < Lines.Length; line++)
        {
            var at = Lines[line].Offset;
            volts[line] = ((data[at] * 256) + data[at + 1]) / 1000f;
            amperes[line] = ((data[at + 2] * 65536) + (data[at + 3] * 256) + data[at + 4]) / 1000f;
        }

        // Without an ATX connector that line says nonsense.
        if (volts[Atx33] <= 1)
        {
            volts[AtxStandby] = amperes[AtxStandby] = 0;
        }
    }

    private sealed class Measurement : IPowerMeasurement
    {
        private const int PacketLength = 69;
        private const long RailMilliseconds = 250;

        private readonly Stream _stream;
        private readonly int _sampleMs;
        private readonly Action<PowerSample> _take;
        private readonly Action<string> _ended;
        private readonly ILogger _logger;
        private readonly PoweneticsPacketClock _clock = new();
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Thread _thread;
        private readonly Sums _bin = new();
        private readonly Sums _rail = new();

        private volatile bool _disposed;
        private volatile IReadOnlyList<PowerRail> _rails = [];
        private long _binAt = long.MinValue;
        private long _railSince = long.MinValue;
        private long _rateSince;
        private int _ratePackets;
        private double _rate = double.NaN;

        public Measurement(Stream stream, int sampleMs, Action<PowerSample> take, Action<string> ended, ILogger logger)
        {
            (_stream, _sampleMs, _take, _ended, _logger) = (stream, Math.Max(1, sampleMs), take, ended, logger);
            _thread = new Thread(Listen) { IsBackground = true, Name = "Powenetics" };
        }

        public IReadOnlyList<PowerRail> Rails => _rails;

        public double? DeviceRate => Volatile.Read(ref _rate) is var rate && double.IsFinite(rate) ? rate : null;

        public int? Lost => _clock.LostPackets;

        /// <summary>Has the device send, and answers with its first packet.</summary>
        public async Task BeginAsync(CancellationToken cancellationToken)
        {
            _thread.Start();
            await _stream.WriteAsync(CalibrationIsFine, cancellationToken);
            await Task.Delay(100, cancellationToken);
            await _stream.WriteAsync(SendAlways, cancellationToken);
            await _first.Task;
        }

        public async ValueTask DisposeAsync()
        {
            _disposed = true;

            // Closing the port is what ends a read that waits.
            await Task.Run(_stream.Dispose);

            if (_thread.IsAlive)
            {
                await Task.Run(() => _thread.Join(TimeSpan.FromSeconds(2)));
            }
        }

        private void Listen()
        {
            var buffer = new byte[1 << 16];
            var count = 0;

            try
            {
                while (!_disposed)
                {
                    var read = _stream.Read(buffer, count, buffer.Length - count);

                    // Nothing within the time the port waits. Whether that is the end is decided by whoever wants the readings.
                    if (read > 0)
                    {
                        count = Take(buffer, count + read, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
                    }
                    else if (!_disposed)
                    {
                        Thread.Sleep(5);
                    }
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (_disposed)
                {
                    return;
                }

                _logger.LogWarning(exception, "The serial port of the Powenetics cannot be read any more.");

                if (!_first.TrySetException(new IOException("The port cannot be read.", exception)))
                {
                    _ended("The connection to the device was lost.");
                }
            }
        }

        /// <summary>Takes the whole packets out of what was read, and moves the rest to the front.</summary>
        /// <returns>How many bytes are left.</returns>
        private int Take(byte[] buffer, int count, double arrival)
        {
            var at = 0;

            while (true)
            {
                while (at < count - 1 && (buffer[at] != 0xCA || buffer[at + 1] != 0xAC))
                {
                    at++;
                }

                if (count - at < PacketLength)
                {
                    break;
                }

                OnPacket(buffer.AsSpan(at + 2, PacketLength - 2), arrival);
                at += PacketLength;
            }

            // A last byte that is no beginning of anything is not worth keeping.
            if (count - at == 1 && buffer[at] != 0xCA)
            {
                at = count;
            }

            Buffer.BlockCopy(buffer, at, buffer, 0, count - at);

            return count - at;
        }

        private void OnPacket(ReadOnlySpan<byte> data, double arrival)
        {
            var time = _clock.OnPacket((data[0] * 256) + data[1], arrival);
            Span<float> volts = stackalloc float[Lines.Length];
            Span<float> amperes = stackalloc float[Lines.Length];
            PoweneticsMeter.Read(data, volts, amperes);

            // Bins by time and not by number: the device does not send exactly one packet in a millisecond. Whole milliseconds first, as 1.9 does.
            var milliseconds = (long)Math.Floor(time * 1000);
            var bin = Math.DivRem(milliseconds, _sampleMs, out var rest) - (rest < 0 ? 1 : 0);

            if (bin > _binAt && _bin.Count > 0)
            {
                _take(_bin.Sample(((_binAt * _sampleMs) + (0.5 * _sampleMs)) / 1000));
                _bin.Clear();
            }

            if (_bin.Count == 0)
            {
                _binAt = bin;
            }

            _bin.Add(volts, amperes);
            _rail.Add(volts, amperes);

            if (_railSince == long.MinValue)
            {
                _railSince = milliseconds;
            }
            else if (milliseconds - _railSince >= RailMilliseconds)
            {
                _rails = _rail.Rails();
                _rail.Clear();
                _railSince = milliseconds;
            }

            CountPackets();
            _first.TrySetResult();
        }

        private void CountPackets()
        {
            var now = Stopwatch.GetTimestamp();

            if (_rateSince == 0)
            {
                _rateSince = now;
            }
            else if (_ratePackets++ >= 0 && Stopwatch.GetElapsedTime(_rateSince, now) is { TotalSeconds: >= 2 } elapsed)
            {
                Volatile.Write(ref _rate, _ratePackets / elapsed.TotalSeconds);
                (_rateSince, _ratePackets) = (now, 0);
            }
        }
    }

    /// <summary>What packets come to together.</summary>
    internal sealed class Sums
    {
        private readonly double[] _volts = new double[Lines.Length];
        private readonly double[] _amperes = new double[Lines.Length];
        private readonly double[] _watts = new double[Lines.Length];

        public int Count { get; private set; }

        public void Clear()
        {
            Count = 0;
            Array.Clear(_volts);
            Array.Clear(_amperes);
            Array.Clear(_watts);
        }

        public void Add(ReadOnlySpan<float> volts, ReadOnlySpan<float> amperes)
        {
            Count++;

            for (var line = 0; line < Lines.Length; line++)
            {
                _volts[line] += volts[line];
                _amperes[line] += amperes[line];

                // Of each packet: the mean of a product is not the product of the means.
                _watts[line] += volts[line] * amperes[line];
            }
        }

        public PowerSample Sample(double seconds)
        {
            double gpu = 0, cpu = 0, whole = 0;

            for (var line = 0; line < Lines.Length; line++)
            {
                var watts = _watts[line] / Count;
                gpu += Lines[line].Gpu ? watts : 0;
                cpu += Lines[line].Cpu ? watts : 0;
                whole += Lines[line].Whole ? watts : 0;
            }

            return new PowerSample(seconds, (float)gpu, (float)cpu, (float)whole);
        }

        public IReadOnlyList<PowerRail> Rails() =>
            [.. Lines.Select((line, at) => new PowerRail(line.Name, _volts[at] / Count, _amperes[at] / Count, _watts[at] / Count))];
    }
}
