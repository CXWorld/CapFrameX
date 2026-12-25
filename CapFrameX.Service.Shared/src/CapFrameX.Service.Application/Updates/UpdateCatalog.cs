using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CapFrameX.Service.Contracts.Updates;

namespace CapFrameX.Service.Application.Updates;

/// <summary>A release the server lists, as far as it can be used.</summary>
/// <param name="Version">Its version, four numbers.</param>
/// <param name="Beta">Whether it is a beta.</param>
/// <param name="ReleasedAt">When it came out.</param>
/// <param name="Summary">What it is about.</param>
/// <param name="Highlights">What is new.</param>
/// <param name="Package">Its setup, on the server the list is from.</param>
/// <param name="Sha256">The setup's checksum, in small letters.</param>
/// <param name="Size">The setup's size in bytes.</param>
internal sealed record UpdateRelease(
    Version Version, bool Beta, DateTimeOffset? ReleasedAt, string? Summary, IReadOnlyList<string> Highlights, Uri Package, string Sha256, long Size)
{
    /// <summary>As the API reports it.</summary>
    /// <param name="installed">The version that runs.</param>
    public UpdateReleaseDto Describe(Version installed) =>
        new(Version.ToString(4), Beta, ReleasedAt, Summary, Highlights, Size, Version < installed);
}

/// <summary>
/// The list of releases of CapFrameX' update server, which 1.9 reads too (its catalog of schema 2).
/// </summary>
/// <remarks>
/// What is unusable in it is left out and named, and the rest counts: an entry of a later kind must not keep anybody from the others. 1.x is in it
/// as well and is not for this service: 1.x does not read the database, so the way back to it is its own setup.
/// </remarks>
internal static partial class UpdateCatalog
{
    /// <summary>The first version this service would put in its own place.</summary>
    public static readonly Version First = new(2, 0, 0, 0);

    /// <summary>More than any setup is large.</summary>
    public const long LargestPackage = 2L << 30;

    private const int Schema = 2;
    private const int LongestText = 4000;
    private const int MostHighlights = 100;

    [GeneratedRegex("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Checksum();

    /// <summary>Reads it.</summary>
    /// <param name="json">What the server sent.</param>
    /// <param name="address">Where from: packages come from the same server or not at all.</param>
    /// <param name="leftOut">Hears what was left out, and why.</param>
    /// <returns>The releases, the newest first.</returns>
    /// <exception cref="InvalidDataException">It is no such list.</exception>
    public static IReadOnlyList<UpdateRelease> Read(ReadOnlyMemory<byte> json, Uri address, Action<string> leftOut)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || Number(root, "schemaVersion") != Schema || !root.TryGetProperty("releases", out var releases)
                || releases.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("The update server sent a list this version cannot read.");
            }

            var found = new List<UpdateRelease>();

            foreach (var entry in releases.EnumerateArray())
            {
                if (ReadOne(entry, address, out var problem) is not { } release)
                {
                    // Nothing is said about 1.x, which is no error: its packages are of another kind.
                    if (problem is not null)
                    {
                        leftOut(problem);
                    }
                }
                else if (found.All(other => other.Version != release.Version))
                {
                    found.Add(release);
                }
            }

            return [.. found.OrderByDescending(release => release.Version)];
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The update server sent a list this version cannot read.", exception);
        }
    }

    private static UpdateRelease? ReadOne(JsonElement entry, Uri address, out string? problem)
    {
        problem = null;

        if (entry.ValueKind != JsonValueKind.Object || Text(entry, "version") is not { } said || !Version.TryParse(said, out var version)
            || version.Revision < 0 || version.ToString(4) != said)
        {
            problem = "An entry without a version of four numbers.";

            return null;
        }

        if (version < First)
        {
            return null;
        }


        var package = entry.TryGetProperty("package", out var it) && it.ValueKind == JsonValueKind.Object ? it : default;
        Uri? setup = null;

        problem = (Text(entry, "channel"), package.ValueKind) switch
        {
            (not ("release" or "beta"), _) => "it is neither a release nor a beta",
            (_, not JsonValueKind.Object) => "it has no package",
            _ when !Uri.TryCreate(address, Text(package, "url"), out setup) || !IsOf(address, setup) => "its package is not on the update server",
            _ when !Path.GetExtension(setup.LocalPath).Equals(".exe", StringComparison.OrdinalIgnoreCase) => "its package is no setup",
            _ when !Checksum().IsMatch(Text(package, "sha256") ?? string.Empty) => "it has no checksum",
            _ when Number(package, "size") is not (> 0 and <= LargestPackage) => "it does not say how large it is",
            _ => null,
        };

        if (problem is not null)
        {
            problem = $"{said}: {problem}.";

            return null;
        }

        return new UpdateRelease(
            version,
            Text(entry, "channel") == "beta",
            DateTimeOffset.TryParse(Text(entry, "releaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null,
            Cut(Text(entry, "summary")),
            entry.TryGetProperty("highlights", out var lines) && lines.ValueKind == JsonValueKind.Array
                ? [.. lines.EnumerateArray().Where(line => line.ValueKind == JsonValueKind.String).Select(line => Cut(line.GetString())).OfType<string>().Take(MostHighlights)]
                : [],
            setup!,
            Text(package, "sha256")!.ToLowerInvariant(),
            Number(package, "size")!.Value);
    }

    /// <summary>Whether an address is on the server another one is on.</summary>
    public static bool IsOf(Uri server, Uri? address) =>
        address is not null && address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0
        && address.Scheme == server.Scheme && address.IdnHost.Equals(server.IdnHost, StringComparison.OrdinalIgnoreCase) && address.Port == server.Port;

    private static string? Cut(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim() is { Length: > LongestText } long_ ? long_[..LongestText] : text.Trim();

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;
}
