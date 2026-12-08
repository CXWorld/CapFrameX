using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Controllers;

[ApiController]
[Route("api/capture")]
public sealed class CaptureController : ControllerBase
{
    [HttpGet("status")]
    public ActionResult<CaptureStatusDto> GetStatus()
    {
        var capture = HttpContext.RequestServices.GetService<CaptureOrchestrator>();

        return Ok(capture?.Status ?? new CaptureStatusDto(
            CaptureStates.Idle, false, "Capture is not part of this host.", null, null, 0, null, null, null, 0, DateTimeOffset.UtcNow, null));
    }
}
