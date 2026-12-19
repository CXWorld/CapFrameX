using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Interop;

namespace CapFrameX.EditorParity;

/// <summary>
/// The window of CapFrameX 1.x's designer, driven by the methods its mouse, keyboard and fields call.
/// </summary>
/// <remarks>
/// They are private, so they are called by name: one that was renamed over there fails here at once. The window is never
/// shown. Its geometry is set to one pixel per unit of the design, so a point of the picture is a point of the level
/// being edited.
/// </remarks>
internal sealed class DesignerWindow
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly string Grey = (string)Method(typeof(OsdEditorControl), "PlaceholderImage", 0).Invoke(null, null)!;

    private readonly OsdEditorControl _editor;
    private readonly object _state;

    /// <summary>Opens a design.</summary>
    /// <param name="json">The design.</param>
    /// <param name="sources">What this PC can read.</param>
    public DesignerWindow(string json, IReadOnlyList<OsdTelemetrySource> sources)
    {
        _editor = new OsdEditorControl { Sources = sources };
        _editor.SetTemplateJson(json);
        _state = Field(_editor, "_state")!;
    }

    public OsdDesignDocument Document => _editor.Document;

    /// <summary>The design as the window saves it, with the service's picture for one nobody has chosen.</summary>
    public string Json => Document.ToJson().Replace(Grey, ServiceSession.Grey, StringComparison.Ordinal);

    /// <summary>What the window said last.</summary>
    public string Status => (string)_state.GetType().GetProperty("Status", Any)!.GetValue(_state)!;

    public IReadOnlyList<OsdSourceGroup> Groups => [.. (IEnumerable<OsdSourceGroup>)_state.GetType().GetProperty("SourceGroups", Any)!.GetValue(_state)!];

    /// <summary>The tiles of the level being edited.</summary>
    public IReadOnlyList<OsdDesignTile> Tiles => _editor.CurrentElements;

    public bool IsInsideContainer => _editor.CurrentContainer is not null;

    /// <summary>How large the level being edited is.</summary>
    public Size Room => _editor.CurrentContainer is { } container ? Document.CanvasSize(container) : new Size(Document.Width, Document.CanvasHeight);

    /// <summary>Whether the renderer draws a design.</summary>
    public static bool Draws(string json)
    {
        using var preview = new OsdPreview();

        return preview.CreateBitmap(64, 64) && preview.LoadTemplateJson(json);
    }

    /// <summary>Every level there is: the design, and the containers by their paths.</summary>
    public IReadOnlyList<int[]> Levels()
    {
        var levels = new List<int[]> { Array.Empty<int>() };

        Walk(Document.Tiles, []);

        return levels;

        void Walk(IList<OsdDesignTile> tiles, int[] path)
        {
            for (var index = 0; index < tiles.Count; index++)
            {
                if (tiles[index].Kind == "container")
                {
                    int[] inner = [.. path, index];

                    levels.Add(inner);
                    Walk(tiles[index].Children, inner);
                }
            }
        }
    }

    public void Enter(int[] path) => Call(_state, "RestoreEditingPath", [path]);

    public void Select(OsdDesignTile tile) => _editor.SelectElement(tile);

    /// <summary>Puts another design in place of this one, without a step to take back.</summary>
    public void Replace(string json) => Call(_state, "ReplaceDocument", OsdDesignDocument.FromJson(json));

    /// <summary>Says where a tile lands that is dragged to a point, and with which guides.</summary>
    public Landing Drag(object item, Point point, bool copy, bool free)
    {
        LetTilesCatch(!free);
        Set(_editor, "_canvasGestureScale", 1d);
        Set(_editor, "_canvasGestureOrigin", new Point());
        Set(_editor, "_canvasGrabOffset", new Point());
        Set(_editor, "_canvasGestureSize", Room);
        Set(_editor, "_canvasLegacyFrames", null);

        object?[] arguments = [item, point, copy, null];
        var frame = (Rect)Method(typeof(OsdEditorControl), "SnappedCanvasCandidate", 4).Invoke(_editor, arguments)!;

        return new Landing(frame, (IEnumerable<OsdSnapGuide>)arguments[3]!);
    }

    /// <summary>Lets go of what was dragged.</summary>
    public void Drop(object item, Point point, bool copy) => Call(_editor, "PlaceCanvasItem", item, point, copy);

    /// <summary>What the pointer holds: a tile of the design.</summary>
    public object Held(OsdDesignTile tile) => Item(("Tile", tile));

    /// <summary>What the pointer holds: something of the palette.</summary>
    public object Held(string kind, OsdTelemetrySource? source, OsdSourceGroup? group) =>
        group is not null ? Item(("SourceGroup", group)) : source is not null ? Item(("Source", source)) : Item(("Widget", kind));

    /// <summary>Drags the right or the bottom edge of the selected tile; nothing where it cannot be dragged.</summary>
    public Landing? Resize(Rect frame, bool horizontal, Vector by, bool free)
    {
        LetTilesCatch(!free);
        Call(_editor, "BeginResize", Handle(horizontal), new Point());

        if (Field(_editor, "_resize") is not { } gesture)
        {
            return null;
        }

        Set(gesture, "Scale", 1d);
        Set(gesture, "Bounds", frame);
        Set(gesture, "Origin", new Point());
        Call(_editor, "UpdateResize", new Point(by.X, by.Y));

        return new Landing((Rect)Field(gesture, "CandidateFrame")!, (string?)null);
    }

    public void EndResize(bool horizontal) => Call(_editor, "OnResizeCompleted", Handle(horizontal), new DragCompletedEventArgs(0, 0, canceled: false));

    public void Nudge(Vector by) => Call(_editor, "Nudge", by);

    public void Duplicate() => Call(_editor, "OnDuplicate", _editor, new RoutedEventArgs());

    public void Remove(OsdDesignTile tile) => Call(_editor, "RemoveTile", tile);

    /// <summary>Adds something of the palette as a double click does.</summary>
    public void Add(string kind, OsdTelemetrySource? source, OsdSourceGroup? group)
    {
        if (group is not null)
        {
            Call(_editor, "AddSourceGroup", group, Tiles.Count);
        }
        else
        {
            Call(_editor, "AddWidget", kind, Tiles.Count, source);
        }
    }

    /// <summary>Changes the selected tile as a field of the inspector does, by what the field is bound to.</summary>
    public void SetField(OsdDesignTile tile, string field, object? value) => Call(_editor, "RunGesture", (Action)(() =>
    {
        switch (field)
        {
            case "copyStyle":
                Call(_state, "CopyStyleToSameKind");
                return;

            case "resetColors":
                OsdTileStyle.Reset(tile);
                return;
        }

        if (OsdTileStyle.Fields.Contains(field))
        {
            var rows = _state.GetType().GetProperty("TileStyle", Any)!.GetValue(_state)!;
            var row = rows.GetType().GetProperty("Item")!.GetValue(rows, [field])!;

            row.GetType().GetProperty("Value")!.SetValue(row, value);

            return;
        }

        var (target, name) = field switch
        {
            "orientation" => (_state, "SelectedBarOrientation"),
            "thickness" when tile.Kind == "bar" => (_state, "SelectedBarThickness"),
            "valueSize" when tile.Kind == "icon" => (_state, "SelectedIconSize"),
            "valueLines" => (_state, "SelectedValueLines"),
            _ => (tile, char.ToUpperInvariant(field[0]) + field[1..]),
        };

        var property = target.GetType().GetProperty(name, Any)!;
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

        property.SetValue(target, value is null or string or bool ? value : Convert.ChangeType(value, type));
    }));

    /// <summary>"Snap to tiles" of the Layout tab, which Alt suspends.</summary>
    private void LetTilesCatch(bool on) => _state.GetType().GetProperty("SnapToTiles", Any)!.SetValue(_state, on);

    private Thumb Handle(bool horizontal) => (Thumb)_editor.FindName(horizontal ? "WidthHandle" : "HeightHandle");

    private object Item((string Name, object Value) content)
    {
        var item = Activator.CreateInstance(typeof(OsdEditorControl).GetNestedType("DragItem", Any)!)!;

        Set(item, "Owner", _editor);
        Set(item, content.Name, content.Value);

        return item;
    }

    private static MethodInfo Method(Type type, string name, int parameters) =>
        type.GetMethods(Any).FirstOrDefault(method => method.Name == name && method.GetParameters().Length == parameters)
        ?? throw new MissingMethodException(type.Name, name);

    private static void Call(object target, string name, params object?[] arguments) =>
        Method(target.GetType(), name, arguments.Length).Invoke(target, arguments);

    private static FieldInfo FieldOf(object target, string name) =>
        target.GetType().GetField(name, Any) ?? throw new MissingFieldException(target.GetType().Name, name);

    private static object? Field(object target, string name) => FieldOf(target, name).GetValue(target);

    private static void Set(object target, string name, object? value) => FieldOf(target, name).SetValue(target, value);
}
