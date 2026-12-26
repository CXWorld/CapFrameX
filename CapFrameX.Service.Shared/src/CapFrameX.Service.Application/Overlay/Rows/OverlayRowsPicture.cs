using System.Text.Json.Nodes;

namespace CapFrameX.Service.Application.Overlay.Rows;

/// <summary>
/// The rows of a design as a design, for a preview: what is not in the rows is not in the picture either.
/// </summary>
/// <remarks>
/// RTSS draws with the font and the spaces the user has set there, which nobody else knows. So this shows what is written and in which order and colour,
/// and not to the pixel where.
/// </remarks>
public static class OverlayRowsPicture
{
    // All letters are equally wide in this font, like in the one RTSS comes with, so that the places can be worked out.
    private const string Font = "Consolas";
    private const double Size = 18;
    private const double Letter = Size * 0.55;
    private const double Line = 24;
    private const double Between = 8;

    // About as long as the name of a graphics card. What is behind a name follows it closely in RTSS.
    private const int TextLetters = 17;

    /// <summary>What a chart is wide and high, in letters and lines; RTSS gets the same.</summary>
    public const int ChartLetters = 32;

    /// <summary>The height of a chart in lines.</summary>
    public const int ChartLines = 2;

    /// <summary>How much smaller a unit is than its number: half, the size RTSS has a font of its own for.</summary>
    public const double UnitShare = 0.5;

    /// <summary>The template of the picture.</summary>
    /// <param name="rows">The rows.</param>
    public static string Of(OverlayRows rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var children = new JsonArray();
        var values = NameLetters(rows) * Letter;
        var (y, width) = (0.0, 0.0);

        foreach (var group in rows.Groups)
        {
            y += y > 0 ? Between : 0;

            foreach (var row in group)
            {
                var (x, high) = (0.0, Line);

                foreach (var part in row.Parts)
                {
                    x += x > 0 ? 2 * Letter : 0;

                    switch (part)
                    {
                        case OverlayRowText text:
                            x = Write(children, text.Text, text.Color, x, y);
                            break;

                        case OverlayRowReading reading:
                            if (reading.Label is { } label)
                            {
                                // The first name of a row makes a column with those of the others.
                                x = x == 0 ? Math.Max(values, Write(children, label, reading.LabelColor, x, y) + Letter) : Write(children, label, reading.LabelColor, x, y) + Letter;
                            }

                            x = Write(children, reading, x, y);
                            break;

                        case OverlayRowChart chart:
                            x = chart.Label is { } named ? Math.Max(values, Write(children, named, chart.LabelColor, x, y) + Letter) : x;
                            Place(children, x, y, ChartLetters * Letter, ChartLines * Line, new JsonObject
                            {
                                ["type"] = "chart",
                                ["title"] = string.Empty,
                                ["series"] = chart.Series,
                                ["unit"] = chart.IsFrameRate ? "FPS" : "ms",
                                ["width"] = ChartLetters * Letter,
                                ["height"] = ChartLines * Line,
                                ["color"] = Hex(chart.Color),
                                ["showBackground"] = false,
                                ["showBorder"] = false,
                                ["showLabels"] = false,
                            });
                            (x, high) = (x + (ChartLetters * Letter), ChartLines * Line);
                            break;

                        case OverlayRowCells cells:
                            x = cells.Label is { } of ? Math.Max(values, Write(children, of, cells.LabelColor, x, y) + Letter) : x;

                            foreach (var key in cells.Keys)
                            {
                                Place(children, x, y, Letter - 2, ChartLines * Line, new JsonObject
                                {
                                    ["type"] = "bar",
                                    ["key"] = key,
                                    ["orientation"] = "vertical",
                                    ["min"] = cells.Minimum,
                                    ["max"] = cells.Maximum,
                                    ["width"] = Letter - 2,
                                    ["height"] = (ChartLines * Line) - 4,
                                    ["showValue"] = false,
                                    ["color"] = Hex(cells.Color),
                                });
                                x += Letter;
                            }

                            high = ChartLines * Line;
                            break;

                        case OverlayRowRuns runs:
                            var (wide, tall) = (44 * Letter, 10 * Line);
                            Place(children, x, y, wide, tall, new JsonObject
                            {
                                ["type"] = "runHistory",
                                ["key"] = runs.Key,
                                ["title"] = runs.Title,
                                ["width"] = wide,
                                ["height"] = tall,
                                ["size"] = Size,
                                ["runs"] = 5,
                                ["titleColor"] = Hex(runs.TitleColor),
                                ["color"] = Hex(runs.TitleColor),
                                ["labelColor"] = Hex(runs.LabelColor),
                                ["valueColor"] = Hex(runs.Color),
                                ["outlierColor"] = Hex(runs.OutlierColor),
                            });
                            (x, high) = (x + wide, tall);
                            break;
                    }
                }

                width = Math.Max(width, x);
                y += high;
            }
        }

        return new JsonObject
        {
            ["version"] = 1,
            ["name"] = "rows",
            ["theme"] = new JsonObject { ["fontFamily"] = Font, ["fontSize"] = Size, ["pad"] = 0, ["gap"] = 0 },
            ["root"] = new JsonObject
            {
                ["type"] = "panel",
                ["layout"] = "canvas",
                ["background"] = false,
                ["padding"] = 0,
                ["width"] = Math.Ceiling(width) + 1,
                ["height"] = Math.Ceiling(Math.Max(y, Line)),
                ["children"] = children,
            },
        }.ToJsonString();
    }

