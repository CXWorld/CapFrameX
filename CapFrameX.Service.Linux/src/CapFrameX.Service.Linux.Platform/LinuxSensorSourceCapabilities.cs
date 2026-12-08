using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;

namespace CapFrameX.Service.Linux.Platform;

/// <summary>
/// The sensor sources that exist on Windows only. Reported rather than left out, so the sensor
/// view shows them with the reason instead of differing between the platforms in silence.
/// </summary>
public sealed class LinuxSensorSourceCapabilities : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        yield return new CapabilityDto(
            CapabilityIds.Pmd,
            "Power measurement devices",
            CapabilityStates.Unavailable,
            "telemetry",
            "Power measurement devices are supported on Windows only.");

        yield return new CapabilityDto(
            CapabilityIds.Hwinfo,
            "HWiNFO sensors",
            CapabilityStates.Unavailable,
            "telemetry",
            "HWiNFO is a Windows application.");
    }
}
