namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// The installation as a host found it. The rules are the same on every platform; what differs is
/// what a host passes in: its portable marker and the manifest its package left.
/// </summary>
/// <param name="Kind">How the service came onto the machine.</param>
/// <param name="Packaging">What installed it, or <c>null</c>.</param>
/// <param name="ProgramDirectory">The folder of the binaries.</param>
/// <param name="ResourceDirectory">The folder of the shipped read-only files.</param>
public sealed record Installation(
    InstallationKind Kind,
    string? Packaging,
    string ProgramDirectory,
    string ResourceDirectory) : IInstallation
{
    /// <summary>Describes the installation in a program folder.</summary>
    /// <remarks>
    /// A portable installation is portable whatever else lies beside it, and carries its files
    /// with it; otherwise the package's manifest decides; without either nothing manages the
    /// installation.
    /// </remarks>
    /// <param name="programDirectory">The folder of the service's binaries.</param>
    /// <param name="isPortable">Whether the host found its portable marker.</param>
    /// <param name="manifest">The package's manifest, if it left one.</param>
    public static Installation Describe(
        string programDirectory,
        bool isPortable = false,
        InstallationManifest? manifest = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(programDirectory);

        var program = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programDirectory));

        if (isPortable)
        {
            return new Installation(InstallationKind.Portable, null, program, program);
        }

        if (manifest is not null)
        {
            var resources = manifest.Resources is { } named
                ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(program, named)))
                : program;

            return new Installation(manifest.Kind, manifest.Packaging, program, resources);
        }

        return new Installation(InstallationKind.Unmanaged, null, program, program);
    }
}
