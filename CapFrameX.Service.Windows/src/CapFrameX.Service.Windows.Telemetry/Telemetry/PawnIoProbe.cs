using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.Storage.FileSystem;
using PInvoke = Windows.Win32.PInvoke;

namespace CapFrameX.Service.Monitoring.Telemetry;

/// <summary>What can be found out about PawnIO without starting it.</summary>
public interface IPawnIoProbe
{
    /// <summary>Whether the PawnIO device can be opened, that is, whether the driver runs.</summary>
    bool IsDeviceAvailable { get; }

    /// <summary>Whether the driver package the service installs from is beside it.</summary>
    bool IsPackagePresent { get; }

    /// <summary>The version of that driver package, if it is there.</summary>
    string? PackageVersion { get; }
}

/// <summary>
/// Looks at PawnIO from outside: opens its device and reads its package's version.
/// </summary>
/// <remarks>
/// Never through the library's <c>PawnIo</c> class: its static constructor installs and starts the
/// driver, and a capability check must not do that. The driver is started by the first sensor
/// read that needs it, as the on-demand policy has it.
/// </remarks>
public sealed class PawnIoProbe : IPawnIoProbe
{
    // The one DriverInstaller waits for. It keeps it to itself, and its file is a copy of 1.9's.
    internal const string DevicePath = @"\\?\GLOBALROOT\Device\PawnIO";

    private static readonly string PackageDirectory = Path.Combine(AppContext.BaseDirectory, "PawnIo");

    /// <inheritdoc />
    public bool IsDeviceAvailable
    {
        get
        {
            using SafeFileHandle handle = PInvoke.CreateFile(
                DevicePath,
                (uint)FileAccess.ReadWrite,
                FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE,
                null,
                FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL,
                null);

            return !handle.IsInvalid;
        }
    }

    /// <inheritdoc />
    public bool IsPackagePresent =>
        new[] { "PawnIO.inf", "PawnIO.sys", "PawnIO.cat" }.All(name => File.Exists(Path.Combine(PackageDirectory, name)));

    /// <inheritdoc />
    public string? PackageVersion
    {
        get
        {
            var driver = Path.Combine(PackageDirectory, "PawnIO.sys");

            return File.Exists(driver) ? FileVersionInfo.GetVersionInfo(driver).FileVersion : null;
        }
    }
}
