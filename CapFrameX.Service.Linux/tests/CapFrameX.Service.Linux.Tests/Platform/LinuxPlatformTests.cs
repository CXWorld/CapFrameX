using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Platform;

namespace CapFrameX.Service.Linux.Tests.Platform;

/// <summary>
/// What the Linux host tells the shared core about its platform. The shared core asks no operating
/// system itself, so what is said here is all it knows.
/// </summary>
public sealed class LinuxPlatformTests
{
    [Fact]
    public void The_platform_is_linux_and_its_programs_carry_no_extension()
    {
        IPlatformInfo platform = new LinuxPlatformInfo();

        Assert.Equal(PlatformIds.Linux, platform.Id);
        Assert.Equal(string.Empty, platform.ExecutableExtension);
        Assert.False(string.IsNullOrWhiteSpace(platform.Description));
        Assert.False(string.IsNullOrWhiteSpace(platform.Architecture));
    }

    [Fact]
    public void Paths_that_differ_in_case_are_two_files()
    {
        IAppPaths paths = new XdgAppPaths(_ => null, homeDirectory: "/home/tester");

        Assert.False(paths.PathComparer.Equals("/home/tester/Captures/A.json", "/home/tester/captures/a.json"));
    }

    [Fact]
    public void What_exists_on_windows_only_is_listed_as_unavailable_with_a_reason()
    {
        var capabilities = new LinuxPlatformCapabilities().GetCapabilities().ToList();

        // The Windows host lists the same three, so both services answer with the same ids.
        Assert.Equal([CapabilityIds.Pmd, CapabilityIds.Hwinfo, CapabilityIds.Rtss], capabilities.Select(capability => capability.Id));
        Assert.All(capabilities, capability =>
        {
            Assert.Equal(CapabilityStates.Unavailable, capability.State);
            Assert.False(string.IsNullOrWhiteSpace(capability.Reason));
        });
    }
}
