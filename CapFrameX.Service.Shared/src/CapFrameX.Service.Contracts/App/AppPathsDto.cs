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
    bool IsPortable);
