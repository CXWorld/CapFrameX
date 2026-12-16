namespace CapFrameX.Service.Contracts.App;

/// <summary>Where the service keeps what it writes, for the settings' About page.</summary>
/// <remarks>
/// Opaque strings for the frontend to show, never to parse or join (UI plan 6.3): Windows names its
/// known folders, Linux the XDG base directories, a portable installation the folder beside the
/// binaries. Where captures go is a setting and is reported with the settings.
/// </remarks>
/// <param name="ConfigurationDirectory">Settings and profiles.</param>
/// <param name="DataDirectory">The database and other service-owned data.</param>
/// <param name="LogDirectory">Log files.</param>
/// <param name="IsPortable">Whether everything is kept next to the binaries.</param>
public sealed record AppPathsDto(
    string ConfigurationDirectory,
    string DataDirectory,
    string LogDirectory,
    bool IsPortable)
{
    /// <summary>The folder the service's binaries are installed in.</summary>
    public string? ProgramDirectory { get; init; }

    /// <summary>
    /// How the service came onto the machine: <c>system</c> (an installer or the distribution's
    /// package manager), <c>user</c> (one user's own copy, an AppImage), <c>portable</c>, or
    /// <c>unmanaged</c> where nothing declared it, such as a build output.
    /// </summary>
    public string? Installation { get; init; }

    /// <summary>What installed it - <c>msi</c>, <c>deb</c>, <c>pacman</c>, <c>appimage</c> - where the package said.</summary>
    public string? Packaging { get; init; }
}
