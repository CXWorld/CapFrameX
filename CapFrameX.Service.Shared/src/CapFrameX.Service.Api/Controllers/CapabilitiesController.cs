using System.Runtime.InteropServices;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>What the service can do on this machine, and why not where it cannot.</summary>
/// <param name="sources">
/// What modules and hosts report about themselves, listed after the fixed entries below.
/// </param>
[ApiController]
[Route("api/capabilities")]
public sealed class CapabilitiesController(IEnumerable<ICapabilitySource> sources) : ControllerBase
{
    [HttpGet]
    public ActionResult<CapabilitiesResponse> Get()
    {
        var isWindows = OperatingSystem.IsWindows();

        var capabilities = new List<CapabilityDto>
        {
            new("bridge.http", "HTTP API", CapabilityStates.Available, "frontend"),
            new("bridge.events.sse", "Server-sent bridge events", CapabilityStates.Available, "frontend"),
            new(
                "monitoring.pawnio",
                "PawnIO hardware access",
                isWindows ? CapabilityStates.Planned : CapabilityStates.Unavailable,
                "monitoring",
                isWindows
                    ? "PawnIO remains a Windows provider and is not loaded by the platform-neutral API."
                    : "PawnIO is not available on Linux."),
            new(
                "overlay.rtss",
                "RTSS overlay output",
                isWindows ? CapabilityStates.Planned : CapabilityStates.Unavailable,
                "overlay",
                isWindows
                    ? "Overlay integration remains a Windows provider and is not part of the frontend bridge."
                    : "RTSS overlay output is Windows-only."),
        };

        capabilities.AddRange(sources.SelectMany(source => source.GetCapabilities()));

        return Ok(new CapabilitiesResponse(
            GetPlatform(),
            RuntimeInformation.OSDescription,
            RuntimeInformation.ProcessArchitecture.ToString(),
            capabilities));
    }

    private static string GetPlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            return "windows";
        }

        if (OperatingSystem.IsLinux())
        {
            return "linux";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "macos";
        }

        return "unknown";
    }
}
