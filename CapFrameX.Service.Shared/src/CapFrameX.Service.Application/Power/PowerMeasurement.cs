using System.Globalization;
using CapFrameX.PMD;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Power;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Power;

/// <summary>What a capture gets of a power measurement: watts on the grid of the record's format, one value every <paramref name="SampleMs"/> from its first frame on.</summary>
/// <param name="SampleMs">The step of the grid.</param>
/// <param name="Gpu">Watts into the graphics card.</param>
/// <param name="Cpu">Watts into the processor.</param>
/// <param name="System">Watts into the whole PC.</param>
/// <param name="Problem">What is missing, in words for the capture log.</param>
public sealed record CapturedPower(int SampleMs, float[] Gpu, float[] Cpu, float[] System, string? Problem);

/// <summary>
/// The power measurement device: at most one measures at a time, for the page that shows it, the captures that take it in and the overlay.
/// </summary>
/// <remarks>
/// <para>
/// It measures from its start to its stop, whoever looks: the user has connected a device and wants its numbers, and a capture cannot wait until
/// a serial port is open. Nothing starts by itself unless the user wants that.
/// </para>
/// <para>
/// What came in lately is kept for the page. A capture keeps its own, since it may be longer. The readings are timed on the clock of the frames,
/// because no device sends exactly as many as it says (<see cref="PmdTimeSeriesResampler"/>).
/// </para>
/// </remarks>
public sealed class PowerMeasurement : IAsyncDisposable
{
    /// <summary>How far back the page can look.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);

    /// <summary>How long a device may be silent. One that was pulled out says nothing of it.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(5);

    /// <summary>What "now" is the mean of.</summary>
    public static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(500);

    /// <summary>The most points of a chart.</summary>
    public const int MostPoints = 600;

    private readonly IReadOnlyList<IPowerMeter> _meters;
    private readonly SettingsStore _settings;
    private readonly IBridgeEventPublisher _events;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    // One start or stop at a time; the lock is for what the device's thread touches.
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Lock _gate = new();
    private readonly List<PowerSample> _samples = [];
    private readonly List<Recording> _recordings = [];

    private IPowerMeasurement? _running;
    private ITimer? _watch;
    private string _state = PowerStates.Off;
    private string? _problem;
    private string? _meter;
    private string? _port;
    private int? _sampleMs;
    private long _lastSample;
    private int _number;

    // Where the readings that still count begin: taking one off the front of a list each time would move all others.
    private int _oldest;
    private bool _disposed;

