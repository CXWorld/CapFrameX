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

    /// <summary>"Scale contents when resizing" of the inspector.</summary>
    public void ScaleContents(bool on) => _state.GetType().GetProperty("ScaleContainerContents", Any)!.SetValue(_state, on);

    public void Nudge(Vector by) => Call(_editor, "Nudge", by);

    /// <summary>Selects several tiles of the level; the fields are then those of the topmost one.</summary>
    public void SelectSeveral(IReadOnlyList<OsdDesignTile> tiles) => _editor.SelectElements(tiles);

    public void RemoveSelected() => Call(_editor, "RemoveTiles", _editor.SelectedElements);

    public void PlaceIntoContainer() => _editor.PlaceSelectionIntoContainer();

    public void Trim() => Call(_editor, "OnTrimContainer", _editor, new RoutedEventArgs());

    public void MoveOut(OsdDesignTile tile, bool copy) => _editor.MoveElementToParent(tile, copy);

    /// <summary>The topmost tile at a point, with the picture as large as the design; <c>null</c> where none is.</summary>
    public OsdDesignTile? At(Point point)
    {
        var preview = _editor.FindName("PreviewHost")!;
        var level = _editor.CurrentContainer;

        Set(preview, "RenderScale", 1 / Document.Scale);
        Set(preview, "TileBounds", Document.Tiles.Select((tile, index) => new OsdPreviewTileBounds(index, Document.TileFrame(tile))).ToArray());

        var index = (int)Method(typeof(OsdEditorControl), "HitTile", 1).Invoke(_editor, [point])!;

        return index < 0 ? null : (level?.Children ?? Document.Tiles)[index];

        static void Set(object target, string property, object value) => target.GetType().GetProperty(property, Any)!.SetValue(target, value);
    }

    /// <summary>Lets go of a tile over a container, which the pointer holds at <paramref name="grasp"/>.</summary>
    public void DropInto(OsdDesignTile tile, Point pointer, Vector grasp, bool copy)
    {
        Set(_editor, "_canvasGrabOffset", new Point(grasp.X, grasp.Y));
        Call(_editor, "TryDropIntoContainer", Held(tile), pointer, copy, true);
    }

    /// <summary>Adds tiles of another design; says why not where it is refused.</summary>
    public void Merge(string json, IReadOnlyCollection<int>? parts)
    {
        try
        {
            _editor.MergeDesign(json, parts);
        }
        catch (FormatException)
        {
            // The status says why.
        }
    }

    /// <summary>Gives the selected group the readings of a group of this PC, or of one type of its cores.</summary>
    public void SetReadings(OsdSourceGroup group, string? coreType) => Call(_editor, "RunGesture", (Action)(() =>
    {
        var choices = ((System.Collections.IEnumerable)_state.GetType().GetProperty("GroupReadingChoices", Any)!.GetValue(_state)!).Cast<object>();
        var choice = choices.Single(choice => Of(choice, "Group") == group && (string?)Of(choice, "CoreType") == coreType);

        _state.GetType().GetProperty("SelectedGroupReadings", Any)!.SetValue(_state, choice);

        static object? Of(object target, string property) => target.GetType().GetProperty(property, Any)!.GetValue(target);
    }));

    /// <summary>Shows or hides a reading of the selected group, as its box does, which keeps one.</summary>
    public void ShowMember(OsdDesignTile tile, int index, bool shown)
    {
        if (shown || tile.GroupMembers.Count(member => member.IsEnabled) > 1)
        {
            Call(_editor, "RunGesture", (Action)(() => tile.GroupMembers[index].IsEnabled = shown));
        }
    }

    public void LabelMember(OsdDesignTile tile, int index, string label) => Call(_editor, "RunGesture", (Action)(() =>
    {
        _state.GetType().GetProperty("SelectedGroupMember", Any)!.SetValue(_state, tile.GroupMembers[index]);
        _state.GetType().GetProperty("SelectedGroupMemberLabel", Any)!.SetValue(_state, label);
    }));

    /// <summary>Changes the design as a field of the tabs "Layout" and "Style" does.</summary>
    public void SetDesign(string field, object value) => Call(_editor, "RunGesture", (Action)(() =>
    {
        var property = typeof(OsdDesignDocument).GetProperty(char.ToUpperInvariant(field[0]) + field[1..])!;

        property.SetValue(Document, value is string or bool ? value : Convert.ChangeType(value, property.PropertyType), BindingFlags.DoNotWrapExceptions, null, null, null);
    }));

    /// <summary>Changes a line of the selected chart, whose fields are bound to it.</summary>
    public void SetLine(OsdChartLine line, string field, object? value) => Call(_editor, "RunGesture", (Action)(() =>
        typeof(OsdChartLine).GetProperty(char.ToUpperInvariant(field[0]) + field[1..])!.SetValue(line, value)));

    /// <summary>Takes a line out with the button beside it.</summary>
    public void RemoveLine(OsdChartLine line) => Call(_editor, "OnRemoveChartLine", new FrameworkElement { DataContext = line }, new RoutedEventArgs());

    /// <summary>Presses a button of the inspector.</summary>
    public void Press(string handler) => Call(_editor, handler, _editor, new RoutedEventArgs());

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
            "groupBarOrientation" => (_state, "SelectedGroupBarOrientation"),
            "groupBarWidth" => (_state, "SelectedGroupBarWidth"),
            "groupBarHeight" => (_state, "SelectedGroupBarHeight"),
            "groupRows" => (_state, "SelectedGroupRows"),
            "groupByCoreType" => (_state, "SelectedGroupByCoreType"),
            "groupShowValues" => (_state, "SelectedGroupShowValues"),
            "groupWindowSeconds" => (_state, "SelectedGroupWindowSeconds"),
            "runs" => (_state, "SelectedRunHistoryRuns"),
            "showResult" => (_state, "SelectedRunHistoryResult"),
            "showDeviation" => (_state, "SelectedRunHistoryDeviation"),
            _ => (tile, char.ToUpperInvariant(field[0]) + field[1..]),
        };

        var property = target.GetType().GetProperty(name, Any)!;
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

        // What the property throws is for the window, which catches it.
        property.SetValue(target, value is null or string or bool ? value : Convert.ChangeType(value, type), BindingFlags.DoNotWrapExceptions, null, null, null);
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
