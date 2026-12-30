using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// What exists on Windows only: HWiNFO, which 1.x reads and this service does not yet - the views say that it is
/// planned instead of leaving it out -, and the overlay output through RTSS. The Linux host reports the same two as
/// unavailable, so both services answer with the same list.
/// </summary>
public sealed class WindowsPlatformCapabilities : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        yield return new CapabilityDto(
            CapabilityIds.Hwinfo,
            "HWiNFO sensors",
            CapabilityStates.Planned,
            "telemetry",
            "Reading HWiNFO's shared memory is not supported by this service yet.");

        yield return new CapabilityDto(
            CapabilityIds.Rtss,
            "RTSS overlay output",
            CapabilityStates.Available,
            "overlay");
    }
}
