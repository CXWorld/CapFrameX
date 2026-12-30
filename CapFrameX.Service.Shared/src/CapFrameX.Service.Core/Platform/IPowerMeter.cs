namespace CapFrameX.Service.Core.Platform;

/// <summary>One reading of a power measurement device: what flowed into the parts of the PC, in watts.</summary>
/// <param name="Seconds">The middle of the time it stands for, on the clock of the frames (<see cref="TimeProvider.GetTimestamp"/>).</param>
/// <param name="Gpu">Into the graphics card, over its cables and the slot.</param>
/// <param name="Cpu">Into the processor, over the EPS cables.</param>
/// <param name="System">Into the whole PC, as far as the device sees it.</param>
public readonly record struct PowerSample(double Seconds, float Gpu, float Cpu, float System);

/// <summary>One of the lines a device measures, as it is now.</summary>
/// <param name="Name">What it is called: <c>EPS 1</c>, <c>PCIe 2</c>, <c>ATX 12 V</c>.</param>
/// <param name="Volts">Its voltage; <c>null</c> where the device does not say.</param>
/// <param name="Amperes">Its current, likewise.</param>
/// <param name="Watts">Its power.</param>
public sealed record PowerRail(string Name, double? Volts, double? Amperes, double Watts);

/// <summary>How a device is to measure.</summary>
/// <param name="Port">The serial port it is at, for one that needs to be told. One of <see cref="IPowerMeter.GetPorts"/>.</param>
/// <param name="SampleMilliseconds">How long one reading stands for. One of <see cref="IPowerMeter.SampleMilliseconds"/>.</param>
public sealed record PowerMeterOptions(string? Port, int SampleMilliseconds);

/// <summary>A device does not measure. The message says why, for a user.</summary>
/// <param name="message">Why.</param>
/// <param name="inner">What went wrong.</param>
public sealed class PowerMeterException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A measurement that runs; it ends when this is disposed.</summary>
public interface IPowerMeasurement : IAsyncDisposable
{
    /// <summary>Every line the device measures, as it is now; empty while there is no reading.</summary>
    IReadOnlyList<PowerRail> Rails { get; }

    /// <summary>How many readings the device itself sends in a second; <c>null</c> where that is not known.</summary>
    double? DeviceRate { get; }

    /// <summary>How many of its readings were lost on the way; <c>null</c> where that is not known.</summary>
    int? Lost { get; }
}

/// <summary>Platform port for one kind of power measurement device (PMD).</summary>
public interface IPowerMeter
{
    /// <summary>Its key in the settings and requests: <c>powenetics</c>, <c>benchlab</c>.</summary>
    string Id { get; }

    /// <summary>What it is called.</summary>
    string Name { get; }

    /// <summary>Whether this installation can speak to such a device; not whether one is connected.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>Whether the user has to say which serial port it is at.</summary>
    bool NeedsPort { get; }

    /// <summary>How long a reading may stand for, from the shortest.</summary>
    IReadOnlyList<int> SampleMilliseconds { get; }

    /// <summary>Which of them it is while nobody has chosen.</summary>
    int DefaultSampleMilliseconds { get; }

    /// <summary>The serial ports there are now; empty for a device that is found by itself.</summary>
    IReadOnlyList<string> GetPorts();

    /// <summary>Begins to measure.</summary>
    /// <param name="options">How.</param>
    /// <param name="take">Hears every reading, in their order, on a thread of the device's.</param>
    /// <param name="ended">Hears why the device stopped by itself, for a user.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <exception cref="PowerMeterException">It does not.</exception>
    Task<IPowerMeasurement> StartAsync(PowerMeterOptions options, Action<PowerSample> take, Action<string> ended, CancellationToken cancellationToken = default);
}
