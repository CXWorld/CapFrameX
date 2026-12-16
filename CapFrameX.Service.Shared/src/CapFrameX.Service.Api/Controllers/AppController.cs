using System.Reflection;
using System.Runtime.Versioning;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Mvc;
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
    /// token are released in order rather than left behind by a killed process.
    /// </remarks>
    /// <param name="lifetime">The host's lifetime.</param>
    [HttpPost("shutdown")]
    public IActionResult Shutdown([FromServices] IHostApplicationLifetime lifetime)
    {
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
}
