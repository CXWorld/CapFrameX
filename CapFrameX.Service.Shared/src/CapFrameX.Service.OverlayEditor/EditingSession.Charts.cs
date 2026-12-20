using System.Text.Json;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

// Charts: their part of 1.x's inspector. What adding and taking out a line does is in the code of its window
// (OsdEditorControl.ChartLines.cs) and kept as it is there.
internal sealed partial class EditingSession
{
    /// <summary>The fields of a chart beside its lines. Not a field, which one of another file could not begin with.</summary>
    private static string[] ChartFields =>
        ["showBackground", "showBorder", "showLabels", "currentValue", "showGridLines", "chartLineWidth", "chartBorderWidth"];

    private OverlayEditorChartDto DescribeChart(OsdDesignTile chart)
    {
        var lines = chart.ChartLines ?? [];
        var room = Math.Max(1, lines.Count) < OsdDesignDocument.MaximumChartLines;

        return new OverlayEditorChartDto([.. lines.Select(Describe)], room, room && !OsdDesignDocument.IsFramerateSeries(chart.Key));

        OverlayEditorChartLineDto Describe(OsdChartLine line)
        {
            // All lines share an axis, and the first one that is no threshold is the chart's own series.
            var others = lines.Where(other => other != line).ToArray();
            var series = others.Length == 0
                ? OsdDesignDocument.ChartSeries
                : OsdDesignDocument.ChartSeries.Where(key => OsdDesignDocument.IsFramerateSeries(key) == OsdDesignDocument.IsFramerateSeries(line.Series));
            var canBeThreshold = !OsdDesignDocument.IsFramerateSeries(line.Series) && others.Any(other => !other.IsStutter);

            return new OverlayEditorChartLineDto(
                line.Series,
                line.Kind,
                line.IsStutter ? line.Factor ?? OsdChartLine.DefaultStutterFactor : null,
                line.Label ?? string.Empty,
                line.Color,
                line.Color ?? (line.IsStutter ? OsdChartLine.DefaultStutterColor : Document.Accent),
                [.. series],
                line.IsStutter || canBeThreshold ? OsdChartLine.Kinds : [OsdChartLine.ValueKind]);
        }
    }

    private OsdDesignTile EnterChart(OverlayEditOperation operation) =>
        Free(Enter(operation.Path)) is { Kind: "chart" } chart ? chart : throw new EditRefusedException("This tile is no chart.");

    private static OsdChartLine LineOf(OsdDesignTile chart, OverlayEditOperation operation) =>
        operation.Index is { } index && chart.ChartLines?.ElementAtOrDefault(index) is { } line
            ? line
            : throw new EditRefusedException("The chart has no such line.");

    private static void AddLine(OsdDesignTile chart, OverlayEditOperation operation)
    {
        var stutter = operation.Values?.TryGetValue("kind", out var kind) == true && Text("kind", kind) == OsdChartLine.StutterKind;

        // A chart without lines becomes one of its series in its colour first.
        var lines = chart.ChartLines?.ToList() ?? [new OsdChartLine { Series = chart.Key, Color = chart.Color }];

        if (lines.Count >= OsdDesignDocument.MaximumChartLines)
        {
            throw new EditRefusedException($"A chart has {OsdDesignDocument.MaximumChartLines} lines at most.");
        }

        if (stutter && OsdDesignDocument.IsFramerateSeries(chart.Key))
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_ChartLineStutterSeries"));
        }

        var line = stutter
            ? new OsdChartLine
            {
                Series = chart.Key,
                Kind = OsdChartLine.StutterKind,
                Factor = OsdChartLine.DefaultStutterFactor,
                Color = OsdChartLine.DefaultStutterColor,
            }
            : new OsdChartLine { Series = Another(chart.Key) };

        line.Label = OsdChartLine.DefaultLabel(line);
        lines.Add(line);
        chart.ChartLines = lines;

        // A series of the same unit, one the chart does not show yet where there is one.
        string Another(string main)
        {
            var (first, second) = OsdDesignDocument.IsFramerateSeries(main) ? ("framespersecond", "framerates") : ("displaytimes", "frametimes");

            return lines.Any(shown => !shown.IsStutter && shown.Series == first) ? second : first;
        }
    }

    private static void RemoveLine(OsdDesignTile chart, OsdChartLine line)
    {
        var rest = chart.ChartLines.Where(other => other != line).ToList();
        var values = rest.Where(other => !other.IsStutter).ToArray();

        if (rest.Count > 1 && values.Length > 0)
        {
            chart.ChartLines = rest;

            return;
        }

        // A chart of one line has it in its own fields, and a threshold alone is none.
        chart.ChartLines = null;

        if (values.FirstOrDefault() is { } remaining)
        {
            chart.Key = remaining.Series;
            chart.Color = remaining.Color;
        }
    }

    private static void UpdateLine(OsdChartLine line, IReadOnlyDictionary<string, JsonElement>? values)
    {
        foreach (var (name, value) in values ?? throw new EditRefusedException("The operation needs values."))
        {
            // A name nobody wrote follows the line. 1.x lets it do so too, except for a counted frame rate, whose name it
            // takes for one somebody wrote.
            var unwritten = line.Label == OsdChartLine.DefaultLabel(line);

            switch (name)
            {
                case "series":
                    line.Series = Text(name, value);
                    break;

                case "kind":
                    line.Kind = Text(name, value);
                    break;

                case "factor":
                    line.Factor = value.ValueKind == JsonValueKind.Null ? null : Number(name, value);
                    break;

                case "color":
                    line.Color = value.ValueKind == JsonValueKind.Null ? null : Text(name, value);
                    break;

                case "label":
                    // The state gives a line without a name the one it has by itself.
                    line.Label = value.ValueKind == JsonValueKind.Null ? null : Text(name, value).Trim();
                    unwritten = false;
                    break;

                default:
                    throw new EditRefusedException($"The field '{name}' of a line cannot be changed here.");
            }

            if (unwritten)
            {
                line.Label = OsdChartLine.DefaultLabel(line);
            }
        }
    }
}
