using System.Text.Json;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// Finds the capture folders of CapFrameX 1.x from its settings in the roaming profile.
/// </summary>
/// <remarks>
/// 1.x's settings are read here and nowhere else, and only to make a suggestion: the folder it
/// writes captures to and the folder it is currently showing. Whether those folders still exist
/// and hold anything is for the shared import to find out.
/// </remarks>
public sealed class CapFrameX1CaptureLocator : ILegacyCaptureLocator
{
    /// <summary>Where CapFrameX 1.x keeps its settings, relative to the roaming profile.</summary>
    public const string SettingsFile = @"CapFrameX\Configuration\AppSettings.json";

    /// <summary>Suggestion for the folder 1.x writes its captures to.</summary>
    public const string RootOrigin = "CapFrameX 1.x captures";

    /// <summary>Suggestion for the folder 1.x is currently showing.</summary>
    public const string ObservedOrigin = "CapFrameX 1.x observed folder";

    /// <summary>The token 1.x writes instead of the documents folder.</summary>
    private const string DocumentsToken = @"MyDocuments\";

    private readonly string _settingsPath;
    private readonly string _documents;

    /// <summary>Creates the locator.</summary>
    /// <param name="settingsPath">Where to look for 1.x's settings; the roaming profile by default.</param>
    /// <param name="documents">The documents folder; the current user's by default.</param>
    public CapFrameX1CaptureLocator(string? settingsPath = null, string? documents = null)
    {
        _settingsPath = settingsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            SettingsFile);
        _documents = documents ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    /// <inheritdoc />
    public IReadOnlyList<LegacyCaptureFolder> Locate()
    {
        var (root, observed) = ReadSettings(_settingsPath);
        var folders = new List<LegacyCaptureFolder>(2);

        if (Resolve(root, _documents) is { } rootFolder)
        {
            folders.Add(new LegacyCaptureFolder(rootFolder, RootOrigin));
        }

        if (Resolve(observed, _documents) is { } observedFolder)
        {
            folders.Add(new LegacyCaptureFolder(observedFolder, ObservedOrigin));
        }

        return folders;
    }

    /// <summary>
    /// Turns what 1.x stored into a path.
    /// </summary>
    /// <remarks>
    /// It writes either an absolute path or one starting with a <c>MyDocuments\</c> token, which is
    /// its own way of staying portable between profiles.
    /// </remarks>
    private static string? Resolve(string? stored, string documents)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return null;
        }

        if (stored.StartsWith(DocumentsToken, StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(documents, stored[DocumentsToken.Length..]);
        }

        return Path.IsPathRooted(stored) ? stored : null;
    }

    private static (string? Root, string? Observed) ReadSettings(string path)
    {
        try
        {
            if (!UserFiles.Exists(path))
            {
                return (null, null);
            }

            using var document = JsonDocument.Parse(UserFiles.ReadText(path));
            var root = document.RootElement;

            return (Text(root, "CaptureRootDirectory"), Text(root, "ObservedDirectory"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // No suggestion is a fine outcome; the user can still name a folder themselves.
            return (null, null);
        }
    }

    private static string? Text(JsonElement root, string property) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
