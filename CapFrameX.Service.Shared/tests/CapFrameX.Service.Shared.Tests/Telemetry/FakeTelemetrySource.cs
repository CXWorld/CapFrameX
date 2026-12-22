using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

/// <summary>
/// A telemetry source that counts what it is asked: the hub's promise is about when the hardware
/// is touched, and only a source that records every read can show that it was not.
/// </summary>
internal sealed class FakeTelemetrySource : ITelemetrySource
{
    private readonly TimeProvider _time;

    public FakeTelemetrySource(TimeProvider time, params SensorDescriptor[] sensors)
    {
        _time = time;
        Sensors = sensors;
    }

    public IReadOnlyList<SensorDescriptor> Sensors { get; set; }

    public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

    public PlatformAvailability LowLevelAvailability { get; set; } = PlatformAvailability.Available;

    public string? Description { get; set; } = "Fake source";

    /// <summary>Every read, with the ids it asked for.</summary>
    public List<IReadOnlyCollection<string>> Reads { get; } = [];

    public int Enumerations { get; private set; }

    /// <summary>Ends when the hardware has been found; a real source takes seconds for it the first time.</summary>
    public Task Found { get; set; } = Task.CompletedTask;

    /// <summary>What a sensor reads; by default its read number, so every tick differs.</summary>
    public Func<string, int, double?> Value { get; set; } = (_, read) => read;

    /// <summary>Makes every read throw, for the tests of a failing driver.</summary>
    public Exception? Failure { get; set; }

    public async ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default)
    {
        Enumerations++;
        await Found.WaitAsync(cancellationToken);

        return Sensors;
    }

    /// <summary>Ends when the hardware has answered a read.</summary>
    public Task Answered { get; set; } = Task.CompletedTask;

    public async ValueTask<IReadOnlyList<SensorSample>> ReadAsync(
        IReadOnlyCollection<string> sensorIds,
        CancellationToken cancellationToken = default)
    {
        Reads.Add([.. sensorIds]);

        if (Failure is not null)
        {
            throw Failure;
        }

        var read = Reads.Count;
        await Answered.WaitAsync(cancellationToken);
        var now = _time.GetUtcNow();

        return [.. sensorIds.Select(id => new SensorSample(id, Value(id, read), now))];
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
