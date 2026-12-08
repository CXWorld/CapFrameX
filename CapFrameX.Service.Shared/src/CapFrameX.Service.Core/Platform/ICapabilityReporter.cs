using CapFrameX.Service.Contracts.Capabilities;

namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Something that knows whether a capability of the service is available on this machine, and why
/// not where it is not.
/// </summary>
/// <remarks>
/// <c>/api/capabilities</c> asks every registered reporter, so a feature brings its own entry with
/// it instead of the endpoint knowing every feature - and a host that cannot offer a feature still
/// reports it, unavailable, with the reason the frontend then shows (UI plan 6.3).
/// </remarks>
public interface ICapabilityReporter
{
    /// <summary>The capabilities this reporter answers for, as they are now.</summary>
    IEnumerable<CapabilityDto> Report();
}
