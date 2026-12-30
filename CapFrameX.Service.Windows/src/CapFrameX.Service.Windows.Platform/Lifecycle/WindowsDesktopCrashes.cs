using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>
/// What Windows' event log says about the ends of this installation's desktop program.
/// </summary>
/// <remarks>
/// The browser in it writes no reports of its own (there is no <c>crash_reporter.cfg</c>), so Windows sees every end with an error, and that of a page's process too: they
/// are the same program. The window goes on after one of those and loads the page again.
/// </remarks>
/// <param name="serviceFolder">The folder the service runs from.</param>
/// <param name="paths">Where the service's log is.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsDesktopCrashes(string serviceFolder, IAppPaths paths) : IDesktopCrashes
{
    /// <summary>As much as the server takes.</summary>
    private const int MostLog = 200_000;

    private static readonly Version First = new(2, 0);

    private readonly string? _program = DesktopProgram.PathFor(serviceFolder);

    /// <inheritdoc />
    public DesktopCrash? After(DateTimeOffset moment) =>
        _program is not null && WindowsCrash.FindNative(_program, moment, First) is { } crash
            ? new DesktopCrash(crash.At, crash.Version, crash.Error, ServiceLogFile.Tail(paths, MostLog))
            : null;
}
