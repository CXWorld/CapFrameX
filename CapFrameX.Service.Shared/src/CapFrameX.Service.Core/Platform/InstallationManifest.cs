using System.Text.Json;

namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// What a package says about the installation it creates: the file <c>installation.json</c> an
/// installer or a distribution package puts beside the service's binaries.
/// </summary>
/// <remarks>
/// <para>
/// One format for every way of installing on every platform, so the service needs no knowledge of
/// installers: the MSI writes <c>{ "kind": "system", "packaging": "msi" }</c>, a Debian package
/// <c>{ "kind": "system", "packaging": "deb", "resources": "/usr/share/capframex" }</c>, an AppImage
/// or a folder unpacked into the home directory <c>{ "kind": "user", "packaging": "appimage" }</c>.
/// </para>
/// <para>
/// Portable mode is not declared here. It decides where the service writes, which the host has to
/// know before anything else, so it keeps its own marker.
/// </para>
/// </remarks>
/// <param name="Kind">How the package installs: for the machine or for one user.</param>
/// <param name="Packaging">What the package is, in lower case, or <c>null</c>.</param>
/// <param name="Resources">
/// Where the shipped read-only files are, absolute or relative to the program folder; <c>null</c>
/// when they are beside the binaries.
/// </param>
public sealed record InstallationManifest(InstallationKind Kind, string? Packaging = null, string? Resources = null)
{
    /// <summary>The manifest's file name.</summary>
    public const string FileName = "installation.json";

    /// <summary>Reads the manifest beside the binaries.</summary>
    /// <param name="programDirectory">The folder of the service's binaries.</param>
    /// <param name="problem">
    /// Why a manifest that exists was not used, for the host's log; <c>null</c> when there is none
    /// or it was read.
    /// </param>
    /// <returns>The manifest, or <c>null</c> when there is none or it cannot be used.</returns>
    public static InstallationManifest? Read(string programDirectory, out string? problem)
    {
        ArgumentException.ThrowIfNullOrEmpty(programDirectory);

        var path = Path.Combine(programDirectory, FileName);

        try
        {
            if (!File.Exists(path))
            {
                problem = null;
                return null;
            }

            return Parse(File.ReadAllText(path), out problem);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = $"{FileName} could not be read: {exception.Message}";
            return null;
        }
    }

    /// <summary>Reads a manifest's text.</summary>
    /// <param name="json">The content of the file.</param>
    /// <param name="problem">Why it was not used; <c>null</c> when it was.</param>
    /// <returns>The manifest, or <c>null</c> when the text does not describe one.</returns>
    public static InstallationManifest? Parse(string json, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                problem = $"{FileName} is not a JSON object.";
                return null;
            }

            // A manifest is used as a whole or not at all: an installation of a kind this service
            // does not know must not be half-understood as another.
            InstallationKind? kind = Text(root, "kind")?.ToLowerInvariant() switch
            {
                "system" => InstallationKind.System,
                "user" => InstallationKind.User,
                _ => null,
            };

            if (kind is null)
            {
                problem = $"{FileName} names no kind this service knows; \"system\" and \"user\" are the ones it does.";
                return null;
            }

            problem = null;

            return new InstallationManifest(
                kind.Value,
                Text(root, "packaging")?.ToLowerInvariant(),
                Text(root, "resources"));
        }
        catch (JsonException exception)
        {
            problem = $"{FileName} is not valid JSON: {exception.Message}";
            return null;
        }
    }

    private static string? Text(JsonElement root, string property)
    {
        foreach (var member in root.EnumerateObject())
        {
            if (string.Equals(member.Name, property, StringComparison.OrdinalIgnoreCase) &&
                member.Value.ValueKind == JsonValueKind.String &&
                member.Value.GetString() is { } text &&
                !string.IsNullOrWhiteSpace(text))
            {
                return text.Trim();
            }
        }

        return null;
    }
}
