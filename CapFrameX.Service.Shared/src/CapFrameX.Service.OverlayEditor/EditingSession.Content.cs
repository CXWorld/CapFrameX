using System.Globalization;
using System.Reflection;
using System.Text.Json;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

// What a tile shows and how it looks: the inspector of 1.x's designer. A field goes the way it goes there - through the
// state's own property where it has one, which brings the rest of the tile along, else to the tile.
internal sealed partial class EditingSession
{
    /// <summary>What a tile can be turned into. A container, a group and a picture hold what another kind has no place for.</summary>
    private static readonly string[] ExchangeableKinds = ["metric", "text", "chart", "bar", "gauge", "icon", "runHistory"];

    /// <summary>The fields that go to the tile as they are.</summary>
    private static readonly Dictionary<string, PropertyInfo> PlainFields = new[]
    {
        "label", "text", "unit", "digits", "minimum", "maximum", "labelPosition", "align", "labelSize", "unitSize", "padding", "borderWidth",
        "valueScale", "valueFormat", "separator", "secondaryScale", "secondaryDigits", "secondaryUnit",
        "startAngle", "sweepAngle", "gaugeValueSize", "showValue", "fit", "opacity", "groupColumns", "groupShowLabels",
        "showResult", "showDeviation", "columnSpan", "height",
    }.Concat(ChartFields).ToDictionary(name => name, name => typeof(OsdDesignTile).GetProperty(char.ToUpperInvariant(name[0]) + name[1..])!);

    /// <summary>Whether operations change what a tile reads, so that they need <see cref="SetSources"/>.</summary>
    public static bool NeedsSources(IEnumerable<OverlayEditOperation> operations) =>
        operations.Any(operation => operation.Tile is not null
            || operation.Op is OverlayEditOperations.RefreshGroupMembers or OverlayEditOperations.ResetGroupMemberLabels
            || operation.Values?.Keys.Any(name => name is "key" or "secondaryKey" or "kind" or "groupKey") == true);

    /// <summary>Says what a tile can read on this PC.</summary>
    /// <param name="sources">The readings.</param>
    public void SetSources(OverlaySourcesResponse sources)
    {
        var catalog = sources.Sources.Select(source => new OsdTelemetrySource
        {
            Key = source.Key,
            Name = source.Name,
            ShortName = source.Device is null ? null : OverlaySources.LabelOf(source.Name),
            Unit = source.Unit,
            Category = source.Device is null ? source.Category : "Sensors",
            Subcategory = source.Category,
            DeviceName = source.Device,
            DeviceKey = source.Device,
            SemanticKey = source.Device is null ? source.Key : null,
            IsText = source.IsText,
            IsAvailable = source.Available,
        }).ToArray();

        // The tiles keep their keys: a design by meaning stays one.
        _state.SetSources(catalog.Append(new OsdTelemetrySource { Key = "runHistoryTable", Name = "Run history", SemanticKey = "runHistoryTable", IsText = true }), bindPreset: false);
        _sources = catalog;
        _meanings = sources.Sources.Where(source => source.Meaning is not null).ToDictionary(source => source.Key, source => source.Meaning!, StringComparer.Ordinal);
        _groups = Build(sources.Groups);
    }

