using CapFrameX.Service.Contracts.Capabilities;

namespace CapFrameX.Service.Core.Capabilities;

/// <summary>
/// Something that can say what the service can do on this machine.
/// </summary>
/// <remarks>
/// <c>/api/capabilities</c> asks every registered one, so a module or a host reports its own
/// capabilities - with the reason where one is not available - instead of a central list guessing
/// them by platform. Asked on every request: an answer must be cheap and must not open hardware.
/// </remarks>
public interface ICapabilitySource
{
    /// <summary>The capabilities this source knows about.</summary>
    IEnumerable<CapabilityDto> GetCapabilities();
}