    /// <summary>How long the longest name at the beginning of a row is, in letters, with the space behind it: where the numbers of the rows begin.</summary>
    /// <param name="rows">The rows.</param>
    public static int NameLetters(OverlayRows rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        return rows.Groups.SelectMany(group => group)
            .Select(row => row.Parts[0] switch
            {
                OverlayRowReading { Label: { } label } => label.Length + 1,
                OverlayRowChart { Label: { } label } => label.Length + 1,
                OverlayRowCells { Label: { } label } => label.Length + 1,
                _ => 0,
            })
            .DefaultIfEmpty(0)
            .Max();
    }

    /// <summary>How many letters a number takes at most, so that those behind it do not move.</summary>
    /// <param name="number">The number.</param>
    public static int Letters(OverlayRowNumber number)
    {
        ArgumentNullException.ThrowIfNull(number);

        var digits = OverlayRowValues.Digits(number.Format);

        var whole = number.Unit switch
        {
            "MHz" or "RPM" or "MB" => 4,
            "GHz" => 1,
            "ms" or "GB" => 2,
            _ => 3,
        };

        return number.Duration ? 7 : whole + (digits > 0 ? digits + 1 : 0);
    }

    private static double Write(JsonArray children, OverlayRowReading reading, double x, double y)
    {
        var unit = Unit(reading.Number) + (reading.Second is { } second ? (reading.Separator.Length * Letter) + (Letters(second) * Letter) + Unit(second) : 0);
        var width = reading.IsText ? TextLetters * Letter : (Letters(reading.Number) * Letter) + unit;
        var metric = new JsonObject
        {
            ["type"] = "metric",
            ["key"] = reading.Number.Key,
            ["label"] = string.Empty,
            ["labelPosition"] = "none",
            ["unit"] = reading.Number.Unit,
            ["format"] = reading.Number.Format,
            ["valueScale"] = reading.Number.Scale,
            ["valueFormat"] = reading.Number.Duration ? "duration" : "number",
            ["size"] = Size,
            ["valueSize"] = Size,
            ["unitSize"] = Size * UnitShare,
            ["width"] = width,
            ["align"] = reading.IsText ? "left" : "right",
            ["unitColor"] = Hex(reading.UnitColor),
        };

        if (reading.Second is { } other)
        {
            metric["secondaryKey"] = other.Key;
            metric["secondaryUnit"] = other.Unit;
            metric["secondaryScale"] = other.Scale;
            metric["secondaryDigits"] = OverlayRowValues.Digits(other.Format);
            metric["separator"] = reading.Separator;
        }

        if (reading.Limits is { } limits)
        {
            metric["thresholds"] = new JsonObject { ["warn"] = limits.Warn, ["bad"] = limits.Bad, ["higherIsBetter"] = limits.HigherIsBetter };
        }
        else
        {
            metric["valueColor"] = Hex(reading.Color);
        }

        Place(children, x, y, width, Line, metric);

        return x + width;

        static double Unit(OverlayRowNumber number) => number.Unit.Length > 0 ? (number.Unit.Length + 1) * Letter * UnitShare : 0;
    }

    private static double Write(JsonArray children, string text, OverlayRowColor color, double x, double y)
    {
        var width = (text.Length * Letter) + 1;

        Place(children, x, y, width, Line, new JsonObject { ["type"] = "text", ["text"] = text, ["size"] = Size, ["weight"] = "normal", ["color"] = Hex(color) });

        return x + width - 1;
    }

    private static void Place(JsonArray children, double x, double y, double width, double height, JsonObject widget)
    {
        (widget["x"], widget["y"], widget["frameWidth"], widget["frameHeight"]) = (Math.Round(x, 2), Math.Round(y, 2), Math.Round(width, 2), Math.Round(height, 2));
        children.Add(widget);
    }

    private static string Hex(OverlayRowColor color) => $"#{color.Hex}FF";
}
