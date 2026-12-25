namespace CapFrameX.Service.Core.Platform;

/// <summary>Where nobody can replace CapFrameX but whoever put it there.</summary>
/// <param name="installation">Who that was.</param>
public sealed class NoUpdateInstaller(IInstallation installation) : IUpdateInstaller
{
    /// <inheritdoc />
    public PlatformAvailability Availability { get; } = PlatformAvailability.Unavailable(Reason(installation));

    /// <summary>Who keeps an installation up to date that does not do it by itself.</summary>
    /// <param name="installation">The installation.</param>
    public static string Reason(IInstallation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);

        return installation.Kind switch
        {
            InstallationKind.System => "CapFrameX came with a package of this system, which brings its updates too.",
            InstallationKind.Portable => "This is a portable CapFrameX. Unpack a newer one over it to update it.",
            InstallationKind.User => "CapFrameX was unpacked by hand. Get a newer one the same way to update it.",
            _ => "This CapFrameX was built and not installed.",
        };
    }

    /// <inheritdoc />
    public Stream Create(Version version) => throw new IOException(Availability.Reason);

    /// <inheritdoc />
    public string? Check(Version version, string sha256) => Availability.Reason;

    /// <inheritdoc />
    public Task<string> InstallAsync(Version version, string sha256, bool older) => throw new InvalidOperationException(Availability.Reason);

    /// <inheritdoc />
    public void Clear(Version? only = null)
    {
    }
}
