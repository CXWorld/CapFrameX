using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The platform a test host says it runs on. Made up on purpose: the API has to report what its
/// host told it, on whichever machine the tests run.
/// </summary>
/// <param name="executableExtension">The extension the platform's programs carry.</param>
public sealed class TestPlatform(string executableExtension = ".exe") : IPlatformInfo
{
    /// <summary>The platform name the test hosts report.</summary>
    public const string PlatformId = "testos";

    /// <inheritdoc />
    public string Id => PlatformId;

    /// <inheritdoc />
    public string Description => "Test OS 1.0";

    /// <inheritdoc />
    public string Architecture => "Test64";

    /// <inheritdoc />
    public string ExecutableExtension { get; } = executableExtension;
}

/// <summary>
/// Where the made-up platform says an earlier version kept captures; a test names the folders.
/// </summary>
public sealed class ScriptedCaptureLocator : ILegacyCaptureLocator
{
    /// <summary>The folders the next question is answered with.</summary>
    public List<LegacyCaptureFolder> Folders { get; } = [];

    /// <inheritdoc />
    public IReadOnlyList<LegacyCaptureFolder> Locate() => [.. Folders];
}

/// <summary>Registers what every composition root registers about its platform.</summary>
public static class TestPlatformExtensions
{
    /// <summary>
    /// Registers a platform and an installation, as both hosts do before they map the API.
    /// </summary>
    /// <param name="services">The test host's services.</param>
    /// <param name="locators">Where the made-up platform says earlier versions kept captures.</param>
    public static IServiceCollection AddTestPlatform(this IServiceCollection services, params ILegacyCaptureLocator[] locators)
    {
        services.AddSingleton<IPlatformInfo>(new TestPlatform());
        services.AddSingleton<IInstallation>(Installation.Describe(AppContext.BaseDirectory));
        services.AddSingleton(UserFiles.Access);

        foreach (var locator in locators)
        {
            services.AddSingleton(locator);
        }

        return services;
    }
}
