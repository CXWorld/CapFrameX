using System.Globalization;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

// What belongs to the design as a whole: the tabs "Layout" and "Style" of 1.x's inspector.
internal sealed partial class EditingSession
{
    private OverlayEditorDocumentDto DescribeDocument()
    {
        var canvas = CanvasSize;

        return new OverlayEditorDocumentDto(
            Document.IsCanvas ? OverlayEditorLayouts.Canvas : OverlayEditorLayouts.Grid,
            canvas.Width,
            canvas.Height,
            Document.Width,
            Document.Columns,
            Document.Scale,
            Document.Gap,
            Document.Padding,
            Document.Radius,
            Document.GridSize,
            Document.ShowGrid,
            Document.SnapToGrid,
            Document.FullWidth,
            Document.Edge,
            Document.PixelShiftEnabled,
            Document.PixelShiftInterval,
            Document.PixelShiftRadius,
            Document.FontFamily,
            Document.TileOpacity,
            Palette());
    }

    private void SetDocument(OverlayEditOperation operation)
    {
        foreach (var (name, value) in operation.Values ?? throw new EditRefusedException("The operation needs values."))
        {
            switch (name)
            {
                case "width":
                    Document.Width = Number(name, value);
                    MakeSureTilesFit("right", Document.Width, Document.Tiles.Select(tile => tile.X + tile.FrameWidth));
                    break;

                case "canvasHeight" when Document.IsCanvas:
                    Document.CanvasHeight = Number(name, value);
                    MakeSureTilesFit("bottom", Document.CanvasHeight, Document.Tiles.Select(tile => tile.Y + tile.FrameHeight));
                    break;

                case "canvasHeight":
                    throw new EditRefusedException("The design arranges its tiles itself and is as high as they need it.");

                // A design whose tiles have places keeps its columns for tiles that are added, as 1.x has it.
                case "columns" when !Document.IsCanvas:
                    Document.Columns = Whole(name, value);
                    break;

                case "scale":
                    Document.Scale = Number(name, value);
                    break;

                case "gap":
                    Document.Gap = Number(name, value);
                    break;

                case "padding":
                    Document.Padding = Number(name, value);
                    break;

                case "radius":
                    Document.Radius = Number(name, value);
                    break;

                case "gridSize":
                    Document.GridSize = Number(name, value);
                    break;

                case "showGrid":
                    Document.ShowGrid = Flag(name, value);
                    break;

                case "snapToGrid":
                    Document.SnapToGrid = Flag(name, value);
                    break;

                case "fullWidth":
                    Document.FullWidth = Flag(name, value);
                    break;

                case "edge":
                    Document.Edge = Text(name, value);
                    break;

                case "pixelShiftEnabled":
                    Document.PixelShiftEnabled = Flag(name, value);
                    break;

                case "pixelShiftInterval":
                    Document.PixelShiftInterval = Whole(name, value);
                    break;

                case "pixelShiftRadius":
                    Document.PixelShiftRadius = Whole(name, value);
                    break;

                case "fontFamily":
                    Document.FontFamily = Text(name, value);
                    break;

                case "tileOpacity":
                    Document.TileOpacity = Number(name, value);
                    break;

                default:
                    throw new EditRefusedException($"The field '{name}' of a design cannot be changed here.");
            }
        }
    }

    /// <summary>
    /// Says that the tiles are in the way of a smaller design. 1.x names the limits of the tile that sticks out, which
    /// nobody touched.
    /// </summary>
    private void MakeSureTilesFit(string side, double size, IEnumerable<double?> edges)
    {
        if (Document.IsCanvas && edges.Max() is { } reach && reach > size + 1e-7)
        {
            throw new EditRefusedException(string.Create(
                CultureInfo.InvariantCulture,
                $"The tiles reach {reach:0.##} to the {side}. The design cannot end before them."));
        }
    }

    /// <summary>
    /// The height to the lowest tile and two cells of the grid more, the width to the rightmost one. The width lands on the
    /// grid and never grows: a design 523 wide with a tile that ends there stays so, and does not become 528.
    /// </summary>
    private void FitCanvas()
    {
        if (!Document.IsCanvas)
        {
            throw new EditRefusedException("The design arranges its tiles itself and is as high as they need it.");
        }

        var cell = Document.GridSize;
        var right = Document.Tiles.Max(tile => tile.X!.Value + tile.FrameWidth!.Value);

        // Sums of coordinates carry the noise of fractions: 472.00000000000006 is 59 cells and not 60.
        Document.Width = Math.Max(220, Math.Min(Document.Width, Math.Ceiling(right / cell - 1e-10) * cell));
        Document.CanvasHeight = Math.Max(64, Math.Ceiling((Document.Tiles.Max(tile => tile.Y!.Value + tile.FrameHeight!.Value) + cell * 2) / cell) * cell);
    }
}
