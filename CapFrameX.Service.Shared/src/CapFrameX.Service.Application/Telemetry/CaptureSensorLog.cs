using System.Globalization;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>
/// The sensor values of a capture: the sensors the user logs, read by the <see cref="SensorHub"/>
/// from the start of a capture to its stop.
/// </summary>
/// <remarks>
/// <para>
/// A capture is one more consumer of the hub, like the sensor view: it holds a lease on every
/// logged sensor (<see cref="DemandKeys.Sensor"/>), so they are read at the user's polling interval
/// whether or not a view is open, and stop being read with the capture unless something else needs
/// them. Nothing is read twice for it: a sensor the view shows and the capture logs is read once.
/// </para>
/// <para>
/// It keeps the reads itself. The hub's history ends ten minutes back and is timed on the wall
/// clock; a capture may run for hours, and its frames are timed on
/// <see cref="TimeProvider.GetTimestamp"/>, which is what each read is stamped with here. So the
/// values sit on the frames' time line to the precision of one read, however the wall clock is set
/// meanwhile.
/// </para>
/// <para>
/// The hub, and with it the platform's source, is created with the first
/// <see cref="PrepareAsync"/> or <see cref="StartAsync"/> and not with this log: a service that
/// never captures never opens its hardware for it.
/// </para>
/// </remarks>
public sealed class CaptureSensorLog : ICaptureSensorLog, IAsyncDisposable
{
    private readonly Func<SensorHub> _hub;
    private readonly DemandRegistry _demand;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private Recording? _recording;
    private bool _disposed;

    /// <summary>Creates the log.</summary>
    /// <param name="hub">Gets the hub; asked at the first use.</param>
    /// <param name="demand">Where the leases on the logged sensors are held.</param>
    /// <param name="time">The clock the reads are stamped with: the one the frames are timed on.</param>
    /// <param name="logger">Records what a capture logged.</param>
    public CaptureSensorLog(
        Func<SensorHub> hub,
        DemandRegistry demand,
        TimeProvider? time = null,
        ILogger<CaptureSensorLog>? logger = null)
    {
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _demand = demand ?? throw new ArgumentNullException(nameof(demand));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>
    /// Whether a capture is being logged: its sensors are held and were read for the first time.
    /// </summary>
    public bool IsRecording => Volatile.Read(ref _recording) is { Started: true };

    /// <inheritdoc />
    public async ValueTask PrepareAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        // The catalogue: on Windows the hardware detection behind it takes seconds the first time.
        await _hub().GetLoggedSensorsAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask StartAsync(CancellationToken cancellationToken = default)
    {
        SensorHub hub;
        Recording started;

        await _gate.WaitAsync(cancellationToken);

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // A start without a stop: the capture before this one never asked for its values.
            Interlocked.Exchange(ref _recording, null)?.End();

            hub = _hub();

            var sensors = await hub.GetLoggedSensorsAsync(cancellationToken);
            var recording = new Recording(sensors, _time.TimestampFrequency);

            if (sensors.Count == 0)
            {
                recording.Problem = hub.ReadProblem ?? "No sensor is selected for logging.";
            }
            else
            {
                try
                {
                    recording.Listener = hub.AddReadListener(recording.Take);

                    foreach (var sensor in sensors)
                    {
                        recording.Demand.Add(_demand.Acquire(DemandKeys.Sensor(sensor.Id)));
                    }
                }
                catch
                {
                    // The registry is gone with the service; what was taken so far is given back.
                    recording.End();

                    throw;
                }
            }

            Volatile.Write(ref _recording, recording);
            started = recording;
        }
        finally
        {
            _gate.Release();
        }

        // Once at once: the hub's timer comes one interval from now, and what is worked out from the
        // difference of two reads - a load, a power from an energy counter - has its first value
        // with the second read.
        await hub.ReadNowAsync();
        started.Started = true;
    }

