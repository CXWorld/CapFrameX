using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>
/// Reports <c>telemetry</c> and <c>telemetry.lowlevel</c> from what the platform's source says
/// about itself, on either platform.
/// </summary>
/// <param name="source">The platform's sensors.</param>
public sealed class TelemetryCapabilities(ITelemetrySource source) : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        yield return Describe(CapabilityIds.Telemetry, "Sensor telemetry", source.Availability);
        yield return Describe(CapabilityIds.TelemetryLowLevel, "Privileged hardware access", source.LowLevelAvailability);
    }

    private static CapabilityDto Describe(string id, string name, PlatformAvailability availability) =>
        new(
            id,
            name,
            availability.IsAvailable ? CapabilityStates.Available : CapabilityStates.Unavailable,
            "telemetry",
            availability.IsAvailable ? null : availability.Reason);
}
