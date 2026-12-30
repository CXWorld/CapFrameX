namespace CapFrameX.Service.Contracts.Power;

/// <summary>One power over the time of a capture.</summary>
/// <param name="Key">What it is of: <c>gpu</c>, <c>cpu</c>, <c>system</c>.</param>
/// <param name="Measured">Whether a power measurement device says it; else it is what the sensor of the part itself says.</param>
/// <param name="Times">Seconds from the start of the capture.</param>
/// <param name="Watts">The mean of what each point stands for.</param>
public sealed record PowerCurveDto(string Key, bool Measured, IReadOnlyList<double> Times, IReadOnlyList<double> Watts);

/// <summary>The power over the time of a capture: what a device measured, and beside it what the sensors said.</summary>
/// <param name="RecordId">The record.</param>
/// <param name="Curves">The curves there are; none for a capture without a power measurement device.</param>
public sealed record RecordPowerResponse(Guid RecordId, IReadOnlyList<PowerCurveDto> Curves);
