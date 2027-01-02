using System.Diagnostics;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Pmd.Benchlab;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Pmd;

/// <summary>A BENCHLAB that is asked at its serial port.</summary>
/// <remarks>
/// For a host without the maker's own service, which is a program for Windows; there the service of Windows asks that one. Both show the same lines by the same
/// names and make the same sums, which a test compares.
/// </remarks>
public sealed class BenchlabSerialMeter : IPowerMeter
{
    /// <summary>The number of its maker on USB, which is that of the maker of its chip.</summary>
    public const int UsbVendor = 0x0483;

    /// <summary>The number of the device on USB, likewise: any serial port made with such a chip may have it.</summary>
    public const int UsbProduct = 0x5740;

    /// <summary>How fast its port is, with eight data bits, no parity and one stop bit.</summary>
    public const int BaudRate = 115200;

    /// <summary>So many questions without an answer are the end.</summary>
    internal const int MostMisses = 3;

    private readonly Func<IReadOnlyList<string>> _find;
    private readonly Func<string, Stream> _open;
    private readonly ILogger _logger;

    /// <summary>Creates it; opens nothing.</summary>
    /// <param name="find">The serial ports with <see cref="UsbVendor"/> and <see cref="UsbProduct"/> there are now.</param>
    /// <param name="open">
    /// Opens one of them at <see cref="BaudRate"/>. A read that hears nothing within <see cref="Stream.ReadTimeout"/> answers with 0, a closed port ends one that
    /// waits. What a user can do about a port that does not open is said with a <see cref="PowerMeterException"/>.
    /// </param>
    /// <param name="logger">Records what goes wrong.</param>
    public BenchlabSerialMeter(Func<IReadOnlyList<string>> find, Func<string, Stream> open, ILogger<BenchlabSerialMeter>? logger = null)
    {
        _find = find ?? throw new ArgumentNullException(nameof(find));
        _open = open ?? throw new ArgumentNullException(nameof(open));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <inheritdoc />
    public string Id => "benchlab";

    /// <inheritdoc />
    public string Name => "BENCHLAB";

    /// <inheritdoc />
    public PlatformAvailability Availability => PlatformAvailability.Available;

    /// <inheritdoc />
    public bool NeedsPort => false;

    /// <inheritdoc />
    public IReadOnlyList<int> SampleMilliseconds { get; } = [25, 50, 100, 200, 500, 1000];

    /// <inheritdoc />
    public int DefaultSampleMilliseconds => 100;

    /// <inheritdoc />
    public IReadOnlyList<string> GetPorts() => [];

    /// <inheritdoc />
    public async Task<IPowerMeasurement> StartAsync(
        PowerMeterOptions options, Action<PowerSample> take, Action<string> ended, CancellationToken cancellationToken = default)
    {
        var ports = await Task.Run(_find, cancellationToken);
        PowerMeterException? problem = null;

        foreach (var port in ports)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await Task.Run(() => Begin(port, options.SampleMilliseconds, take, ended), CancellationToken.None) is { } measurement)
                {
                    return measurement;
                }
            }
            catch (PowerMeterException exception)
            {
                problem ??= exception;
            }
        }

        throw problem ?? new PowerMeterException(ports.Count == 0
            ? "No BENCHLAB was found. Is it connected?"
            : $"No BENCHLAB was found. What is at {string.Join(" and ", ports)} has the same chip, but does not answer like one.");
    }

    /// <returns>Nothing where the port is not a BENCHLAB's.</returns>
    private Measurement? Begin(string port, int sampleMs, Action<PowerSample> take, Action<string> ended)
    {
        Stream stream;

        try
        {
            stream = _open(port);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            throw new PowerMeterException($"{port} could not be opened. Does another program use it?", exception);
        }

        try
        {
            var connection = new BenchlabConnection(stream);

            if (connection.Identify() is not var (product, firmware))
            {
                stream.Dispose();

                return null;
            }

            var layout = BenchlabLayout.For(product, firmware) ?? throw new PowerMeterException(product is BenchlabLayout.First or BenchlabLayout.Second
                ? $"The BENCHLAB has firmware {firmware}, which this version of CapFrameX cannot read. A newer CapFrameX may."
                : $"This BENCHLAB is a model this version of CapFrameX cannot read (0x{product:X2}, firmware {firmware}). A newer CapFrameX may.");

            if (!connection.Fits(layout.Length))
            {
                throw new PowerMeterException($"The BENCHLAB does not answer as its firmware {firmware} should, so its readings cannot be trusted.");
            }

            _logger.LogInformation("A BENCHLAB (0x{Product:X2}) with firmware {Firmware} is at {Port}.", product, firmware, port);

            return new Measurement(stream, connection, layout, sampleMs, take, ended, _logger);
        }
        catch (Exception exception)
        {
            stream.Dispose();

            if (exception is IOException or TimeoutException or InvalidOperationException)
            {
                throw new PowerMeterException($"The connection to {port} was lost.", exception);
            }

            throw;
        }
    }

    private sealed class Measurement : IPowerMeasurement
    {
        private readonly Stream _stream;
        private readonly BenchlabConnection _connection;
        private readonly BenchlabLayout _layout;
        private readonly long _step;
        private readonly Action<PowerSample> _take;
        private readonly Action<string> _ended;
        private readonly ILogger _logger;
        private readonly Thread _thread;
        private readonly ManualResetEvent _stop = new(false);

        private volatile bool _disposed;
        private volatile IReadOnlyList<PowerRail> _rails = [];

        public Measurement(
            Stream stream, BenchlabConnection connection, BenchlabLayout layout, int sampleMs, Action<PowerSample> take, Action<string> ended, ILogger logger)
        {
            (_stream, _connection, _layout, _take, _ended, _logger) = (stream, connection, layout, take, ended, logger);
            _step = Math.Max(1, sampleMs) * Stopwatch.Frequency / 1000;
            _thread = new Thread(Ask) { IsBackground = true, Name = "BENCHLAB" };
            _thread.Start();
        }

        public IReadOnlyList<PowerRail> Rails => _rails;

        public double? DeviceRate => null;

        public int? Lost => null;

        public async ValueTask DisposeAsync()
        {
            _disposed = true;
            _stop.Set();

            // Closing the port is what ends a read that waits.
            await Task.Run(_stream.Dispose);

            if (await Task.Run(() => _thread.Join(TimeSpan.FromSeconds(2))))
            {
                _stop.Dispose();
            }
        }

        private void Ask()
        {
            var misses = 0;
            var next = Stopwatch.GetTimestamp();

            try
            {
                while (!_disposed)
                {
                    var asked = Stopwatch.GetTimestamp();
                    var answer = _connection.Sensors(_layout.Length);
                    var answered = Stopwatch.GetTimestamp();

                    if (!answer.IsEmpty)
                    {
                        var reading = _layout.Read(answer);
                        misses = 0;
                        _rails = reading.Rails;
                        _take(new PowerSample((asked + answered) / 2d / Stopwatch.Frequency, (float)reading.Gpu, (float)reading.Cpu, (float)reading.System));
                    }
                    else if (++misses == MostMisses)
                    {
                        if (!_disposed)
                        {
                            _ended("The BENCHLAB stopped answering. Is it still connected?");
                        }

                        return;
                    }

                    // On a grid, so that the time an answer takes does not add up. What is late is left out and not made up for.
                    next = Math.Max(next + _step, answered);
                    _stop.WaitOne((int)((next - answered) * 1000 / Stopwatch.Frequency));
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (!_disposed)
                {
                    _logger.LogWarning(exception, "The serial port of the BENCHLAB cannot be read any more.");
                    _ended("The connection to the device was lost.");
                }
            }
        }
    }
}
