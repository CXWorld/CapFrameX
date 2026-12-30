namespace CapFrameX.Service.Contracts.Power;

/// <summary>What a power measurement is at.</summary>
public static class PowerStates
{
    /// <summary>Nobody measures.</summary>
    public const string Off = "off";

    /// <summary>The device is being looked for.</summary>
    public const string Starting = "starting";

    /// <summary>It measures.</summary>
    public const string Measuring = "measuring";

    /// <summary>It did not start, or stopped by itself.</summary>
    public const string Failed = "failed";
}

/// <summary>A kind of power measurement device this service can speak to.</summary>
/// <param name="Id">Its key.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Available">Whether this installation can speak to one.</param>
/// <param name="Reason">Why not.</param>
/// <param name="NeedsPort">Whether the user has to say which serial port it is at.</param>
/// <param name="Ports">The serial ports there are now.</param>
/// <param name="SampleMs">How long a reading may stand for.</param>
/// <param name="DefaultSampleMs">Which of them it is while nobody has chosen.</param>
public sealed record PowerMeterDto(
    string Id, string Name, bool Available, string? Reason, bool NeedsPort, IReadOnlyList<string> Ports, IReadOnlyList<int> SampleMs, int DefaultSampleMs);

/// <summary>The power measurement, as it stands.</summary>
/// <param name="State">One of <see cref="PowerStates"/>.</param>
/// <param name="Problem">Why it failed.</param>
/// <param name="Meter">Which device measures, or did.</param>
/// <param name="Port">The serial port it is at.</param>
/// <param name="SampleMs">How long one reading stands for.</param>
/// <param name="DeviceRate">How many readings the device itself sends in a second, where that is known.</param>
/// <param name="Lost">How many of them were lost on the way, where that is known.</param>
/// <param name="Meters">The devices there could be.</param>
public sealed record PowerStatusDto(
    string State, string? Problem, string? Meter, string? Port, int? SampleMs, double? DeviceRate, int? Lost, IReadOnlyList<PowerMeterDto> Meters);

/// <summary>Begins to measure.</summary>
/// <param name="Meter">Which device.</param>
/// <param name="Port">The serial port it is at, for one that needs to be told.</param>
public sealed record StartPowerRequest(string Meter, string? Port = null);

/// <summary>What was measured over a while.</summary>
/// <param name="Now">The mean of the last half second; <c>null</c> without a reading in it.</param>
/// <param name="Minimum">The lowest reading.</param>
/// <param name="Average">Their mean.</param>
/// <param name="Maximum">The highest.</param>
public sealed record PowerStatisticsDto(double? Now, double? Minimum, double? Average, double? Maximum);

/// <summary>One of the lines a device measures, as it is now.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Volts">Its voltage, where the device says it.</param>
/// <param name="Amperes">Its current, likewise.</param>
/// <param name="Watts">Its power.</param>
public sealed record PowerRailDto(string Name, double? Volts, double? Amperes, double Watts);

/// <summary>The readings of the last while, for a chart, and what they come to.</summary>
/// <param name="State">One of <see cref="PowerStates"/>.</param>
/// <param name="Times">When each point was, in milliseconds since the Unix epoch.</param>
/// <param name="Gpu">Watts into the graphics card: the mean of what a point stands for.</param>
/// <param name="Cpu">Watts into the processor.</param>
/// <param name="System">Watts into the whole PC.</param>
/// <param name="GpuStatistics">What all readings of the while come to, not the points.</param>
/// <param name="CpuStatistics">The same for the processor.</param>
/// <param name="SystemStatistics">The same for the whole PC.</param>
/// <param name="Rails">Every line of the device, as it is now.</param>
/// <param name="DeviceRate">How many readings the device itself sends in a second, where that is known.</param>
/// <param name="Lost">How many of them were lost on the way, where that is known.</param>
public sealed record PowerReadingsDto(
    string State,
    IReadOnlyList<long> Times,
    IReadOnlyList<double> Gpu,
    IReadOnlyList<double> Cpu,
    IReadOnlyList<double> System,
    PowerStatisticsDto GpuStatistics,
    PowerStatisticsDto CpuStatistics,
    PowerStatisticsDto SystemStatistics,
    IReadOnlyList<PowerRailDto> Rails,
    double? DeviceRate,
    int? Lost);

/// <summary>What the user has set about power measurement devices.</summary>
/// <param name="Meter">The device used last.</param>
/// <param name="Port">The serial port it was at.</param>
/// <param name="SampleMs">How long one reading stands for; <c>null</c> for what fits the device.</param>
/// <param name="LogWithCaptures">Whether a capture takes in what is measured meanwhile.</param>
/// <param name="Automatic">Whether the measurement begins with the service.</param>
public sealed record PowerSettingsDto(string? Meter, string? Port, int? SampleMs, bool LogWithCaptures, bool Automatic);

/// <summary>Changes to what the user has set about power measurement devices; a field left out is left alone.</summary>
/// <param name="Meter">The device to use; whether there is such a one is asked when it is started.</param>
/// <param name="Port">The serial port it is at, likewise.</param>
/// <param name="SampleMs">How long one reading stands for; 0 for what fits the device.</param>
/// <param name="LogWithCaptures">Whether a capture takes in what is measured meanwhile.</param>
/// <param name="Automatic">Whether the measurement begins with the service.</param>
public sealed record PowerSettingsPatch(string? Meter = null, string? Port = null, int? SampleMs = null, bool? LogWithCaptures = null, bool? Automatic = null);