    /// <summary>The fields that mean something for a tile as it is set up: what 1.x's inspector shows of it.</summary>
    private IEnumerable<string> Editable(OsdDesignTile tile)
    {
        var isNumber = tile.Kind is "metric" or "bar" or "gauge" or "group";

        if (ExchangeableKinds.Contains(tile.Kind))
        {
            yield return "kind";
        }

        yield return "label";

        // A chart with several lines has its series there.
        if (tile.Kind is "metric" or "bar" or "gauge" || tile is { Kind: "chart", ChartLines: null })
        {
            yield return "key";
        }

        if (tile.Kind == "text")
        {
            yield return "text";
        }

        if (tile.Kind == "group")
        {
            foreach (var name in EditableOfGroup(tile))
            {
                yield return name;
            }
        }

        if (isNumber || tile.Kind == "chart")
        {
            yield return "unit";
        }

        if (isNumber)
        {
            yield return "digits";
        }

        if (tile.Kind is "bar" or "gauge" || tile is { Kind: "group", GroupDisplay: "bar" or "heatmap" })
        {
            yield return "minimum";
            yield return "maximum";
        }

        if (tile.Kind is "metric" or "text" or "icon" or "runHistory" || tile is { Kind: "group", GroupDisplay: "metric" })
        {
            yield return "valueSize";
        }

        if (tile.Kind is "metric" or "text")
        {
            yield return "align";
        }

        if (tile.Kind == "metric")
        {
            foreach (var name in (string[])["labelPosition", "labelSize", "unitSize", "valueScale", "valueFormat", "secondaryKey"])
            {
                yield return name;
            }

            if (tile.ValueLines > 1 || OverlaySources.IsText(tile.Key ?? string.Empty))
            {
                yield return "valueLines";
            }

            if (tile.SecondaryKey is not null)
            {
                foreach (var name in (string[])["separator", "secondaryScale", "secondaryDigits", "secondaryUnit"])
                {
                    yield return name;
                }
            }
        }

        if (tile.Kind == "bar")
        {
            yield return "orientation";

            if (!tile.IsVerticalBar)
            {
                yield return "thickness";
            }

            yield return "showValue";
        }

        if (tile.Kind == "gauge")
        {
            foreach (var name in (string[])["startAngle", "sweepAngle", "thickness", "gaugeValueSize", "showValue"])
            {
                yield return name;
            }
        }

        if (tile.Kind == "chart")
        {
            foreach (var name in ChartFields)
            {
                yield return name;
            }
        }

        if (tile.IsRunHistory)
        {
            yield return "runs";
            yield return "showResult";
            yield return "showDeviation";
        }

        if (tile.Kind == "icon")
        {
            yield return "glyph";
        }

        if (tile.Kind == "image")
        {
            yield return "dataUri";
            yield return "fit";
            yield return "opacity";
        }

        yield return "padding";
        yield return "borderWidth";

        if (!Document.IsCanvas)
        {
            // Where the design arranges its tiles, they have no place of their own but the columns they take.
            yield return "columnSpan";

            if (tile.Kind is "chart" or "gauge" || tile.IsVerticalBar)
            {
                yield return "height";
            }
        }
    }

    private static OverlayEditorReadingDto? ReadingOf(string? key) =>
        string.IsNullOrEmpty(key) ? null : new OverlayEditorReadingDto(OverlaySources.Canonical(key), OverlaySources.NameOf(key));

    /// <summary>The colours of the design, for somebody who wants one of them again.</summary>
    private string[] Palette() =>
    [
        .. Document.EnumerateTiles()
            .SelectMany(tile => OsdTileStyle.PartsOf(tile).Select(part => OsdTileStyle.DrawnColor(tile, part.Field)))
            .OfType<string>()
            .Select(color => color.ToUpperInvariant())
            .Where(color => color.Length != 9 || !color.EndsWith("00", StringComparison.Ordinal))
            .GroupBy(color => color)
            .OrderByDescending(color => color.Count())
            .ThenBy(color => color.Key, StringComparer.Ordinal)
            .Take(16)
            .Select(color => color.Key),
    ];

