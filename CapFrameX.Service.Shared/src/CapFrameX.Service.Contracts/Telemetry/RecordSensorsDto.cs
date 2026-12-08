namespace CapFrameX.Service.Contracts.Telemetry;

/// <summary>What one sensor read during a capture.</summary>
/// <param name="Id">The sensor's id as the capture file stores it.</param>
/// <param name="Name">What the sensor is called, for example <c>GPU Core</c>.</param>
/// <param name="Type">What it measures, in lower case: <c>temperature</c>, <c>power</c>, <c>load</c>, ...</param>
/// <param name="Unit">The unit of its values.</param>
/// <param name="Minimum">The lowest reading, or <c>null</c> without a reading.</param>
/// <param name="Average">The mean of the readings.</param>
/// <param name="Maximum">The highest reading.</param>
/// <param name="Samples">How many readings there were.</param>
public sealed record RecordSensorStatisticsDto(
    string Id,
    string Name,
    string Type,
    string Unit,
    double? Minimum,
    double? Average,
    double? Maximum,
    int Samples);

/// <summary>One piece of hardware a capture logged sensors of.</summary>
/// <param name="Id">The hardware's part of the sensor ids, for example <c>/gpu-nvidia/0</c>.</param>
/// <param name="Name">What it is called, from the capture's system information where it has it.</param>
/// <param name="Kind">One of <see cref="SensorHardwareKinds"/>.</param>
/// <param name="Sensors">Its sensors, in the order the capture stores them.</param>
public sealed record RecordSensorDeviceDto(
    string Id,
    string Name,
    string Kind,
    IReadOnlyList<RecordSensorStatisticsDto> Sensors);

/// <summary>The sensor statistics of one recorded capture, over all of its runs.</summary>
/// <param name="RecordId">The record.</param>
/// <param name="RunCount">How many runs the capture has.</param>
/// <param name="Devices">The hardware it logged, in <see cref="SensorHardwareKinds.Order"/>.</param>
public sealed record RecordSensorsResponse(Guid RecordId, int RunCount, IReadOnlyList<RecordSensorDeviceDto> Devices);
