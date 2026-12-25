using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay.Rows;

/// <summary>Something of a row.</summary>
public abstract record OverlayRowPart;

/// <summary>A text that does not change.</summary>
/// <param name="Text">The text.</param>
/// <param name="Color">Its colour.</param>
public sealed record OverlayRowText(string Text, OverlayRowColor Color) : OverlayRowPart;

/// <summary>Where a number becomes a warning, as a design has it.</summary>
/// <param name="Warn">The first limit.</param>
/// <param name="Bad">The second.</param>
/// <param name="HigherIsBetter">Whether a number is good above them.</param>
/// <param name="GoodColor">The colour of a good one.</param>
/// <param name="WarnColor">The colour between the limits.</param>
/// <param name="BadColor">The colour of a bad one.</param>
public sealed record OverlayRowLimits(
    double Warn, double Bad, bool HigherIsBetter, OverlayRowColor GoodColor, OverlayRowColor WarnColor, OverlayRowColor BadColor);

/// <summary>One number of a reading, and how it is written.</summary>
/// <param name="Key">The key of the design.</param>
/// <param name="Unit">Its unit; empty without one.</param>
/// <param name="Format">A format of C, for one number.</param>
/// <param name="Scale">What it is multiplied by.</param>
/// <param name="Duration">Whether it is a number of seconds, written as a time.</param>
public sealed record OverlayRowNumber(string Key, string Unit, string Format, double Scale = 1, bool Duration = false);

/// <summary>A reading with its name.</summary>
/// <param name="Label">What the design calls it; <c>null</c> where it is plain without that.</param>
/// <param name="Number">The number.</param>
/// <param name="Second">A second one beside it, as in "9.1 / 16 GB".</param>
/// <param name="Separator">What stands between the two.</param>
/// <param name="IsText">Whether it reads a text.</param>
/// <param name="LabelColor">The colour of the name.</param>
/// <param name="Color">The colour of the number.</param>
/// <param name="UnitColor">The colour of the unit.</param>
/// <param name="Limits">Limits that give the number its colour.</param>
public sealed record OverlayRowReading(
    string? Label,
    OverlayRowNumber Number,
    OverlayRowNumber? Second,
    string Separator,
    bool IsText,
    OverlayRowColor LabelColor,
    OverlayRowColor Color,
    OverlayRowColor UnitColor,
    OverlayRowLimits? Limits) : OverlayRowPart;

/// <summary>A line of the frames.</summary>
/// <param name="Label">What the design calls it.</param>
/// <param name="Series">What it draws, in the words of the renderer.</param>
/// <param name="LabelColor">The colour of the name.</param>
/// <param name="Color">The colour of the line.</param>
public sealed record OverlayRowChart(string? Label, string Series, OverlayRowColor LabelColor, OverlayRowColor Color) : OverlayRowPart
{
    /// <summary>Whether it is in frames per second and not in milliseconds.</summary>
    public bool IsFrameRate => Series is "framerates" or "framespersecond";
}

/// <summary>Many readings of one kind, such as the load of every core: a small column each.</summary>
/// <param name="Label">What the design calls them.</param>
/// <param name="Keys">Their keys.</param>
/// <param name="Minimum">Where a column is empty.</param>
/// <param name="Maximum">Where it is full.</param>
/// <param name="LabelColor">The colour of the name.</param>
/// <param name="Color">The colour of the columns.</param>
public sealed record OverlayRowCells(
    string? Label, IReadOnlyList<string> Keys, double Minimum, double Maximum, OverlayRowColor LabelColor, OverlayRowColor Color) : OverlayRowPart;

/// <summary>The table of the run history.</summary>
/// <param name="Key">The key of its text.</param>
/// <param name="Title">What the design calls it.</param>
/// <param name="TitleColor">The colour of the title and the result.</param>
/// <param name="LabelColor">The colour of what is beside the numbers.</param>
/// <param name="Color">The colour of the numbers.</param>
/// <param name="OutlierColor">The colour of a run that does not fit the others.</param>
public sealed record OverlayRowRuns(
    string Key, string Title, OverlayRowColor TitleColor, OverlayRowColor LabelColor, OverlayRowColor Color, OverlayRowColor OutlierColor) : OverlayRowPart;

/// <summary>A row: what stands beside each other in the design.</summary>
/// <param name="Parts">Its parts, from the left.</param>
public sealed record OverlayRow(IReadOnlyList<OverlayRowPart> Parts);

/// <summary>
/// A design as rows of text, for something that draws no design: RTSS.
/// </summary>
/// <remarks>
/// <para>
/// A design is a surface with tiles on it, and what belongs together only shows there: a reading and its name are mostly two tiles, and what makes a group of
/// tiles is the picture or the coloured panel behind them. So the rows are read off the places. It knows no design by name, so it takes any
/// (<see cref="OverlayRowReader"/>).
/// </para>
/// <para>
/// The readings are those of the design, with its names, units, formats and limits, in its order. Charts stay charts, and the bars of the CPU cores
/// columns. A gauge or a bar becomes its number. Pictures, icons and backgrounds are left out, and with them the colour behind a text: one that is too dark
/// without it is made lighter.
/// </para>
/// </remarks>
/// <param name="Groups">The rows, by the groups of the design.</param>
public sealed record OverlayRows(IReadOnlyList<IReadOnlyList<OverlayRow>> Groups)
{
    /// <summary>The keys of <see cref="Groups"/>, each once.</summary>
    public IReadOnlyList<string> Keys { get; } = [.. Groups.SelectMany(group => group).SelectMany(row => row.Parts).SelectMany(KeysOf).Distinct(StringComparer.Ordinal)];

    /// <summary>Reads a design.</summary>
    /// <param name="templateJson">The renderer's template (<see cref="OverlayDesign.TemplateJson"/>).</param>
    /// <exception cref="OverlaySceneException">It is no design.</exception>
    public static OverlayRows Of(string templateJson)
    {
        ArgumentNullException.ThrowIfNull(templateJson);

        try
        {
            return JsonNode.Parse(templateJson, documentOptions: new JsonDocumentOptions { MaxDepth = 128 }) is JsonObject design && design["root"] is JsonObject root
                ? new OverlayRows(new OverlayRowReader(design["theme"] as JsonObject).Read(root))
                : throw new OverlaySceneException("This is not an overlay design.");
        }
        catch (JsonException exception)
        {
            throw new OverlaySceneException($"This is not an overlay design: {exception.Message}", exception);
        }
    }

    private static IEnumerable<string> KeysOf(OverlayRowPart part) => part switch
    {
        OverlayRowReading { Second: { } second } reading => [reading.Number.Key, second.Key],
        OverlayRowReading reading => [reading.Number.Key],
        OverlayRowCells cells => cells.Keys,
        OverlayRowRuns runs => [runs.Key],
        _ => [],
    };
}