    /// <summary>Creates it; nothing measures.</summary>
    /// <param name="meters">The devices this host can speak to.</param>
    /// <param name="settings">What the user has set.</param>
    /// <param name="events">Hears of every change.</param>
    /// <param name="time">The clock, that of the frames.</param>
    /// <param name="logger">Records what the device does.</param>
    public PowerMeasurement(
        IEnumerable<IPowerMeter> meters, SettingsStore settings, IBridgeEventPublisher events, TimeProvider time, ILogger<PowerMeasurement> logger)
    {
        ArgumentNullException.ThrowIfNull(meters);

        _meters = [.. meters];
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Whether this host can speak to any device.</summary>
    public PlatformAvailability Availability =>
        _meters.Count == 0 ? PlatformAvailability.Unavailable("Power measurement devices are supported on Windows only.")
        : _meters.FirstOrDefault(meter => meter.Availability.IsAvailable) is { } able ? able.Availability
        : _meters[0].Availability;

    /// <summary>Whether a device measures.</summary>
    public bool IsMeasuring
    {
        get
        {
            lock (_gate)
            {
                return _state == PowerStates.Measuring;
            }
        }
    }

    /// <summary>How it stands, and what devices there could be.</summary>
    public PowerStatusDto Status()
    {
        var meters = _meters.Select(meter =>
        {
            var availability = meter.Availability;

            return new PowerMeterDto(
                meter.Id, meter.Name, availability.IsAvailable, availability.Reason, meter.NeedsPort, meter.NeedsPort ? meter.GetPorts() : [],
                meter.SampleMilliseconds, meter.DefaultSampleMilliseconds);
        }).ToArray();

        lock (_gate)
        {
            return new PowerStatusDto(_state, _problem, _meter, _port, _sampleMs, Rate(), _running?.Lost, meters);
        }
    }

    /// <summary>Begins to measure; what measured before is ended.</summary>
    /// <param name="meterId">Which device.</param>
    /// <param name="port">The serial port it is at.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <exception cref="PowerMeterException">It does not measure. The status says the same.</exception>
    public async Task StartAsync(string meterId, string? port, CancellationToken cancellationToken = default)
    {
        var meter = _meters.FirstOrDefault(known => known.Id == meterId) ?? throw new PowerMeterException("This service does not know such a device.");

        // The name of a port opens a device of Windows, so it has to be one of those there are.
        var at = meter.NeedsPort
            ? meter.GetPorts().FirstOrDefault(known => string.Equals(known, port, StringComparison.OrdinalIgnoreCase))
                ?? throw new PowerMeterException(string.IsNullOrWhiteSpace(port) ? $"Choose the serial port {meter.Name} is at." : $"There is no serial port {port}. Is {meter.Name} connected?")
            : null;

        await _turn.WaitAsync(cancellationToken);

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await EndAsync();

            var sample = Fitting(meter, _settings.Current.Power?.SampleMs);
            int number;

            lock (_gate)
            {
                number = ++_number;
                (_state, _problem, _meter, _port, _sampleMs) = (PowerStates.Starting, null, meter.Id, at, sample);
                _samples.Clear();
                _oldest = 0;
                _lastSample = _time.GetTimestamp();
            }

            Announce();

            try
            {
                var running = await meter.StartAsync(new PowerMeterOptions(at, sample), reading => Take(number, reading), why => _ = FailAsync(number, why), cancellationToken);

                lock (_gate)
                {
                    _running = running;
                    _state = PowerStates.Measuring;
                    _lastSample = _time.GetTimestamp();
                }

                _watch = _time.CreateTimer(_ => Watch(number), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
                _logger.LogInformation("{Meter} measures{Port}, a reading every {Sample} ms.", meter.Name, at is null ? "" : $" at {at}", sample);
                await RememberAsync(meter.Id, at);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                var why = exception switch
                {
                    PowerMeterException => exception.Message,
                    OperationCanceledException => "The start was cancelled.",
                    _ => $"{meter.Name} does not measure: {exception.Message}",
                };

                _logger.LogWarning(exception, "{Meter} does not measure.", meter.Name);

                lock (_gate)
                {
                    _number++;
                    (_state, _problem) = (PowerStates.Failed, why);
                }

                throw exception as PowerMeterException ?? new PowerMeterException(why, exception);
            }
            finally
            {
                Announce();
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Ends the measurement. Nothing happens where none runs.</summary>
    public async Task StopAsync()
    {
        await _turn.WaitAsync();

        try
        {
            await EndAsync();

            lock (_gate)
            {
                (_state, _problem) = (PowerStates.Off, null);
            }

            Announce();
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>What was measured over the last while.</summary>
    /// <param name="seconds">How long.</param>
    public PowerReadingsDto Readings(int seconds)
    {
        PowerSample[] samples;
        string state;
        IReadOnlyList<PowerRail> rails;
        double? rate;
        int? lost;
        var now = Seconds(_time.GetTimestamp());

        lock (_gate)
        {
            state = _state;
            samples = [.. _samples.Skip(Since(now - seconds))];
            rails = _state == PowerStates.Measuring ? _running?.Rails ?? [] : [];
            rate = Rate();
            lost = _running?.Lost;
        }

        // Every point is a mean over the same while, on a grid of its own that stands still, so that a chart does not flicker as it moves on.
        var width = Math.Max((double)seconds / MostPoints, (_sampleMs ?? 1) / 1000d);
        var zero = _time.GetUtcNow().ToUnixTimeMilliseconds() - (now * 1000);
        List<long> times = [];
        List<double> gpu = [], cpu = [], system = [];

        for (var from = 0; from < samples.Length;)
        {
            var place = Math.Floor(samples[from].Seconds / width);
            var to = from;
            double gpuSum = 0, cpuSum = 0, systemSum = 0;

            for (; to < samples.Length && Math.Floor(samples[to].Seconds / width) <= place; to++)
            {
                gpuSum += samples[to].Gpu;
                cpuSum += samples[to].Cpu;
                systemSum += samples[to].System;
            }

            times.Add((long)(zero + ((place + 0.5) * width * 1000)));
            gpu.Add(Round(gpuSum / (to - from)));
            cpu.Add(Round(cpuSum / (to - from)));
            system.Add(Round(systemSum / (to - from)));
            from = to;
        }

        return new PowerReadingsDto(
            state,
            times,
            gpu,
            cpu,
            system,
            Statistics(samples, now, sample => sample.Gpu),
            Statistics(samples, now, sample => sample.Cpu),
            Statistics(samples, now, sample => sample.System),
            [.. rails.Select(rail => new PowerRailDto(rail.Name, rail.Volts is { } volts ? Math.Round(volts, 2) : null, rail.Amperes is { } amperes ? Math.Round(amperes, 2) : null, Round(rail.Watts)))],
            rate,
            lost);
    }

    /// <summary>One of the three powers as it is now, for the overlay; <c>null</c> while nothing measures.</summary>
    /// <param name="key">One of <see cref="OverlayKeys"/>.</param>
    public double? Now(string key)
    {
        Func<PowerSample, float>? pick = key switch
        {
            "pmdGpuPower" => sample => sample.Gpu,
            "pmdCpuPower" => sample => sample.Cpu,
            "pmdSystemPower" => sample => sample.System,
            _ => null,
        };

        if (pick is null)
        {
            return null;
        }

        lock (_gate)
        {
            return _state == PowerStates.Measuring ? Mean(_samples, Seconds(_time.GetTimestamp()), pick) : null;
        }
    }

    /// <summary>What a design of the overlay calls the three powers, as in 1.x.</summary>
    public static IReadOnlyList<string> OverlayKeys { get; } = ["pmdGpuPower", "pmdCpuPower", "pmdSystemPower"];

    /// <summary>Begins to keep what is measured, for a capture; <c>null</c> where nothing measures or the user does not want it.</summary>
    public IDisposable? Record()
    {
        lock (_gate)
        {
            if (_state != PowerStates.Measuring || _settings.Current.Power is not { LogWithCaptures: true })
            {
                return null;
            }

            var recording = new Recording(this, _sampleMs ?? 1);

            // From before the start on, so that the first frame has a reading.
            recording.Samples.AddRange(_samples.TakeLast(1000));
            _recordings.Add(recording);

            return recording;
        }
    }

    /// <summary>Ends it and puts the readings on the time line of the run.</summary>
    /// <param name="recorded">What <see cref="Record"/> returned.</param>
    /// <param name="startSeconds">When the run's first frame started, on the frames' clock.</param>
    /// <param name="durationSeconds">How long the run is.</param>
    public static CapturedPower? Finish(IDisposable recorded, double startSeconds, double durationSeconds)
    {
        if (recorded is not Recording recording)
        {
            return null;
        }

        recorded.Dispose();

        var samples = recording.Samples;
        var step = recording.SampleMs / 1000d;

        if (samples.Count == 0 || samples[^1].Seconds < startSeconds || samples[0].Seconds > startSeconds + durationSeconds)
        {
            return new CapturedPower(recording.SampleMs, [], [], [], "The power measurement device sent nothing during the capture.");
        }

        var count = (int)(durationSeconds / step) + 1;
        var times = samples.Select(sample => sample.Seconds).ToArray();

        float[] On(Func<PowerSample, float> pick) => PmdTimeSeriesResampler.Resample(times, [.. samples.Select(pick)], startSeconds, step, count);

        // 1.x's measure: a reading may come a step late, and what is not covered repeats the nearest one.
        var slack = Math.Max(2 * step, 0.25);
        var first = Math.Max(0, times[0] - startSeconds);
        var last = Math.Min(durationSeconds, times[^1] - startSeconds);
        var problem = first > slack || last < durationSeconds - slack
            ? string.Create(CultureInfo.InvariantCulture, $"The power measurement covers {first:0.0} s to {last:0.0} s of the capture; the rest repeats the nearest reading.")
            : null;

        return new CapturedPower(recording.SampleMs, On(sample => sample.Gpu), On(sample => sample.Cpu), On(sample => sample.System), problem);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _turn.WaitAsync();

        try
        {
            _disposed = true;
            await EndAsync();
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>The time a reading stands for that the device knows and that comes closest to the one wanted.</summary>
    internal static int Fitting(IPowerMeter meter, int? wanted) =>
        wanted is { } ms ? meter.SampleMilliseconds.MinBy(known => Math.Abs(known - ms)) : meter.DefaultSampleMilliseconds;

    private void Take(int number, PowerSample sample)
    {
        if (!float.IsFinite(sample.Gpu) || !float.IsFinite(sample.Cpu) || !float.IsFinite(sample.System))
        {
            return;
        }

        lock (_gate)
        {
            if (number != _number)
            {
                return;
            }

            _lastSample = _time.GetTimestamp();
            _samples.Add(sample);

            while (_samples[_oldest].Seconds < sample.Seconds - Kept.TotalSeconds)
            {
                _oldest++;
            }

            if (_oldest > 10_000 && _oldest > _samples.Count / 2)
            {
                _samples.RemoveRange(0, _oldest);
                _oldest = 0;
            }

            foreach (var recording in _recordings)
            {
                recording.Samples.Add(sample);
            }
        }
    }

    private void Watch(int number)
    {
        lock (_gate)
        {
            if (number != _number || _time.GetElapsedTime(_lastSample) < Silence)
            {
                return;
            }
        }

        _ = FailAsync(number, "The device stopped sending. Is it still connected?");
    }

    private async Task FailAsync(int number, string why)
    {
        await _turn.WaitAsync();

        try
        {
            lock (_gate)
            {
                if (number != _number || _running is null)
                {
                    return;
                }
            }

            _logger.LogWarning("The power measurement ended: {Reason}", why);
            await EndAsync();

            lock (_gate)
            {
                (_state, _problem) = (PowerStates.Failed, why);
            }

            Announce();
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Ends what runs. In the turn of the caller.</summary>
    private async Task EndAsync()
    {
        IPowerMeasurement? running;
        _watch?.Dispose();
        _watch = null;

        lock (_gate)
        {
            _number++;
            running = _running;
            _running = null;
        }

        if (running is null)
        {
            return;
        }

        try
        {
            await running.DisposeAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The power measurement did not end as it should.");
        }
    }

    private async Task RememberAsync(string meter, string? port)
    {
        if (_settings.Current.Power is { } known && (known.Meter != meter || known.Port != port))
        {
            await _settings.ApplyAsync(new AppSettingsPatch(Power: new PowerSettingsPatch(Meter: meter, Port: port ?? "")));
        }
    }

    /// <summary>The index of the first reading after a moment. Under the lock.</summary>
    private int Since(double moment)
    {
        int from = _oldest, to = _samples.Count;

        while (from < to)
        {
            var middle = (from + to) / 2;

            if (_samples[middle].Seconds > moment)
            {
                to = middle;
            }
            else
            {
                from = middle + 1;
            }
        }

        return from;
    }

    private void Announce() => _events.Publish(BridgeEventTypes.PowerChanged, Status());

    private double? Rate() => _running?.DeviceRate is { } rate && double.IsFinite(rate) ? Math.Round(rate) : null;

    private double Seconds(long timestamp) => (double)timestamp / _time.TimestampFrequency;

    private static double? Mean(IReadOnlyList<PowerSample> samples, double now, Func<PowerSample, float> pick)
    {
        var sum = 0d;
        var count = 0;

        for (var at = samples.Count - 1; at >= 0 && samples[at].Seconds > now - Moment.TotalSeconds; at--)
        {
            sum += pick(samples[at]);
            count++;
        }

        // A device that hands its readings over in heaps, or measures once a second: the last one counts for a while.
        return count > 0 ? Round(sum / count)
            : samples is [.., var last] && last.Seconds > now - 2 ? Round(pick(last))
            : null;
    }

    private static PowerStatisticsDto Statistics(PowerSample[] samples, double now, Func<PowerSample, float> pick) =>
        samples.Length == 0
            ? new PowerStatisticsDto(null, null, null, null)
            : new PowerStatisticsDto(
                Mean(samples, now, pick), Round(samples.Min(pick)), Round(samples.Average(pick)), Round(samples.Max(pick)));

    private static double Round(double watts) => Math.Round(watts, 1);

    private sealed class Recording(PowerMeasurement owner, int sampleMs) : IDisposable
    {
        public int SampleMs { get; } = sampleMs;

        public List<PowerSample> Samples { get; } = [];

        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._recordings.Remove(this);
            }
        }
    }
}
