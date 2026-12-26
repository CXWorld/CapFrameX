namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for replacing CapFrameX by another version of itself: where its package waits, whose it is, and who runs it.
/// </summary>
/// <remarks>
/// The list of releases and the packages come from a server, and what runs a package may be an administrator. So nothing the server says is
/// enough: <see cref="Check"/> asks the package itself who made it and which version it is, right before it runs too. One package waits at most.
/// </remarks>
public interface IUpdateInstaller
{
    /// <summary>Whether CapFrameX updates itself here, and why not: the reason says who does.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>
    /// Begins a package, in a place where nobody else can change it. What waited there before goes.
    /// </summary>
    /// <param name="version">The version it is to be.</param>
    /// <returns>To be written and closed.</returns>
    /// <exception cref="IOException">There is no such place; the message says why.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    Stream Create(Version version);

    /// <summary>Whether a package that was written is a genuine CapFrameX of that version.</summary>
    /// <param name="version">The version it was announced as.</param>
    /// <param name="sha256">Its checksum as it was announced.</param>
    /// <returns><c>null</c> where it is; else why it must not run, for a user, or that there is none.</returns>
    string? Check(Version version, string sha256);

    /// <summary>
    /// Runs a package, which ends this service, replaces it and opens CapFrameX again.
    /// </summary>
    /// <param name="version">Its version.</param>
    /// <param name="sha256">Its checksum.</param>
    /// <param name="older">Whether it is older than what runs. Then the system asks the user before: no program can answer that for them.</param>
    /// <returns>
    /// Ends with what is wrong once it is clear that nothing is replaced. While all goes well this service is ended before.
    /// </returns>
    /// <exception cref="InvalidOperationException">It was not started; the message says why.</exception>
    Task<string> InstallAsync(Version version, string sha256, bool older);

    /// <summary>Removes what waits. No error where nothing does.</summary>
    /// <param name="only">Only the package of this version and what its setup left; everything when left out.</param>
    /// <exception cref="IOException">Something could not be removed.</exception>
    void Clear(Version? only = null);
}
