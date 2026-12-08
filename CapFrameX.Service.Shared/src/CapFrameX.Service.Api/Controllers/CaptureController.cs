using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// The capture: its state, the presenting processes and the target, start and stop, the run history
/// and the capture settings.
/// </summary>
/// <remarks>
/// <para>
/// Everything here goes through the same <see cref="CaptureOrchestrator"/> the hotkey uses, so a
/// capture started from the view and one started by F11 are the same capture. The low-frequency
/// news - a state change, a run added to the history - also goes out on the event stream as
/// <c>capture.statusChanged</c> and <c>capture.historyChanged</c>.
/// </para>
/// <para>
/// Reading the process list keeps the frame source running for <see cref="CaptureProcessList.ViewLease"/>:
/// a view that shows it reads it, and a view that closes stops reading. Commands that cannot be
/// carried out - no frame source on this machine, nothing to capture, a capture already running -
/// answer 409 with the reason, as the architecture plan asks of a capability that is not available.
/// A host that has no capture at all answers 409 on every route.
/// </para>
/// </remarks>
[ApiController]
[Route("api/capture")]
public sealed class CaptureController : ControllerBase
{
    /// <summary>Where the capture stands.</summary>
    /// <remarks>
    /// The one route that answers on a host without the capture as well: it describes rather than
    /// acts, and "not available, and why" is a description.
    /// </remarks>
    [HttpGet("state")]
    public ActionResult<CaptureStatusDto> GetState() =>
        Ok(Orchestrator?.Status ?? new CaptureStatusDto(
            CaptureStates.Idle,
            Available: false,
            UnavailableReason: NoCaptureReason,
            Source: null,
            Target: null,
            CaptureTimeSeconds: 0,
            ElapsedSeconds: null,
            DelayRemainingSeconds: null,
            Run: null,
            Runs: 0,
            AsOf: DateTimeOffset.UtcNow,
            Message: null));

    /// <summary>The earlier name of <see cref="GetState"/>.</summary>
    [HttpGet("status")]
    public ActionResult<CaptureStatusDto> GetStatus() => GetState();

    /// <summary>The presenting processes, the target and the ignore list.</summary>
    /// <remarks>Keeps the frame source running for half a minute from now.</remarks>
    [HttpGet("processes")]
    public ActionResult<CaptureProcessesDto> GetProcesses() =>
        WithCapture(_ =>
        {
            var processes = Processes;
            processes.Touch();

            return Ok(processes.Current);
        });

