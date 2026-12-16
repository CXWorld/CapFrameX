using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>What the service can do on this machine, and why not where it cannot.</summary>
/// <remarks>
/// Everything beyond the bridge itself is reported by the module or the host that owns it
/// (<see cref="ICapabilitySource"/>): a feature that exists on one platform only is said so by the
/// hosts, with the reason, rather than by a list here that would have to know the platforms.
/// </remarks>
/// <param name="sources">What modules and hosts report about themselves.</param>
/// <param name="platform">The host's description of its platform.</param>
[ApiController]
[Route("api/capabilities")]
public sealed class CapabilitiesController(IEnumerable<ICapabilitySource> sources, IPlatformInfo platform) : ControllerBase
{
    /// <summary>The capabilities, the two of the bridge first.</summary>
    [HttpGet]
    public ActionResult<CapabilitiesResponse> Get()
    {
        var capabilities = new List<CapabilityDto>
        {
            new("bridge.http", "HTTP API", CapabilityStates.Available, "frontend"),
            new("bridge.events.sse", "Server-sent bridge events", CapabilityStates.Available, "frontend"),
        };

        capabilities.AddRange(sources.SelectMany(source => source.GetCapabilities()));

        return Ok(new CapabilitiesResponse(
            platform.Id,
            platform.Description,
            platform.Architecture,
            capabilities));
    }
}
