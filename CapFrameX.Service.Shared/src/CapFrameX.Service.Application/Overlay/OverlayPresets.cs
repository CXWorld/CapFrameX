using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// The shipped overlay designs: the folder <c>overlay-templates</c> beside the service.
/// </summary>
/// <remarks>
/// Read when they are asked for. A file that is no design is left out. The designs are those of
/// <c>CapFrameX.Service.Shared/overlay-designs</c>, a few of CapFrameX 1.x's, and on Linux those of
/// <c>CapFrameX.Service.Linux/overlay-designs</c>.
/// </remarks>
/// <param name="directory">The folder.</param>
/// <param name="logger">Records files that cannot be read.</param>
public sealed class OverlayPresets(string directory, ILogger<OverlayPresets>? logger = null)
{
    /// <summary>The folder's name below the installation's resources.</summary>
    public const string FolderName = "overlay-templates";

    /// <summary>The largest file that is looked at.</summary>
    private const long MaximumFileSize = 8 * 1024 * 1024;

    private readonly ILogger _logger = logger ?? NullLogger<OverlayPresets>.Instance;
    private readonly Lazy<IReadOnlyDictionary<string, OverlayPresetDto>> _presets = new(() => List(directory));

    /// <summary>The designs, by name.</summary>
    public IReadOnlyList<OverlayPresetDto> All =>
        [.. _presets.Value.Values.OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Reads a design.</summary>
    /// <param name="id">Its identity; names a file of the folder, never a path.</param>
    /// <returns>The design, or <c>null</c> when there is none of that id.</returns>
    /// <exception cref="OverlaySceneException">The file is damaged.</exception>
    public OverlayDesign? Find(string id)
    {
        if (!_presets.Value.TryGetValue(id, out var preset))
        {
            return null;
        }

        try
        {
            return OverlayDesign.Parse(preset.Id, File.ReadAllText(Path.Combine(directory, preset.Id + ".json")));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Overlay: the design {Design} cannot be read.", preset.Id);

            throw new OverlaySceneException($"The design {preset.Name} cannot be read: {exception.Message}", exception);
        }
    }

    /// <summary>The file of a design as it is, for a copy of it.</summary>
    /// <param name="id">Its identity.</param>
    /// <returns>The text, or <c>null</c> when there is none of that id.</returns>
    internal string? Read(string id) =>
        _presets.Value.TryGetValue(id, out var preset) ? File.ReadAllText(Path.Combine(directory, preset.Id + ".json")) : null;

    private static Dictionary<string, OverlayPresetDto> List(string directory)
    {
        var presets = new Dictionary<string, OverlayPresetDto>(StringComparer.Ordinal);

        if (!Directory.Exists(directory))
        {
            return presets;
        }

        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.json"))
        {
            if (file.Length > MaximumFileSize)
            {
                continue;
            }

            try
            {
                var design = OverlayDesign.Parse(Path.GetFileNameWithoutExtension(file.Name), File.ReadAllText(file.FullName));
                presets[design.Id] = new OverlayPresetDto(design.Id, design.Name);
            }
            catch (Exception exception) when (exception is OverlaySceneException or IOException or UnauthorizedAccessException)
            {
                // Not a design.
            }
        }

        return presets;
    }
}
