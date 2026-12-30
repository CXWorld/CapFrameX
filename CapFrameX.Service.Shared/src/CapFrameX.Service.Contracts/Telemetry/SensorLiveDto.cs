namespace CapFrameX.Service.Contracts.Telemetry;

/// <summary>Asks for live sensor values.</summary>
/// <param name="SensorIds">The sensors to read; <c>null</c> or empty reads every sensor of the catalogue.</param>
/// <param name="WindowSeconds">The window the statistics of each snapshot cover, in seconds.</param>
public sealed record SensorLeaseRequest(IReadOnlyList<string>? SensorIds = null, int? WindowSeconds = null);

/// <summary>A held request for live sensor values.</summary>
/// <remarks>
/// The sensors are read while at least one lease is held and not at all otherwise. A lease that is
/// not renewed in time ends by itself, so a window that closed without saying so stops the reading
/// too.
/// </remarks>
/// <param name="Id">What to renew or release it by.</param>
/// <param name="ExpiresInMs">How long it lasts without being renewed.</param>
/// <param name="WindowSeconds">The window its statistics cover.</param>
/// <param name="SensorCount">How many sensors it keeps being read.</param>
public sealed record SensorLeaseDto(string Id, int ExpiresInMs, int WindowSeconds, int SensorCount);

/// <summary>One sensor's value in a snapshot.</summary>
/// <param name="Id">The sensor.</param>
/// <param name="Value">
/// The mean of what it read over the last two seconds - for a state such as a power limit what it
/// read last - or <c>null</c> where it gave nothing this time.
/// </param>
public sealed record SensorValueDto(string Id, double? Value);

/// <summary>What one sensor read over a window.</summary>
/// <param name="Id">The sensor.</param>
/// <param name="Minimum">The lowest reading, or <c>null</c> without a reading.</param>
/// <param name="Average">The mean of the readings.</param>
/// <param name="Maximum">The highest reading.</param>
public sealed record SensorStatisticsDto(string Id, double? Minimum, double? Average, double? Maximum);

/// <summary>The statistics of every leased sensor over one window.</summary>
/// <param name="Seconds">The window, in seconds back from the snapshot.</param>
/// <param name="Statistics">One entry per sensor.</param>
public sealed record SensorWindowDto(int Seconds, IReadOnlyList<SensorStatisticsDto> Statistics);

/// <summary>
/// The payload of <c>sensors.snapshot</c>, once a second: what the leased sensors read, and their
/// statistics over each window a lease asked for, which take in every reading.
/// </summary>
/// <param name="Timestamp">When the values were read.</param>
/// <param name="IntervalMs">How often the sensors are being read; not how often a snapshot comes.</param>
/// <param name="Values">The value of every leased sensor.</param>
/// <param name="Windows">One block of statistics per window a lease asked for.</param>
public sealed record SensorSnapshotDto(
    DateTimeOffset Timestamp,
    int IntervalMs,
    IReadOnlyList<SensorValueDto> Values,
    IReadOnlyList<SensorWindowDto> Windows);

/// <summary>One sensor's readings in a history.</summary>
/// <param name="Id">The sensor.</param>
/// <param name="Values">One value per entry of <see cref="SensorHistoryDto.Times"/>; <c>null</c> where it gave none.</param>
public sealed record SensorSeriesDto(string Id, IReadOnlyList<double?> Values);

/// <summary>
/// What the sensors read since they were first needed, up to a window back: one entry a second with
/// the values a snapshot had then.
/// </summary>
/// <param name="Times">When each entry was read, in milliseconds since the Unix epoch.</param>
/// <param name="Series">One series per sensor asked for.</param>
public sealed record SensorHistoryDto(IReadOnlyList<long> Times, IReadOnlyList<SensorSeriesDto> Series);
