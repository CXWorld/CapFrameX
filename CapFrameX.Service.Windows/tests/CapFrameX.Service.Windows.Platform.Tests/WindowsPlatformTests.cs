using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform;

namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>
/// What the Windows host tells the shared core about its platform. The shared core asks no
/// operating system itself, so what is said here is all it knows.
/// </summary>
public sealed class WindowsPlatformTests
{
    [Fact]
    public void The_platform_is_windows_and_its_programs_end_in_exe()
    {
        IPlatformInfo platform = new WindowsPlatformInfo();

        Assert.Equal(PlatformIds.Windows, platform.Id);
        Assert.Equal(".exe", platform.ExecutableExtension);
        Assert.False(string.IsNullOrWhiteSpace(platform.Description));
        Assert.False(string.IsNullOrWhiteSpace(platform.Architecture));
    }

    [Fact]
    public void Paths_that_differ_in_case_only_are_one_file()
    {
        // The port's default says case counts. Windows hands the same capture back under another
        // casing depending on who asked; with the default the index would drop and re-read it.
        IAppPaths paths = new WindowsAppPaths(_ => @"C:\Users\Tester");

        Assert.True(paths.PathComparer.Equals(@"C:\Captures\A.json", @"c:\captures\a.json"));
    }

    [Fact]
    public void What_exists_on_windows_only_is_listed_as_planned_with_a_reason()
    {
        var capabilities = new WindowsPlatformCapabilities().GetCapabilities().ToList();

        // The Linux host lists the same three, so both services answer with the same ids.
        Assert.Equal([CapabilityIds.Pmd, CapabilityIds.Hwinfo, CapabilityIds.Rtss], capabilities.Select(capability => capability.Id));
        Assert.All(capabilities, capability =>
        {
            Assert.Equal(CapabilityStates.Planned, capability.State);
            Assert.False(string.IsNullOrWhiteSpace(capability.Reason));
        });
    }
}
