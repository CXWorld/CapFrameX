using System.Runtime.Versioning;
using System.Security.Principal;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Lifecycle;
using Microsoft.Win32.SafeHandles;

namespace CapFrameX.Service.Windows.Platform.Files;

/// <summary>
/// The user's files with the user's rights: the service, which is an administrator, gives its own up for as long as it touches one.
/// </summary>
/// <remarks>
/// <para>
/// Windows then judges every step itself, at the moment it happens. A link somebody puts in the way leads where the user could have gone
/// himself, and a capture folder behind a link the user made goes on working. Looking for links first would have closed less and cost
/// more: they can be put there after the look, and the database that names a capture is a file of the user's too.
/// </para>
/// <para>
/// The exception is a portable copy in a folder that only administrators can change, which is the only place where one may start with Windows
/// (<see cref="ProgramFolder"/>). The user could not write its settings there, and can put no link there either.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsUserFileAccess : IUserFileAccess
{
    private static readonly HashSet<string> Devices = new(
        [
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            .. "0123456789\u00b9\u00b2\u00b3".SelectMany(number => new[] { $"COM{number}", $"LPT{number}" }),
        ],
        StringComparer.OrdinalIgnoreCase);

    private readonly SafeAccessTokenHandle _user;
    private readonly string? _ownFolder;
    private readonly IReadOnlyList<(string Folder, string Reason)> _forbidden;
    private readonly IReadOnlyList<string> _allowed;

    /// <summary>For this service and this PC.</summary>
    /// <param name="paths">Where the service keeps its files.</param>
    /// <exception cref="InvalidOperationException">The rights could not be given up. The service must not go on without.</exception>
    public static WindowsUserFileAccess Create(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var profiles = Path.GetDirectoryName(profile) ?? string.Empty;
        SafeAccessTokenHandle user;

        try
        {
            user = UserToken.Create();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The user's own rights could not be told from the administrator's: {exception.Message}", exception);
        }

        return new WindowsUserFileAccess(
            user,
            paths.IsPortable && ProgramFolder.WhoElseCanPutALink(paths.DataDirectory) is null ? paths.DataDirectory : null,
            [profile, Path.Combine(profiles, "Public")],
            [
                .. new[]
                {
                    (Environment.GetFolderPath(Environment.SpecialFolder.Windows), "belongs to Windows"),
                    (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "is where programs are installed"),
                    (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "is where programs are installed"),
                    (profiles, "belongs to another user"),
                }.Where(place => place.Item1.Length > 0),
            ]);
    }

    /// <summary>The same with rights and places of a test's own.</summary>
    /// <param name="user">The user's rights.</param>
    /// <param name="ownFolder">The folder the service uses with its own rights, if any.</param>
    /// <param name="allowed">The user's own places, wherever they are.</param>
    /// <param name="forbidden">Where no data folder may be, and why.</param>
    internal WindowsUserFileAccess(
        SafeAccessTokenHandle user, string? ownFolder, IReadOnlyList<string> allowed, IReadOnlyList<(string Folder, string Reason)> forbidden)
    {
        _user = user;
        _ownFolder = ownFolder is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(ownFolder));
        _allowed = allowed;
        _forbidden = forbidden;
    }

    /// <inheritdoc />
    public T Use<T>(string path, Func<T> work) => IsOwn(path) ? work() : WindowsIdentity.RunImpersonated(_user, work);

    /// <inheritdoc />
    public Task<T> UseAsync<T>(string path, Func<Task<T>> work) => IsOwn(path) ? work() : WindowsIdentity.RunImpersonatedAsync(_user, work);

    /// <inheritdoc />
    public string Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal)
            || text.StartsWith(@"\??\", StringComparison.Ordinal) || text.StartsWith("//?/", StringComparison.Ordinal)
            || text.StartsWith("//./", StringComparison.Ordinal))
        {
            throw new RefusedPathException($"'{text}' names a device and no folder or file.");
        }

        if (!Path.IsPathFullyQualified(text))
        {
            throw new RefusedPathException($"'{text}' is not an absolute path.");
        }

        if (text.Any(letter => char.IsControl(letter) || "<>\"|?*".Contains(letter)) || text.IndexOf(':', 2) >= 0)
        {
            // A colon after the drive's: a second content of a file, which no list of the folder shows.
            throw new RefusedPathException($"'{string.Concat(text.Where(letter => !char.IsControl(letter)))}' has a character that no folder or file can have in its name.");
        }

        // Takes the ".." out, and dots and spaces from the end, as Windows would later. From here on it says what it means.
        var full = Path.GetFullPath(text);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var parts = full[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);

        if (full.StartsWith(@"\\.\", StringComparison.Ordinal) || parts.Any(IsDevice))
        {
            throw new RefusedPathException($"'{text}' names a device and no folder or file.");
        }

        if (parts.Any(part => part[^1] is '.' or ' '))
        {
            throw new RefusedPathException($"'{text}' has a name that ends with a dot or a space, which Windows may leave out.");
        }

        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var share = full[2..].Split('\\');

            // \\pc\pipe\x is a pipe: whoever made it hears who opens it. A semicolon before the PC names the driver that asks it, and the
            // PC comes one further.
            if (share.Length < 2 || share[0].Length == 0 || share[1].Length == 0 || share[0].Contains(';', StringComparison.Ordinal) || share[1].Equals("pipe", StringComparison.OrdinalIgnoreCase) || share[1].Equals("mailslot", StringComparison.OrdinalIgnoreCase))
            {
                throw new RefusedPathException($"'{text}' names no folder or file of another PC.");
            }
        }

        return full;
    }

    /// <inheritdoc />
    /// <remarks>
    /// With the user's rights hardly anything could be done there anyway. It is said here because "access denied" does not tell why, and
    /// because some folders below Windows' own are open to everybody.
    /// </remarks>
    public string? WhyNoDataFolder(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        // A portable copy keeps its captures beside itself, wherever that is.
        if (IsOwn(folder))
        {
            return null;
        }

        // Where it is by its name, and where the links on the way lead.
        return Why(folder) ?? Why(Use(folder, () => RealPath.OfWhatThereIs(folder)));
    }

    private string? Why(string folder)
    {
        if (_allowed.Any(own => IsWithin(folder, own) || IsWithin(folder, RealPath.Of(own))))
        {
            return null;
        }

        foreach (var (place, reason) in _forbidden)
        {
            if (IsWithin(folder, place) || IsWithin(folder, RealPath.Of(place)))
            {
                return $"{reason} ('{place}')";
            }
        }

        return null;
    }

    private bool IsOwn(string path) => _ownFolder is not null && Path.IsPathFullyQualified(path) && IsWithin(Path.GetFullPath(path), _ownFolder);

    private static bool IsWithin(string path, string? folder) =>
        !string.IsNullOrEmpty(folder)
        && path.StartsWith(Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase)
        && (path.Length == Path.TrimEndingDirectorySeparator(folder).Length || path[Path.TrimEndingDirectorySeparator(folder).Length] == '\\');

    // With any extension, and with spaces before it, in every folder: so older versions of Windows have it.
    private static bool IsDevice(string part)
    {
        var dot = part.IndexOf('.', StringComparison.Ordinal);

        return Devices.Contains((dot < 0 ? part : part[..dot]).TrimEnd(' '));
    }
}
