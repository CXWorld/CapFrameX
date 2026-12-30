using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Contracts.Power;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>The power measurement device: what there is, whether it measures, and what.</summary>
/// <param name="power">The measurement.</param>
[ApiController]
[Route("api/power")]
public sealed class PowerController(PowerMeasurement power) : ControllerBase
{
    /// <summary>How it stands, and what devices there could be.</summary>
    [HttpGet]
    public ActionResult<PowerStatusDto> Get() => Ok(power.Status());

    /// <summary>What was measured over the last while: points for a chart, and what all readings come to.</summary>
    /// <param name="seconds">How long, ten minutes at most.</param>
    [HttpGet("readings")]
    public ActionResult<PowerReadingsDto> Readings([FromQuery] int seconds = 30) =>
        seconds < 1 || seconds > PowerMeasurement.Kept.TotalSeconds
            ? Problem(title: "The request could not be read.", detail: $"seconds has to be between 1 and {PowerMeasurement.Kept.TotalSeconds:0}.", statusCode: StatusCodes.Status400BadRequest)
            : Ok(power.Readings(seconds));

    /// <summary>Begins to measure, and answers once it does. What measured before is ended.</summary>
    /// <param name="request">Which device, and the serial port it is at.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    [HttpPost("start")]
    public async Task<ActionResult<PowerStatusDto>> Start([FromBody] StartPowerRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await power.StartAsync(request.Meter, request.Port, cancellationToken);
        }
        catch (PowerMeterException exception)
        {
            return Problem(title: "No power is measured.", detail: exception.Message, statusCode: StatusCodes.Status409Conflict);
        }

        return Ok(power.Status());
    }

    /// <summary>Ends the measurement. No error where none runs.</summary>
    [HttpPost("stop")]
    public async Task<ActionResult<PowerStatusDto>> Stop()
    {
        await power.StopAsync();

        return Ok(power.Status());
    }
}
