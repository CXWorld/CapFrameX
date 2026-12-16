namespace CapFrameX.Service.Contracts.App;

/// <summary>
/// The platforms a CapFrameX service exists for, as <c>/api/app/version</c> and
/// <c>/api/capabilities</c> name them.
/// </summary>
/// <remarks>
/// For display and diagnostics. What the frontend offers is decided by the capabilities, never by
/// one of these names (UI plan 6.3).
/// </remarks>
public static class PlatformIds
{
    /// <summary>The Windows service.</summary>
    public const string Windows = "windows";

    /// <summary>The Linux service.</summary>
    public const string Linux = "linux";
}
