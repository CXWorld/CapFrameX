using System.Reflection;
using System.Runtime.InteropServices;
using CapFrameX.Service.Monitoring.Telemetry;

namespace CapFrameX.Service.Windows.Telemetry.Tests;

public sealed class PawnIoProbeTests
{
    /// <summary>With another path the service says that the driver could not be started, while it runs and delivers.</summary>
    [Fact]
    public void It_looks_for_the_device_the_installer_waits_for()
    {
        var installers = typeof(DriverInstaller).GetField("PAWNIO_DEVICE_PATH", BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(installers);
        Assert.Equal(installers.GetRawConstantValue(), PawnIoProbe.DevicePath);
    }

    /// <summary>Whether the driver is there and may be opened depends on the PC. That Windows understands the path does not.</summary>
    [Fact]
    public void Windows_understands_the_path()
    {
        const int InvalidName = 123;

        bool available = new PawnIoProbe().IsDeviceAvailable;
        int error = Marshal.GetLastPInvokeError();

        Assert.True(available || error != InvalidName, $"Windows takes '{PawnIoProbe.DevicePath}' for no valid name.");
    }
}
