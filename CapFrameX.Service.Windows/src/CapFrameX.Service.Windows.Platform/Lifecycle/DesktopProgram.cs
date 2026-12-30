using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>Whoever starts a program with the rights of the user and not with the service's.</summary>
internal interface IDesktopShell
{
    /// <summary>Has the program started, and does not wait for it.</summary>
    /// <param name="program">Its full path.</param>
    /// <param name="arguments">Its command line. Never one from outside.</param>
    /// <exception cref="InvalidOperationException">Nobody took it; nothing was started.</exception>
    void Start(string program, string arguments = "");
}

/// <summary>
/// The desktop program of this installation, whose window the service's icon opens (UI plan 6.2a, "The service").
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Only the one the service belongs to</b>: it lies in the folder above the service's, as that program looks for the service in the folder
/// <c>service</c> beside itself. No setting, no variable and no request names another.</item>
/// <item><b>Started or brought to the front is the same to the service.</b> A second start of the program has the first one come forward and ends.</item>
/// <item><b>It is known by its browser.</b> CapFrameX 1.x has a program of the same name, which knows nothing of this service.</item>
/// </list>
/// </remarks>
/// <param name="serviceFolder">The folder the service runs from.</param>
/// <param name="shell">Who starts it.</param>
[SupportedOSPlatform("windows")]
internal sealed class DesktopProgram(string serviceFolder, IDesktopShell shell)
{
    /// <summary>The program, its own library and the browser: without one of them there is no window.</summary>
    internal static readonly IReadOnlyList<string> Files = ["CapFrameX.exe", "CapFrameX.dll", "libcef.dll"];

    /// <summary>The name of the service's folder, by which the desktop program finds it.</summary>
    internal const string ServiceFolderName = "service";

    private readonly string? _folder = Above(serviceFolder);

    /// <summary>Where it is, or would be; <c>null</c> for a service that belongs to none.</summary>
    /// <param name="serviceFolder">The folder the service runs from.</param>
    public static string? PathFor(string serviceFolder) => Above(serviceFolder) is { } folder ? Path.Combine(folder, Files[0]) : null;

    /// <summary>Whether it is there. Asked anew each time: an update may bring it, or be about to.</summary>
    public PlatformAvailability Availability =>
        _folder is not null && Files.All(file => File.Exists(Path.Combine(_folder, file)))
            ? PlatformAvailability.Available
            : PlatformAvailability.Unavailable("There is no CapFrameX window in this installation.");

    /// <summary>Starts it, which brings the window to the front where there is one.</summary>
    /// <exception cref="InvalidOperationException">It is not there, or nobody could be asked to start it.</exception>
    public void Open()
    {
        if (Availability.Reason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        shell.Start(Path.Combine(_folder!, Files[0]));
    }

    private static string? Above(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        return string.Equals(Path.GetFileName(full), ServiceFolderName, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(full) : null;
    }
}
