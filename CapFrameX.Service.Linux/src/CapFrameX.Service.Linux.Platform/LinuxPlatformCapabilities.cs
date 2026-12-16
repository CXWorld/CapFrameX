using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;

namespace CapFrameX.Service.Linux.Platform;

/// <summary>
/// What exists on Windows only: power measurement devices, HWiNFO and the RTSS overlay output.
/// Reported rather than left out, so the views show them with the reason instead of differing
/// between the platforms in silence, and both services answer with the same list.
/// </summary>
public sealed class LinuxPlatformCapabilities : ICapabilitySource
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

        yield return new CapabilityDto(
            CapabilityIds.Rtss,
            "RTSS overlay output",
            CapabilityStates.Unavailable,
            "overlay",
            "RTSS is a Windows application.");
    }
}
