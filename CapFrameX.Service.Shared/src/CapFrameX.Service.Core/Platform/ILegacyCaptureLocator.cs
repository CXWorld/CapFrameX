namespace CapFrameX.Service.Core.Platform;

/// <summary>A folder in which an earlier CapFrameX kept captures.</summary>
/// <param name="Path">The folder, as an absolute path.</param>
/// <param name="Origin">Where the hint came from, in words the import dialog shows.</param>
public sealed record LegacyCaptureFolder(string Path, string Origin);

/// <summary>
/// Platform port for finding the captures of an earlier CapFrameX on this machine, so the first
/// import can offer them.
/// </summary>
/// <remarks>
/// Where an earlier version kept its settings and captures is knowledge about that version on one
/// platform: CapFrameX 1.x is a Windows application with its settings in the roaming profile. A
/// host registers a locator for each earlier generation that existed on its platform, or none;
/// the shared import counts what the folders hold and decides what to offer.
/// </remarks>
public interface ILegacyCaptureLocator
{
    /// <summary>
    /// The folders an earlier version used, whether or not they still exist or hold anything.
    /// Never throws: settings that cannot be read are no hint.
    /// </summary>
    IReadOnlyList<LegacyCaptureFolder> Locate();
}
