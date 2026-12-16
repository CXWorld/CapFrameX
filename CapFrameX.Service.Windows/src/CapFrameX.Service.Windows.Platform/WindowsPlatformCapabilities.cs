using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// What exists on Windows only and is not part of this service yet: power measurement devices,
/// HWiNFO and the RTSS overlay output. All three exist in CapFrameX 1.x; the views say that they
/// are planned instead of leaving them out. The Linux host reports the same three as unavailable,
/// so both services answer with the same list.
/// </summary>
public sealed class WindowsPlatformCapabilities : ICapabilitySource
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

        yield return new CapabilityDto(
            CapabilityIds.Rtss,
            "RTSS overlay output",
            CapabilityStates.Planned,
            "overlay",
            "The overlay, and with it the output through RTSS, is not part of this service yet.");
    }
}
