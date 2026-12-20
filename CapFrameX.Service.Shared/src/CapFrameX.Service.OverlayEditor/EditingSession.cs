using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using System.Windows;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.OverlayEditor;

/// <summary>An edit the design does not take. The message is for the user.</summary>
internal sealed class EditRefusedException(string message) : Exception(message);

/// <summary>
/// One design being edited: CapFrameX 1.x's document and the state of its designer, with what that designer's window
/// adds to them - undo, and a refused edit that leaves everything as it was.
/// </summary>
/// <remarks>Not thread-safe; <see cref="OverlayEditorSessions"/> lets one request in at a time.</remarks>
internal sealed partial class EditingSession
{
    /// <summary>As many steps as 1.x takes back.</summary>
    internal const int MaximumSteps = 50;

    private const string TooLarge =
        "The design would be larger than 1 MB, the most it may have. Its pictures take up nearly all of that, those in a container three times.";

    private static readonly JsonSerializerOptions TileFields = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 64,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { WithoutWhatIsToldElsewhere } },
    };

    private readonly OsdEditorState _state = new();
    private readonly IOverlayPreviewRenderer? _renderer;
    private readonly PictureStore _pictures = new();
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private Measurement? _measured;
    private string? _savedFingerprint;

    // What the saved design looks like on this PC, before any edit.
    private string _untouched;

    /// <summary>Where the renderer has the tiles of the design, and how wide the whole is, in units of the design.</summary>
    private sealed record Measurement(Rect[] Tiles, double Width);

    private EditingSession(string id, string profileId, IOverlayPreviewRenderer? renderer, string json, string saved)
    {
        Id = id;
        ProfileId = profileId;
        _renderer = renderer;
        Json = _untouched = json;
        SavedJson = saved;
        Design = OverlayDesign.Parse(Id, json);
    }

    /// <summary>The session's id.</summary>
    public string Id { get; }

    /// <summary>The profile it saves to.</summary>
    public string ProfileId { get; }

    /// <summary>Grows with every change.</summary>
    public int Revision { get; private set; } = 1;

    /// <summary>The design as 1.x's designer would save it, with the cores of this processor in its groups.</summary>
    public string Json { get; private set; }

    /// <summary>The design as its profile has it. Opening it changes nothing there, however many cores this processor has.</summary>
    public string SavedJson { get; private set; }

    /// <summary>
    /// Tells the design as it was last saved from another one, whatever its name: a profile that only got another name is
    /// still the one the edits were made from.
    /// </summary>
    public string SavedFingerprint => _savedFingerprint ??= Fingerprint(SavedJson);

    /// <summary>The fingerprint of a design, whatever its name.</summary>
    /// <param name="json">The design.</param>
    /// <exception cref="FormatException">It is none.</exception>
    public static string Fingerprint(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Renamed(json, "Overlay"))));

    /// <summary>Whether there is something to save.</summary>
    public bool Dirty => Json != _untouched;

    /// <summary>What saving writes: without an edit the profile keeps what it has.</summary>
    public string JsonToSave => Dirty ? Json : SavedJson;

    /// <summary>The design as the renderer takes it.</summary>
    public OverlayDesign Design { get; private set; }

    private OsdDesignDocument Document => _state.Document;

    /// <summary>Opens a design. Its groups of cores get the cores of this processor, as wherever it is shown.</summary>
    /// <param name="profileId">The profile.</param>
    /// <param name="json">The design as the profile has it.</param>
    /// <param name="renderer">The host's renderer.</param>
    /// <param name="sensors">The sensors of this PC, which only a design with such groups needs (<see cref="NeedsCores"/>).</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <exception cref="EditRefusedException">1.x's designer would not open it either.</exception>
    public static Task<EditingSession> OpenAsync(
        string profileId,
        string json,
        IOverlayPreviewRenderer? renderer,
        IReadOnlyList<SensorDescriptor>? sensors = null,
        CancellationToken cancellationToken = default) =>
        OpenAsync(Guid.NewGuid().ToString("N"), profileId, json, renderer, sensors ?? [], cancellationToken);

    /// <summary>Goes on with a session of a service that has ended. What was done before cannot be taken back.</summary>
    /// <param name="profileId">The profile.</param>
    /// <param name="draft">The session as it stood.</param>
    /// <param name="saved">The design as the profile has it; <c>null</c> where that is another one than the edits were made from.</param>
    /// <param name="renderer">The host's renderer.</param>
    /// <param name="sensors">The sensors of this PC.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <exception cref="EditRefusedException">The model does not open one of the two any more.</exception>
    public static async Task<EditingSession> ResumeAsync(
        string profileId,
        Draft draft,
        string? saved,
        IOverlayPreviewRenderer? renderer,
        IReadOnlyList<SensorDescriptor> sensors,
        CancellationToken cancellationToken = default)
    {
        var session = await OpenAsync(draft.Session, profileId, draft.Design, renderer, sensors, cancellationToken);

        try
        {
            // With nothing to compare to it stays unsaved, and saving it asks first.
            session.SavedJson = saved is null ? string.Empty : Write(OsdDesignDocument.FromJson(saved));
            session._untouched = LayOut(session.SavedJson, sensors);
        }
        catch (Exception exception) when (IsRefusal(exception))
        {
            throw new EditRefusedException(MessageOf(exception));
        }

        session.Revision = draft.Revision;

        return session;
    }

    private static async Task<EditingSession> OpenAsync(
        string id,
        string profileId,
        string json,
        IOverlayPreviewRenderer? renderer,
        IReadOnlyList<SensorDescriptor> sensors,
        CancellationToken cancellationToken)
    {
        try
        {
            var document = OsdDesignDocument.FromJson(json);
            var saved = Write(document);
            var shown = LayOut(saved, sensors);

            if (shown != saved)
            {
                document = OsdDesignDocument.FromJson(shown);
            }

            var session = new EditingSession(id, profileId, renderer, shown, saved);

            session._state.ReplaceDocument(document);
            session._measured = await session.MeasureAsync(session.Design, document, cancellationToken);

            return session;
        }
        catch (Exception exception) when (IsRefusal(exception))
        {
            throw new EditRefusedException(MessageOf(exception));
        }
    }

    /// <summary>The same design under another name, as 1.x would save it.</summary>
    /// <exception cref="EditRefusedException">1.x would not save it under that name.</exception>
    public static string Renamed(string json, string name)
    {
        var document = OsdDesignDocument.FromJson(json);
        document.Name = name;

        return Write(document);
    }

    /// <summary>
    /// A design's text as 1.x writes it, which runs on Windows only. The model takes the line ends of the platform it runs
    /// on, so on Linux it would count a byte less per line, and save designs that 1.x finds larger than they may be.
    /// </summary>
    /// <param name="json">The text as the model wrote it.</param>
    /// <exception cref="EditRefusedException">It is larger than 1 MB.</exception>
    internal static string AsOnWindows(string json)
    {
        // A line break inside a string is written as \n, so each of these ends a line.
        var text = json.Contains('\r') ? json : json.Replace("\n", "\r\n");

        return Encoding.UTF8.GetByteCount(text) <= OsdDesignDocument.MaximumJsonLength ? text : throw new EditRefusedException(TooLarge);
    }

    /// <summary>The document as 1.x saves it. Whatever is kept, compared or handed on is written here.</summary>
    /// <exception cref="EditRefusedException">1.x would not save it.</exception>
    private static string Write(OsdDesignDocument document)
    {
        try
        {
            return AsOnWindows(document.ToJson());
        }
        catch (FormatException exception)
        {
            throw new EditRefusedException(MessageOf(exception));
        }
    }

    /// <summary>A design whose tiles all have the place the renderer gives them.</summary>
    public static async Task<string> ArrangeAsync(OsdDesignDocument document, IOverlayPreviewRenderer? renderer, CancellationToken cancellationToken)
    {
        if (!document.IsCanvas)
        {
            document.EnableCanvas((await MeasureAsync(OverlayDesign.Parse("template", Write(document)), document, renderer, cancellationToken))?.Tiles);
        }

        return Write(document);
    }

    /// <summary>Applies operations, all or none.</summary>
    /// <param name="operations">What to do.</param>
    /// <param name="continues">Whether it is one step with the edit before it.</param>
    /// <param name="cancellationToken">Cancels it; the design is then as it was.</param>
    /// <returns><c>null</c>, or why the design is as it was.</returns>
    public async Task<string?> EditAsync(IReadOnlyList<OverlayEditOperation> operations, bool continues = false, CancellationToken cancellationToken = default)
    {
        var level = _state.CaptureEditingPath();
        var selected = _state.SelectedTiles.Select(_state.EditingTiles.IndexOf).ToArray();
        var shown = _state.EditingTiles.IndexOf(_state.SelectedTile);

        try
        {
            foreach (var operation in operations)
            {
                Apply(operation);
            }

            _state.ValidateGroupBarLayoutEdits();

            var json = Write(Document);

            if (json == Json)
            {
                return null;
            }

            MakeSureGaugesFit();

            // The renderer has the last word, as in 1.x: a design it does not draw is not taken.
            var design = OverlayDesign.Parse(Id, json);
            _measured = await MeasureAsync(design, Document, cancellationToken);

            if (!continues || _undo.Count == 0)
            {
                _undo.Add(_pictures.Pack(Json));

                if (_undo.Count > MaximumSteps)
                {
                    _undo.RemoveAt(0);
                }
            }

            _redo.Clear();
            Take(json, design);

            return null;
        }
        catch (Exception exception) when (IsRefusal(exception) || exception is OperationCanceledException)
        {
            _state.ReplaceDocument(OsdDesignDocument.FromJson(Json));
            _state.RestoreEditingPath(level);
            _state.SelectTiles(selected.Select(index => _state.EditingTiles.ElementAtOrDefault(index)), _state.EditingTiles.ElementAtOrDefault(shown));

            if (exception is OperationCanceledException)
            {
                throw;
            }

            return MessageOf(exception);
        }
        finally
        {
            _others.Clear();
        }
    }

    /// <summary>Takes the last edit back, or brings it back.</summary>
    /// <param name="forward">Whether to bring it back.</param>
    /// <param name="cancellationToken">Cancels it; the design is then as it was.</param>
    /// <returns>Whether there was one.</returns>
    /// <exception cref="EditRefusedException">It is larger than 1 MB under the name the profile got meanwhile.</exception>
    public async Task<bool> StepAsync(bool forward, CancellationToken cancellationToken = default)
    {
        var (from, to) = forward ? (_redo, _undo) : (_undo, _redo);

        if (from.Count == 0)
        {
            return false;
        }

        // A profile that got another name meanwhile keeps it.
        var document = OsdDesignDocument.FromJson(_pictures.Unpack(from[^1]));
        document.Name = Document.Name;

        var json = Write(document);
        var design = OverlayDesign.Parse(Id, json);
        var measured = await MeasureAsync(design, document, cancellationToken);
        var level = _state.CaptureEditingPath();
        var selected = _state.EditingTiles.IndexOf(_state.SelectedTile);

        _state.ReplaceDocument(document);
        _state.RestoreEditingPath(level);
        _state.SelectedTile = _state.EditingTiles.ElementAtOrDefault(Math.Clamp(selected, 0, Math.Max(0, _state.EditingTiles.Count - 1)));
        from.RemoveAt(from.Count - 1);
        to.Add(_pictures.Pack(Json));
        _measured = measured;
        Take(json, design);

        return true;
    }

    /// <summary>The design was saved under this name, which may be one it got elsewhere.</summary>
    /// <param name="name">The profile's name.</param>
    public void MarkSaved(string name)
    {
        var edited = Dirty;

        if (Document.Name != name)
        {
            Document.Name = name;
            Json = Write(Document);
            Design = OverlayDesign.Parse(Id, Json);
        }

        SavedJson = edited ? Json : Renamed(SavedJson, name);
        _untouched = Json;
        _savedFingerprint = null;
        Revision++;
    }

    /// <summary>The session for the page.</summary>
    public OverlayEditorDto Describe()
    {
        var level = string.Concat(_state.CaptureEditingPath().Select(index => string.Create(CultureInfo.InvariantCulture, $"{index}/")));

        return new OverlayEditorDto(
            Id,
            ProfileId,
            Revision,
            Dirty,
            _undo.Count > 0,
            _redo.Count > 0,
            DescribeDocument(),
            Describe(Document.Tiles, null, default),
            [.. _state.SelectedTiles.OrderBy(tile => ReferenceEquals(tile, _state.SelectedTile)).Select(tile => string.Create(CultureInfo.InvariantCulture, $"{level}{_state.EditingTiles.IndexOf(tile)}"))]);
    }

    /// <summary>The design for somebody who wants some of its tiles.</summary>
    public OverlayContentsDto Contents()
    {
        var session = Describe();

        return new OverlayContentsDto(session.Document, session.Tiles);
    }

    private List<OverlayEditorTileDto> Describe(IList<OsdDesignTile> tiles, string? parent, Point origin)
    {
        var described = new List<OverlayEditorTileDto>(tiles.Count);

        for (var index = 0; index < tiles.Count; index++)
        {
            var tile = tiles[index];
            var path = string.Create(CultureInfo.InvariantCulture, $"{parent}{(parent is null ? "" : "/")}{index}");
            var frame = parent is null && !Document.IsCanvas && _measured is { } measured ? measured.Tiles[index] : Document.TileFrame(tile);
            var padding = Document.EffectivePadding(tile);

            described.Add(new OverlayEditorTileDto(
                path,
                tile.Kind,
                Dto(frame),
                new OverlayFrameDto(origin.X + frame.X, origin.Y + frame.Y, frame.Width, frame.Height),
                tile.Locked == true,
                tile.IsRunHistory,
                JsonSerializer.SerializeToElement(tile, TileFields),
                [.. Editable(tile)],
                tile.Kind is "metric" or "bar" or "gauge" or "chart" ? ReadingOf(tile.Key) : null,
                tile.Kind == "metric" ? ReadingOf(tile.SecondaryKey) : null,
                [.. OsdTileStyle.PartsOf(tile).Select(part => new OverlayEditorColorDto(
                    part.Field,
                    part.Caption,
                    OsdTileStyle.DrawnColor(tile, part.Field),
                    OsdTileStyle.Resolve(Document, tile, part.Field)))],
                tile.Kind == "image" ? _pictures.Describe(tile.DataUri) : null,
                tile.Kind == "group" ? DescribeGroup(tile) : null,
                tile.Kind == "chart" ? DescribeChart(tile) : null,
                Describe(tile.Children, path, new Point(origin.X + frame.X + padding, origin.Y + frame.Y + padding))));
        }

        return described;
    }

    private static OverlayFrameDto Dto(Rect frame) => new(frame.X, frame.Y, frame.Width, frame.Height);

    private void Take(string json, OverlayDesign design)
    {
        Json = json;
        Design = design;
        Revision++;
    }

    /// <summary>
    /// Says what is wrong with a gauge the renderer would not draw: one below 16 pixels. Its own answer is no more than
    /// that it does not accept the design.
    /// </summary>
    private void MakeSureGaugesFit()
    {
        foreach (var tile in Document.IsCanvas ? Document.EnumerateTiles().Where(tile => tile.Kind == "gauge") : [])
        {
            // Below the arc stands the label, in a line of 18. The model makes the arc 16 high before it scales it, so
            // a low tile is only too low in a design that is drawn smaller.
            var padding = 2 * Document.EffectivePadding(tile);
            var diameter = Math.Min(tile.FrameWidth!.Value - padding, Math.Max(16, tile.FrameHeight!.Value - padding - 18));

            if (diameter * Document.Scale < 16)
            {
                var needed = Math.Ceiling(16 / Document.Scale + padding);

                throw new EditRefusedException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"This tile is too small for a gauge, which needs {needed} × {needed + 18} in this design."));
            }
        }
    }

    /// <summary>
    /// Asks the renderer for the tiles' places, which those of a flow design have from nowhere else, and for any design
    /// whether it draws it at all.
    /// </summary>
    private Task<Measurement?> MeasureAsync(OverlayDesign design, OsdDesignDocument document, CancellationToken cancellationToken) =>
        MeasureAsync(design, document, _renderer, cancellationToken);

    private static async Task<Measurement?> MeasureAsync(
        OverlayDesign design,
        OsdDesignDocument document,
        IOverlayPreviewRenderer? renderer,
        CancellationToken cancellationToken)
    {
        if (renderer?.Availability is not { IsAvailable: true })
        {
            return null;
        }

        var layout = await renderer.MeasureAsync(new OverlayPreviewScene(design.TemplateJson, "{}", []), cancellationToken);
        var scale = layout.Scale * document.Scale;

        return layout.Tiles.Count == document.Tiles.Count && scale > 0
            ? new Measurement(
                [.. layout.Tiles.Select(tile => new Rect((tile.X - layout.Panel.X) / scale, (tile.Y - layout.Panel.Y) / scale, tile.Width / scale, tile.Height / scale))],
                layout.Panel.Width / scale)
            : null;
    }

    private static bool IsRefusal(Exception exception) => exception is EditRefusedException or OverlaySceneException or FormatException
        or InvalidOperationException or ArgumentException or JsonException;

    private static string MessageOf(Exception exception) =>
        OsdLocalization.ExceptionMessage(exception) is var message && message == OsdLocalization.T("Editor_220")
            ? TooLarge
            : Readable(message);

    /// <summary>
    /// The limits 1.x names carry what its check allows for the noise of sums: "between 0 and 290.0000001", or 1E-07 where
    /// there is no room at all. Nobody typed that, so a number is written with two decimals at most, and limits that leave
    /// nothing between them are said in words.
    /// </summary>
    internal static string Readable(string message)
    {
        var rounded = LongNumber().Replace(message, number => double.Parse(number.Value, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture));

        return Limits().Match(rounded) is { Success: true } limits
            && double.Parse(limits.Groups["from"].Value, CultureInfo.InvariantCulture) is var from
            && double.Parse(limits.Groups["to"].Value, CultureInfo.InvariantCulture) is var to
            && to <= from
                ? to < from ? $"There is no room for that: {limits.Groups["what"]} has to be {limits.Groups["from"]} at least." : $"{limits.Groups["what"]} can only be {limits.Groups["from"]} here."
                : rounded;
    }

    [GeneratedRegex(@"(?<![\w.])\d+(?:\.\d{3,}(?:E[+-]?\d+)?|(?:\.\d+)?E[+-]?\d+)(?![\w])", RegexOptions.CultureInvariant)]
    private static partial Regex LongNumber();

    [GeneratedRegex(@"^(?<what>.+) must be between (?<from>-?\d+(?:\.\d+)?) and (?<to>-?\d+(?:\.\d+)?)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Limits();

    private static void WithoutWhatIsToldElsewhere(JsonTypeInfo type)
    {
        for (var index = type.Type == typeof(OsdDesignTile) ? type.Properties.Count - 1 : -1; index >= 0; index--)
        {
            if (type.Properties[index].Name is "children" or "dataUri" or "groupMembers" or "chartLines")
            {
                type.Properties.RemoveAt(index);
            }
        }
    }
}