    private void SetField(OsdDesignTile tile, string name, JsonElement value)
    {
        if (!Editable(tile).Contains(name) && !OsdTileStyle.Fields.Contains(name))
        {
            throw new EditRefusedException($"The field '{name}' of this tile cannot be changed here.");
        }

        switch (name)
        {
            case "kind":
                SetKind(tile, Text(name, value));
                break;

            case "key" when tile.Kind == "chart":
                tile.Key = Text(name, value);
                break;

            case "key":
                Bind(tile, Text(name, value));
                break;

            case "runs":
                _state.SelectedRunHistoryRuns = value.ValueKind == JsonValueKind.Null ? OsdDesignDocument.DefaultRunHistoryRuns : Whole(name, value);
                break;

            case "dataUri":
                tile.DataUri = Text(name, value);
                break;

            case var _ when GroupFields.Contains(name):
                SetGroupField(tile, name, value);
                break;

            case "secondaryKey":
                if (value.ValueKind == JsonValueKind.Null)
                {
                    tile.SecondaryKey = tile.SecondaryUnit = null;
                    tile.SecondaryScale = null;
                    tile.SecondaryDigits = null;
                }
                else
                {
                    tile.SecondaryKey = SourceOf(Text(name, value)).Key;
                }

                break;

            case "valueLines":
                _state.SelectedValueLines = (int)Number(name, value);
                break;

            case "valueSize" when tile.Kind == "icon":
                _state.SelectedIconSize = Number(name, value);
                break;

            case "valueSize":
                tile.ValueSize = Number(name, value);
                break;

            case "thickness" when tile.Kind == "bar":
                _state.SelectedBarThickness = value.ValueKind == JsonValueKind.Null ? 8 : Number(name, value);
                break;

            case "thickness":
                tile.Thickness = value.ValueKind == JsonValueKind.Null ? null : Number(name, value);
                break;

            case "orientation":
                _state.SelectedBarOrientation = value.ValueKind != JsonValueKind.Null && Text(name, value) == "vertical" ? "Vertical" : "Horizontal";
                break;

            case "glyph":
                _state.SelectedIcon = OsdEditorIcon.All.FirstOrDefault(icon => icon.Glyph == Text(name, value))
                    ?? throw new EditRefusedException("The editor does not know this icon.");
                break;

            case var _ when OsdTileStyle.Fields.Contains(name):
                _state.TileStyle[name].Value = value.ValueKind == JsonValueKind.Null ? null : Text(name, value);
                break;

            default:
                SetPlain(tile, name, value);
                break;
        }
    }

    private static void SetPlain(OsdDesignTile tile, string name, JsonElement value)
    {
        var property = PlainFields[name];
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

        if (value.ValueKind == JsonValueKind.Null)
        {
            // A text that is taken away is an empty one where a design has to have one.
            property.SetValue(tile, name is "label" or "unit" or "text" ? string.Empty
                : property.PropertyType.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) is null
                    ? throw new EditRefusedException($"The field '{name}' needs a value.")
                    : null);

            return;
        }

        // Each as an object of its own type: as one expression a whole number would become a fraction.
        object typed = type == typeof(string) ? Text(name, value) : type == typeof(bool) ? Flag(name, value) : type == typeof(int) ? Whole(name, value) : (object)Number(name, value);

        property.SetValue(tile, typed);
    }

    private static int Whole(string name, JsonElement value) => Number(name, value) is var number && number == Math.Floor(number) && Math.Abs(number) < int.MaxValue
        ? (int)number
        : throw new EditRefusedException($"The field '{name}' needs a whole number.");

    private void SetKind(OsdDesignTile tile, string kind)
    {
        if (!ExchangeableKinds.Contains(kind))
        {
            throw new EditRefusedException($"A tile cannot become a tile of the kind '{kind}' here.");
        }

        tile.Kind = kind;

        // 1.x waits for somebody to choose the icon; a tile here is whole after every edit.
        if (kind == "icon" && string.IsNullOrEmpty(tile.Glyph))
        {
            _state.SelectedIcon = OsdEditorIcon.All[0];
        }
    }

    private void Bind(OsdDesignTile tile, string key)
    {
        var source = SourceOf(key);
        var before = tile.Key;

        if (source.IsText && tile.Kind != "metric")
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_282"));
        }

        _state.SelectedSource = source;

        if (tile.Key != source.Key)
        {
            throw new EditRefusedException(_state.Status);
        }

        // Some shipped designs have the key where a label would stand, for a tile that shows none.
        if (tile.Label == before)
        {
            tile.Label = source.ShortName ?? source.Name;
        }
    }

    /// <summary>
    /// What somebody chose for a tile. A sensor of this PC that a reading by its meaning stands for is that reading: 1.x writes
    /// the sensor, and the design would be one for this PC.
    /// </summary>
    private OsdTelemetrySource SourceOf(string chosen)
    {
        var key = _meanings.GetValueOrDefault(chosen, chosen);
        var source = _state.SourceView.Cast<OsdTelemetrySource>().Concat(_state.PaletteSourceView.Cast<OsdTelemetrySource>())
            .FirstOrDefault(source => source.Key == key) ?? throw new EditRefusedException($"This PC knows no reading '{OverlaySources.NameOf(key)}'.");

        return source.IsAvailable ? source : throw new EditRefusedException(string.Create(CultureInfo.InvariantCulture, $"Nothing on this PC reads '{source.Name}'."));
    }
}