    /// <summary>Pins a listed process as the target.</summary>
    /// <param name="request">The process.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPut("target")]
    public async Task<ActionResult<CaptureProcessesDto>> PinTarget(
        [FromBody] CaptureTargetRequest request,
        CancellationToken cancellationToken)
    {
        if (Orchestrator is not { } capture)
        {
            return NoCapture();
        }

        if (!capture.Status.Available)
        {
            return Unavailable(capture.Status);
        }

        if (request is null || !await Processes.PinAsync(request.ProcessId, cancellationToken))
        {
            return Problem(
                title: "That process is not presenting.",
                detail: $"Process {request?.ProcessId} is not in the process list.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return Ok(Processes.Current);
    }

    /// <summary>Lets the automatic selection choose the target again.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpDelete("target")]
    public async Task<ActionResult<CaptureProcessesDto>> UnpinTarget(CancellationToken cancellationToken)
    {
        if (Orchestrator is null)
        {
            return NoCapture();
        }

        await Processes.UnpinAsync(cancellationToken);

        return Ok(Processes.Current);
    }

    /// <summary>Puts a process on the ignore list.</summary>
    /// <param name="request">The executable name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("ignore")]
    public async Task<ActionResult<CaptureProcessesDto>> Ignore(
        [FromBody] CaptureIgnoreRequest request,
        CancellationToken cancellationToken)
    {
        if (Orchestrator is null)
        {
            return NoCapture();
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Name))
        {
            return Problem(title: "No process named.", detail: "Name the executable to ignore.", statusCode: StatusCodes.Status400BadRequest);
        }

        await Processes.IgnoreAsync(request.Name, cancellationToken);

        return Ok(Processes.Current);
    }

    /// <summary>Takes a process off the ignore list.</summary>
    /// <param name="name">The executable name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpDelete("ignore/{name}")]
    public async Task<ActionResult<CaptureProcessesDto>> Unignore(string name, CancellationToken cancellationToken)
    {
        if (Orchestrator is null)
        {
            return NoCapture();
        }

        await Processes.UnignoreAsync(name, cancellationToken);

        return Ok(Processes.Current);
    }

    /// <summary>Starts a capture of the target, after the start delay if one is set.</summary>
    [HttpPost("start")]
    public async Task<ActionResult<CaptureStatusDto>> Start()
    {
        if (Orchestrator is not { } capture)
        {
            return NoCapture();
        }

        var result = await capture.StartAsync();

        return result.Accepted
            ? Accepted(result.Status)
            : Problem(title: "The capture did not start.", detail: result.Problem, statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>Stops the running capture, or cancels one that waits out its delay.</summary>
    [HttpPost("stop")]
    public async Task<ActionResult<CaptureStatusDto>> Stop()
    {
        if (Orchestrator is not { } capture)
        {
            return NoCapture();
        }

        var result = await capture.StopAsync();

        return result.Accepted
            ? Accepted(result.Status)
            : Problem(title: "There is nothing to stop.", detail: result.Problem, statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>The run history.</summary>
    [HttpGet("history")]
    public ActionResult<CaptureHistoryDto> GetHistory() =>
        WithCapture(_ => Ok(History.Snapshot()));

    /// <summary>Empties the run history.</summary>
    [HttpDelete("history")]
    public ActionResult<CaptureHistoryDto> ResetHistory() =>
        WithCapture(_ =>
        {
            History.Reset();

            return Ok(History.Snapshot());
        });

    /// <summary>The capture log, oldest first.</summary>
    [HttpGet("log")]
    public ActionResult<IReadOnlyList<CaptureLogEntryDto>> GetLog() =>
        WithCapture(capture => Ok(capture.Log));

    /// <summary>The capture settings.</summary>
    [HttpGet("settings")]
    public ActionResult<CaptureSettingsDto> GetSettings() =>
        WithCapture(_ => Ok(Settings.Current));

    /// <summary>Changes the capture settings; a field left out is left alone.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    [HttpPatch("settings")]
    public async Task<ActionResult<CaptureSettingsDto>> PatchSettings(
        [FromBody] CaptureSettingsPatch patch,
        CancellationToken cancellationToken)
    {
        if (Orchestrator is null)
        {
            return NoCapture();
        }

        if (patch is null)
        {
            return Problem(title: "The request could not be read.", detail: "Name the settings to change.", statusCode: StatusCodes.Status400BadRequest);
        }

        var (errors, settings) = await Settings.ApplyAsync(patch, cancellationToken);

        return errors.Count == 0
            ? Ok(settings)
            : Problem(title: "The settings were not changed.", detail: string.Join(" ", errors), statusCode: StatusCodes.Status400BadRequest);
    }

    private CaptureOrchestrator? Orchestrator => HttpContext.RequestServices.GetService<CaptureOrchestrator>();

    private CaptureProcessList Processes => HttpContext.RequestServices.GetRequiredService<CaptureProcessList>();

    private RunHistory History => HttpContext.RequestServices.GetRequiredService<RunHistory>();

    private ICaptureSettings Settings => HttpContext.RequestServices.GetRequiredService<ICaptureSettings>();

    private ActionResult WithCapture(Func<CaptureOrchestrator, ActionResult> action) =>
        Orchestrator is { } capture ? action(capture) : NoCapture();

    private const string NoCaptureReason = "This host does not include the capture.";

    private ObjectResult NoCapture() =>
        Problem(
            title: "Capture is not available.",
            detail: NoCaptureReason,
            statusCode: StatusCodes.Status409Conflict);

    private ObjectResult Unavailable(CaptureStatusDto status) =>
        Problem(
            title: "Capture is not available.",
            detail: status.UnavailableReason ?? "This service cannot capture.",
            statusCode: StatusCodes.Status409Conflict);
}
