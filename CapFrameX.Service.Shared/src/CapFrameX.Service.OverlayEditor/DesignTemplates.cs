using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.OverlayEditor;

/// <summary>
/// What a new design begins with: one reading, or a template of CapFrameX 1.x's gallery.
/// </summary>
/// <remarks>
/// The templates arrange their tiles in columns. A design made from one is a canvas with every tile where the renderer
/// had it, as in 1.x, and reads by meaning: 1.x binds it to the sensors of the PC, here it fits any.
/// </remarks>
/// <param name="renderer">Measures the templates; <c>null</c> where the host has none.</param>
internal sealed class DesignTemplates(IOverlayPreviewRenderer? renderer)
{
    /// <summary>The design with one tile: there is none without.</summary>
    public const string Empty = "empty";

    private static readonly Lazy<IReadOnlyList<(OverlayTemplateDto Template, Func<OsdDesignDocument> Create)>> Known = new(() =>
    [
        (new OverlayTemplateDto(Empty, "Empty", "Empty", "The frame rate, and room for everything else."), CreateEmpty),
        // A block of classic rows needs a row profile, which only 1.x has.
        .. OsdDesignPresets.All
            .Where(preset => preset.CreateDocument().EnumerateTiles().All(tile => tile.Kind != "classicRows"))
            .Select(preset => (new OverlayTemplateDto(preset.Id, preset.Name, preset.Category, preset.Description), (Func<OsdDesignDocument>)preset.CreateDocument)),
    ]);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, OverlayTemplate> _designs = new(StringComparer.Ordinal);

    /// <summary>The templates, in the order of the gallery.</summary>
    public static IReadOnlyList<OverlayTemplateDto> All => [.. Known.Value.Select(known => known.Template)];

    /// <summary>A template's design; <c>null</c> for a template there is not.</summary>
    /// <param name="id">The template.</param>
    /// <param name="cancellationToken">Cancels the measuring.</param>
    public async Task<OverlayTemplate?> FindAsync(string id, CancellationToken cancellationToken)
    {
        if (Known.Value.FirstOrDefault(known => known.Template.Id == id).Create is not { } create)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (!_designs.TryGetValue(id, out var design))
            {
                var json = await EditingSession.ArrangeAsync(create(), renderer, cancellationToken);

                _designs[id] = design = new OverlayTemplate(json, OverlayDesign.Parse(id, json));
            }

            return design;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static OsdDesignDocument CreateEmpty()
    {
        var document = new OsdDesignDocument { Name = "New overlay", Columns = 1, Width = 400 };

        document.Tiles.Clear();
        document.Tiles.Add(new OsdDesignTile { Label = "FPS", Key = "fpsCurrent", FrameWidth = 160, X = 0, Y = 0 });
        document.EnableCanvas();
        document.CanvasHeight = 240;

        return document;
    }
}
