using System.Reflection;
using System.Runtime.Versioning;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CapFrameX.Service.Api.Controllers;

[ApiController]
[Route("api/app")]
public sealed class AppController : ControllerBase
{
    /// <summary>
    /// Asks the service to stop.
    /// </summary>
    /// <remarks>
    /// The service outlives the frontend on purpose - capture and overlay keep running with the
    /// window closed - so closing the window must not stop it. This is the deliberate "Exit", and
    /// it goes through the generic host's graceful stop so PresentMon, the overlay and the session
    /// token are released in order rather than left behind by a killed process. A window that is
    /// still open hears of it and closes too (<see cref="ServiceExitFile"/>).
    /// </remarks>
    /// <param name="lifetime">The host's lifetime.</param>
    /// <param name="paths">Where the window looks for it.</param>
    [HttpPost("shutdown")]
    public IActionResult Shutdown([FromServices] IHostApplicationLifetime lifetime, [FromServices] IAppPaths paths)
    {
        ServiceExitFile.Leave(paths);

        // Answer first, stop afterwards: a caller that gets no response cannot tell a shutdown
        // from a crash.
        lifetime.StopApplication();

        return Accepted();
    }

    /// <summary>The service's version, and the platform its host says it runs on.</summary>
    /// <param name="platform">The host's description of its platform.</param>
    [HttpGet("version")]
    public ActionResult<AppVersionDto> GetVersion([FromServices] IPlatformInfo platform)
    {
        var assembly = typeof(AppController).Assembly;
        var assemblyName = assembly.GetName();
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? assemblyName.Version?.ToString() ?? "0.0.0";
        var targetFramework = assembly
            .GetCustomAttribute<TargetFrameworkAttribute>()
            ?.FrameworkName ?? "unknown";

        return Ok(new AppVersionDto(
            assemblyName.Name ?? "CapFrameX.Service.Api",
            assemblyName.Version?.ToString() ?? "0.0.0",
            informationalVersion,
            targetFramework,
            platform.Architecture,
            platform.Id));
    }

    /// <summary>Where the service keeps its settings, data and logs, and where it is installed.</summary>
    /// <param name="paths">The folders of this platform or of the portable installation.</param>
    /// <param name="installation">Where the service was installed, and by what.</param>
    [HttpGet("paths")]
    public ActionResult<AppPathsDto> GetPaths([FromServices] IAppPaths paths, [FromServices] IInstallation installation) =>
        Ok(new AppPathsDto(paths.ConfigurationDirectory, paths.DataDirectory, paths.LogDirectory, paths.IsPortable)
        {
            ProgramDirectory = installation.ProgramDirectory,
            Installation = installation.Kind.ToString().ToLowerInvariant(),
            Packaging = installation.Packaging,
        });

    /// <summary>What is switched on or off on this PC and changes what a game measures there.</summary>
    /// <remarks>Reads what it does not know yet, which takes up to two seconds the first time.</remarks>
    /// <param name="system">What is known of this PC.</param>
    [HttpGet("system")]
    public async Task<ActionResult<SystemSwitchesDto>> GetSystem([FromServices] SystemInformation system)
    {
        var (now, complete) = await system.LookAsync();

        return Ok(new SystemSwitchesDto(now.ResizableBar, now.HardwareScheduling, now.GameMode, complete));
    }

    /// <summary>Whether the service starts with the system, and why that cannot be chosen where it cannot.</summary>
    [HttpGet("autostart")]
    public ActionResult<AutostartDto> GetAutostart() => Ok(DescribeAutostart());

    /// <summary>Has the system start the service with the user's login, or no longer.</summary>
    /// <remarks>
    /// Kept by the system and not in the settings, so there is one place that knows it. The request says yes or no and nothing
    /// else: a route that took a program to start would hand administrator rights to it (Windows service plan 4).
    /// </remarks>
    /// <param name="request">Yes or no.</param>
    [HttpPut("autostart")]
    public ActionResult<AutostartDto> SetAutostart([FromBody] AutostartRequest request)
    {
        try
        {
            if (Lifecycle is null)
            {
                throw new InvalidOperationException(NoLifecycle);
            }

            Lifecycle.SetAutostart(request.Enabled);
        }
        catch (InvalidOperationException exception)
        {
            return Problem(
                title: "The start with the system was not changed.",
                detail: exception.Message,
                statusCode: StatusCodes.Status409Conflict);
        }

        return Ok(DescribeAutostart());
    }

    private const string NoLifecycle = "This service cannot be started with the system.";

    private IPlatformLifecycle? Lifecycle => HttpContext.RequestServices.GetService<IPlatformLifecycle>();

    private AutostartDto DescribeAutostart() =>
        Lifecycle is { } lifecycle
            ? new AutostartDto(lifecycle.StartsWithSystem, lifecycle.Autostart.IsAvailable, lifecycle.Autostart.Reason)
            : new AutostartDto(false, false, NoLifecycle);
}
