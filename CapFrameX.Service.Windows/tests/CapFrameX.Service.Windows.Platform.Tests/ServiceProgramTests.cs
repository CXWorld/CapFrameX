using System.Diagnostics;
using System.Text.Json;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>
/// The service's program as it was built. Its task starts it as administrator with the variables of the user, so what a variable can
/// make of it counts (Windows service plan 2.2).
/// </summary>
/// <remarks>A Debug build keeps the startup hooks, which hot reload comes through. What is shipped is a Release build.</remarks>
public sealed class ServiceProgramTests
{
#if DEBUG
    internal const string Configuration = "Debug";
    private const bool TakesHooks = true;
#else
    internal const string Configuration = "Release";
    private const bool TakesHooks = false;
#endif

    internal static string Program
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);

            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "CapFrameX.Service.Windows.sln")))
            {
                folder = folder.Parent;
            }

            return Path.Combine(folder!.FullName, "src", "CapFrameX.Service.Windows", "bin", Configuration, "net11.0-windows", "CapFrameX.Service.Windows.dll");
        }
    }

    [Fact]
    public void What_is_shipped_has_the_startup_hooks_switched_off()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(Program, ".runtimeconfig.json")));

        var hooks = settings.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties")
            .TryGetProperty("System.StartupHookProvider.IsSupported", out var value) ? value.GetBoolean() : true;

        Assert.Equal(TakesHooks, hooks);
    }

    [Fact]
    public void A_variable_brings_no_code_into_it()
    {
        // With administrator rights the service would start.
        if (new WindowsPrivilegeInfo().IsElevated)
        {
            return;
        }

        // Where hooks are taken, one that is not there ends the program before its first line. Without rights the service says so and ends.
        var start = new ProcessStartInfo("dotnet", [Program, "--background"]) { CreateNoWindow = true, RedirectStandardError = true };
        start.Environment["DOTNET_STARTUP_HOOKS"] = Path.Combine(Path.GetTempPath(), "CfxThereIsNoSuchHook.dll");
        using var service = Process.Start(start)!;
        var said = service.StandardError.ReadToEnd();
        Assert.True(service.WaitForExit(30_000));

        Assert.Equal(TakesHooks, said.Contains("CfxThereIsNoSuchHook", StringComparison.Ordinal));
        Assert.Equal(!TakesHooks, service.ExitCode == ServiceExitCode.NotElevated);
    }
}