    /// <inheritdoc />
    public async ValueTask<CaptureSensorLogResult> StopAsync(
        CaptureSensorWindow? window,
        CancellationToken cancellationToken = default)
    {
        Recording? recording;

        await _gate.WaitAsync(cancellationToken);

        try
        {
            recording = Interlocked.Exchange(ref _recording, null);
        }
        finally
        {
            _gate.Release();
        }

        if (recording is null)
        {
            return CaptureSensorLogResult.None;
        }

        recording.End();

        if (window is not { } run)
        {
            return CaptureSensorLogResult.None;
        }

        if (recording.Problem is { } problem)
        {
            return new CaptureSensorLogResult(null, problem);
        }

        var ticks = recording.Ticks();
        var data = CaptureSensorData.Build(recording.Sensors, ticks, run);

        if (data is null)
        {
            _logger.LogWarning(
                "The capture has no sensor values: {Reads} read(s) of {Sensors} logged sensor(s), none with a value inside the run.",
                ticks.Count,
                recording.Sensors.Count);

            return new CaptureSensorLogResult(null, "No sensor gave a value during the capture.");
        }

        var times = data.MeasureTime.Values;

        _logger.LogInformation(
            "Capture sensors: {Logged} of {Selected} sensors, {Reads} reads over {Duration} s.",
            data.Count - 2,
            recording.Sensors.Count,
            times.Count,
            run.DurationSeconds.ToString("0.0", CultureInfo.InvariantCulture));

        return new CaptureSensorLogResult(data, Late(times));
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();

        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Interlocked.Exchange(ref _recording, null)?.End();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Says so when the values begin well into the run: the hardware was still being found when the
    /// capture started. A run that simply is read seldom - a polling interval of seconds - is not late.
    /// </summary>
    private static string? Late(LinkedList<double> times)
    {
        if (times.Count < 2 || times.First is not { } first || times.Last is not { } last)
        {
            return null;
        }

        var spacing = (last.Value - first.Value) / (times.Count - 1);

        return first.Value > 1 + spacing
            ? $"Sensor values begin {first.Value.ToString("0.0", CultureInfo.InvariantCulture)} s into the capture."
            : null;
    }

    /// <summary>What one capture logs.</summary>
    private sealed class Recording
    {
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
        private readonly List<CaptureSensorData.Tick> _ticks = [];
        private readonly double _frequency;
        private bool _ended;

        public Recording(IReadOnlyList<SensorDescriptor> sensors, long timestampFrequency)
        {
            Sensors = sensors;
            _frequency = timestampFrequency;

            for (var index = 0; index < sensors.Count; index++)
            {
                _index.TryAdd(sensors[index].Id, index);
            }
        }

        public IReadOnlyList<SensorDescriptor> Sensors { get; }

        public string? Problem { get; set; }

        /// <summary>Whether the start is through, first read included.</summary>
        public volatile bool Started;

        public IDisposable? Listener { get; set; }

        public List<IDisposable> Demand { get; } = [];

        /// <summary>Keeps one read of the hub: the values of the logged sensors among everything it read.</summary>
        public void Take(SensorReadings readings)
        {
            var values = new double[Sensors.Count];
            Array.Fill(values, double.NaN);

            foreach (var sample in readings.Samples)
            {
                if (_index.TryGetValue(sample.SensorId, out var index) && sample.Value is { } value && double.IsFinite(value))
                {
                    values[index] = value;
                }
            }

            lock (_ticks)
            {
                if (!_ended)
                {
                    _ticks.Add(new CaptureSensorData.Tick(readings.Timestamp / _frequency, values));
                }
            }
        }

        public IReadOnlyList<CaptureSensorData.Tick> Ticks()
        {
            lock (_ticks)
            {
                return [.. _ticks];
            }
        }

        /// <summary>Stops listening and lets go of the sensors.</summary>
        public void End()
        {
            lock (_ticks)
            {
                _ended = true;
            }

            Listener?.Dispose();

            foreach (var lease in Demand)
            {
                lease.Dispose();
            }
        }
    }
}
