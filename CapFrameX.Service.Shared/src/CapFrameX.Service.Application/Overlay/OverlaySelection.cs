using System.Text;
using System.Text.Json;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>Which design was active last, and whether it was shown.</summary>
/// <param name="ProfileId">A profile or a shipped design; <c>null</c> without one.</param>
/// <param name="Visible">Whether the user wanted it shown.</param>
public sealed record SelectedOverlay(string? ProfileId, bool Visible = true);

/// <summary>Keeps the active overlay over a restart of the service, in a file of its own.</summary>
/// <remarks>
/// Not a setting: it changes with every hotkey that shows or hides the overlay, and the settings are
/// announced to every client when they change.
/// </remarks>
/// <param name="paths">Where the file lives.</param>
/// <param name="logger">Records a file that cannot be read or written.</param>
public sealed class OverlaySelection(IAppPaths paths, ILogger<OverlaySelection>? logger = null)
{
    /// <summary>The file's name inside the configuration directory.</summary>
    public const string FileName = "OverlaySelection.json";

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly ILogger _logger = logger ?? NullLogger<OverlaySelection>.Instance;

    private string Location => Path.Combine(paths.ConfigurationDirectory, FileName);

    /// <summary>What was active; nothing where the file is missing or damaged.</summary>
    public SelectedOverlay Read()
    {
        try
        {
            if (File.Exists(Location))
            {
                return JsonSerializer.Deserialize<SelectedOverlay>(File.ReadAllText(Location), Format) ?? new SelectedOverlay(null);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(exception, "Overlay: '{File}' could not be read; no design is active.", Location);
        }

        return new SelectedOverlay(null);
    }

    /// <summary>Writes what is active. A failure costs the overlay after the next start, not this one.</summary>
    /// <param name="selected">What is active.</param>
    public void Write(SelectedOverlay selected)
    {
        ArgumentNullException.ThrowIfNull(selected);

        try
        {
            Directory.CreateDirectory(paths.ConfigurationDirectory);

            var temporary = Location + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(selected, Format), new UTF8Encoding(false));
            File.Move(temporary, Location, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Overlay: the active design could not be written to '{File}'.", Location);
        }
    }
}
