using System.Runtime.Versioning;
using CapFrameX.Service.Windows.Platform.Lifecycle;

namespace CapFrameX.Service.Windows.Platform.Files;

/// <summary>
/// Whether a folder with a program of somebody else's can only be changed by an administrator: what the service, which is one, may start.
/// </summary>
[SupportedOSPlatform("windows")]
public static class AdministratorsFolder
{
    /// <summary>Who else can change something in a folder, or put another one in its place: the question the service has for its own.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The first finding, phrased as "x can change y"; <c>null</c> where only administrators can.</returns>
    public static string? WhoElseCanChange(string folder) =>
        ProgramFolder.Locate(folder) is { } real ? ProgramFolder.WhoElseCanChange(real) : $"'{folder}' is on no fixed drive of this PC";
}
