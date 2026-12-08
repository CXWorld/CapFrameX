using System.Runtime.InteropServices;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

[ApiController]
[Route("api/capabilities")]
public sealed class CapabilitiesController(IEnumerable<ICapabilityReporter> reporters) : ControllerBase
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

        // What the host registered brings its own entries: the capture reports whether its frame
        // source can run here, and why not.
        capabilities.AddRange(reporters.SelectMany(reporter => reporter.Report()));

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
