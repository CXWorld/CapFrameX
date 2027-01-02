#nullable enable

using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;

// The name 1.9's tile document asks for the renderer by, to learn where a flowing design's tiles lie.
namespace CapFrameX.OSD.Interop;

/// <summary>A tile's place in a picture.</summary>
internal struct OsdPreviewTileRect
{
    public double X;
    public double Y;
    public double Width;
    public double Height;
}

/// <summary>Where the panel lies, and its scale.</summary>
internal struct OsdPreviewLayout
{
    public double X;
    public double Y;
    public double Scale;
}

/// <summary>This service's renderer in the place of 1.9's. Without one, the designer's own estimate lays a design out.</summary>
internal sealed class OsdPreview : IDisposable
{
    [ThreadStatic]
    private static IOverlayPreviewRenderer? _renderer;

    private string _design = string.Empty;

    /// <summary>Has what runs measure with a renderer. The document is worked on by one thread from beginning to end.</summary>
    public static T With<T>(IOverlayPreviewRenderer? renderer, Func<T> run)
    {
        _renderer = renderer;

        try
        {
            return run();
        }
        finally
        {
            _renderer = null;
        }
    }

    public bool CreateBitmap(int width, int height) => _renderer is { Availability.IsAvailable: true };

    public bool LoadTemplateJson(string json)
    {
        _design = OverlayDesign.Parse("document", json).TemplateJson;

        return true;
    }

    public int GetLayout(out OsdPreviewLayout layout, OsdPreviewTileRect[] bounds)
    {
        var measured = _renderer!.MeasureAsync(new OverlayPreviewScene(_design, "{}", [])).GetAwaiter().GetResult();

        layout = new OsdPreviewLayout { X = measured.Panel.X, Y = measured.Panel.Y, Scale = measured.Scale };

        for (var tile = 0; tile < measured.Tiles.Count && tile < bounds.Length; tile++)
        {
            bounds[tile] = new OsdPreviewTileRect { X = measured.Tiles[tile].X, Y = measured.Tiles[tile].Y, Width = measured.Tiles[tile].Width, Height = measured.Tiles[tile].Height };
        }

        return measured.Problem is null ? measured.Tiles.Count : -1;
    }

    public void Dispose()
    {
    }
}
