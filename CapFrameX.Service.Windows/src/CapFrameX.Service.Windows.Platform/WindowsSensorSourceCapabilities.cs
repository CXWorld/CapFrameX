using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// The sensor sources beside the hardware sensors on Windows: power measurement devices and
/// HWiNFO. Both exist in CapFrameX 1.x and not yet in this service, which the sensor view says
/// instead of leaving them out.
/// </summary>
public sealed class WindowsSensorSourceCapabilities : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        yield return new CapabilityDto(
            CapabilityIds.Pmd,
            "Power measurement devices",
            CapabilityStates.Planned,
            "telemetry",
            "Power measurement devices are not supported by this service yet.");

        yield return new CapabilityDto(
            CapabilityIds.Hwinfo,
            "HWiNFO sensors",
            CapabilityStates.Planned,
            "telemetry",
            "Reading HWiNFO's shared memory is not supported by this service yet.");
    }
}
