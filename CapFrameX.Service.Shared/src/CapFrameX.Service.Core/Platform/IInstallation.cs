namespace CapFrameX.Service.Core.Platform;

/// <summary>How the running service came onto the machine.</summary>
public enum InstallationKind
{
    /// <summary>
    /// Nothing declared it: a build output, an unpacked folder. No installer and no package
    /// manager knows about it.
    /// </summary>
    Unmanaged = 0,

    /// <summary>
    /// Installed for the whole machine, by an installer or by the distribution's package manager,
    /// which then also owns updates and removal.
    /// </summary>
    System,

    /// <summary>
    /// Installed for one user without administrator rights: an AppImage, a folder below the home
    /// directory.
    /// </summary>
    User,

    /// <summary>Portable: everything the service writes stays beside its binaries.</summary>
    Portable,
}

/// <summary>
/// Platform port for the installation the service runs from: where its files are and who put them
/// there.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IAppPaths"/> says where the service writes; this says where it was installed. The two
/// differ per platform and per way of installing: beside the binaries on Windows and in an
/// AppImage, split over <c>/usr/lib</c> and <c>/usr/share</c> in a Linux package. Shared code
/// therefore never looks for a shipped file beside its own assembly.
/// </para>
/// <para>
/// The installation is not guessed from the folder it is in. The package says what it is, in the
/// manifest it puts beside the binaries (<see cref="InstallationManifest"/>); without one the
/// installation is <see cref="InstallationKind.Unmanaged"/>.
/// </para>
/// </remarks>
public interface IInstallation
{
    /// <summary>How the service came onto the machine.</summary>
    InstallationKind Kind { get; }

    /// <summary>
    /// What installed it, in lower case - <c>msi</c>, <c>deb</c>, <c>pacman</c>, <c>appimage</c> -
    /// or <c>null</c> where nothing said. Tells a user where updates come from.
    /// </summary>
    string? Packaging { get; }

    /// <summary>The folder of the service's binaries.</summary>
    string ProgramDirectory { get; }

    /// <summary>
    /// The folder of the read-only files that ship with the service, such as the capture's sounds.
    /// The program folder unless the package keeps them elsewhere.
    /// </summary>
    string ResourceDirectory { get; }
}
