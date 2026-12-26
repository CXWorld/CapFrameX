#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CapFrameX.Service.Application.Overlay.Rows;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Overlay.Rtss;

/// <summary>What RTSS is given.</summary>
/// <param name="Text">The text with its tags.</param>
/// <param name="Objects">The graphs it speaks of.</param>
internal sealed record RtssPicture(byte[] Text, byte[] Objects);

/// <summary>
/// The rows of a design in RTSS' own language: a text with tags for colour, size and place (its SDK has a client that shows them, its readme names them).
/// </summary>
/// <remarks>
/// <para>
/// Every tag has its number in it. RTSS also has variables for them, but one set for all programs, and MSI Afterburner uses it as well.
/// </para>
/// <para>
/// The text is a layer in the corner the user chose, with his margins (RTSS 7.3.4). They are in RTSS' pixels, which its own zoom makes larger, and the font
/// is the one the user has there: nobody else can ask for either.
/// </para>
/// <para>
/// What another program shows after us, or RTSS itself, goes on below our rows, in whichever corner they are. So the last one ends without a line break: an
/// empty line would count as one of the layer.
/// </para>
/// <para>
/// What the user has set to lie behind the texts RTSS draws only where they begin at its own place. So a layer in a corner asks for it, with a little room
/// around the rows.
/// </para>
/// </remarks>
internal static class RtssText
{
    // RTSS' sizes are in percent of its font, and half of it is one it has a font of its own for. Below the line, so that they stand on it.
    private const int SmallestSize = 25;

    private const int GraphHead = 36;
    private const uint GraphSignature = 0x47523030; // 'GR00'
    private const int FlagFrameRate = 2;
    private const int FlagFrameTime = 4;
    private const int FlagBar = 8;
    private const int FlagBackground = 16;
    private const int FlagVertical = 32;

    // As in 1.x: up to 50 ms, which RTSS counts in microseconds, and 200 frames per second.
    private const float LongestMs = 50;
    private const float MostFrames = 200;

    /// <summary>The most display times that are sent for a chart.</summary>
    public const int ChartSamples = 512;

    private static readonly Encoding Ansi = CodePagesEncodingProvider.Instance.GetEncoding(0, new EncoderReplacementFallback(string.Empty), DecoderFallback.ReplacementFallback) ?? Encoding.Latin1;

    /// <summary>Writes the rows with the values of now.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="values">The values.</param>
    /// <param name="options">Size and place.</param>
    /// <param name="height">The height of the game's picture; 0 while unknown.</param>
    /// <param name="displayTimes">The display times of the last frames, the latest last: RTSS knows only when a frame was presented.</param>
    /// <param name="background">The colour behind the rows, as RTSS writes it; <c>null</c> for none.</param>
    public static RtssPicture Compose(
        OverlayRows rows, OverlayRowValues values, OverlayOptions options, int height, IReadOnlyList<float> displayTimes, string? background = null)
    {
        var scale = options.ScaleWithResolution && height > 0 ? height / 1080.0 : 1;
        var size = Math.Max(SmallestSize, (int)Math.Round(options.ZoomPercent * scale));
        var writer = new Writer(size, OverlayRowsPicture.NameLetters(rows), values, displayTimes, background);

        writer.Begin(options.Anchor, (int)Math.Round(options.MarginX * scale), (int)Math.Round(options.MarginY * scale));

        for (var index = 0; index < rows.Groups.Count; index++)
        {
            if (index > 0)
            {
                writer.Gap();
            }

            foreach (var row in rows.Groups[index])
            {
                writer.Write(row);
            }
        }

        return writer.End();
    }

    /// <summary>A text without what RTSS would take for something else, and without signs its font does not have.</summary>
    internal static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);

        foreach (var sign in text)
        {
            clean.Append(sign switch
            {
                '<' or '>' => string.Empty,
                '\u2013' or '\u2014' or '\u2212' => "-",
                '\u2018' or '\u2019' => "'",
                '\u201C' or '\u201D' => "\"",
                '\u2026' => "...",
                '\u00A0' or '\t' or '\n' or '\r' => " ",
                < ' ' => string.Empty,
                _ => sign.ToString(),
            });
        }

        return clean.ToString().Trim();
    }

    private sealed class Writer(int size, int names, OverlayRowValues values, IReadOnlyList<float> displayTimes, string? background)
    {
        // What no row may take, so that the end has its room in any case.
        private const int EndBytes = 32;

        // The numbers of the runs stand before their rows, also in a design whose rows have no names.
        private const int RunLetters = 3;

        private readonly int _small = Small(size);
        private readonly StringBuilder _row = new();
        private readonly MemoryStream _text = new();
        private readonly MemoryStream _objects = new();

        // The room between the rows and the edges of their background: half a letter beside them, and a quarter of a line above and below.
        private readonly string _side = background is null ? string.Empty : $"<S={Small(size)}> <S={size}>";
        private readonly string _line = background is null ? string.Empty : $"<S={Small(size / 2)}> ";
        private bool _isFull;
        private bool _hasRow;

        public void Begin(OverlayAnchor anchor, int x, int y)
        {
            // Places 0 to 8 are the corners, edges and the middle, row by row.
            var (place, right, down) = anchor switch
            {
                OverlayAnchor.TopCenter => (1, 0, y),
                OverlayAnchor.TopRight => (2, -x, y),
                OverlayAnchor.BottomLeft => (6, x, -y),
                OverlayAnchor.BottomRight => (8, -x, -y),
                _ => (0, x, y),
            };

            // The left and the upper margin move what is in the layer, the right and the lower one the far edges of its background. The same the other way round,
            // and both go together.
            _row.Append(CultureInfo.InvariantCulture, $"<P{place}><M={right},{down},{-right},{-down}><L0>");

            if (background is not null)
            {
                // A bar as large as the layer, and back to where it began.
                _row.Append(CultureInfo.InvariantCulture, $"<C={background}><B=0,0>\b<C>{_line}\n");
            }

            _row.Append(CultureInfo.InvariantCulture, $"<S={size}>");
            Flush();
        }

        public RtssPicture End()
        {
            _isFull = false;
            _row.Append(background is null ? "<S><C>" : $"\n{_line}<S><C>");
            Flush(0);

            return new RtssPicture(_text.ToArray(), _objects.ToArray());
        }

        /// <summary>A line of half the height.</summary>
        public void Gap()
        {
            _row.Append(CultureInfo.InvariantCulture, $"\n<S={_small}> <S={size}>");
            Flush();
        }

        public void Write(OverlayRow row)
        {
            if (_hasRow)
            {
                _row.Append('\n');
            }

            _hasRow = true;
            _row.Append(_side);

            for (var index = 0; index < row.Parts.Count; index++)
            {
                if (index > 0)
                {
                    _row.Append("  ");
                }

                switch (row.Parts[index])
                {
                    case OverlayRowText text:
                        Coloured(text.Text, text.Color);
                        break;

                    case OverlayRowReading reading:
                        Name(reading.Label, reading.LabelColor, index == 0);
                        Write(reading);
                        break;

                    case OverlayRowChart chart:
                        Name(chart.Label, chart.LabelColor, index == 0);
                        Write(chart);
                        break;

                    case OverlayRowCells cells:
                        Name(cells.Label, cells.LabelColor, index == 0);

                        foreach (var key in cells.Keys)
                        {
                            // One graph each: a graph of many values is a line of time.
                            Graph(-1, 0, (float)cells.Minimum, (float)cells.Maximum, FlagBar | FlagVertical | FlagBackground, cells.Color, [(float)(values.Number(key) ?? cells.Minimum)]);
                        }

                        break;

                    case OverlayRowRuns runs:
                        Write(runs);
                        break;
                }
            }

            _row.Append(_side);
            Flush();
        }

        private void Write(OverlayRowReading reading)
        {
            var color = values.Color(reading);
            var number = values.Write(reading.Number, out var hasUnit);

            if (reading.IsText || (!hasUnit && values.Number(reading.Number.Key) is null && number != OverlayRowValues.None))
            {
                Coloured(number, color);
                return;
            }

            // Right-aligned in the room of the largest number, so that what is behind it stands still.
            Number(number, OverlayRowsPicture.Letters(reading.Number), color);
            Unit(hasUnit ? reading.Number.Unit : string.Empty, reading.UnitColor);

            if (reading.Second is { } second)
            {
                var other = values.Write(second, out var otherHasUnit);

                Coloured(reading.Separator, color, keepsSpace: true);
                Coloured(other, color);
                Unit(otherHasUnit ? second.Unit : string.Empty, reading.UnitColor);
            }
        }

        private void Write(OverlayRowChart chart)
        {
            var high = OverlayRowsPicture.ChartLines;

            if (chart.IsFrameRate)
            {
                Graph(-OverlayRowsPicture.ChartLetters, -high, 0, MostFrames, FlagFrameRate, chart.Color, []);
            }
            else if (chart.Series != "displaytimes")
            {
                Graph(-OverlayRowsPicture.ChartLetters, -high, 0, LongestMs * 1000, FlagFrameTime, chart.Color, []);
            }
            else if (displayTimes.Count > 0)
            {
                Graph(-OverlayRowsPicture.ChartLetters, -high, 0, LongestMs, 0, chart.Color, [.. displayTimes.TakeLast(ChartSamples)]);
            }
        }

        /// <summary>The table (<c>RunHistory.h</c>), of which every line is a row.</summary>
        private void Write(OverlayRowRuns runs)
        {
            Coloured(runs.Title, runs.TitleColor);

            var number = 0;
            var letters = Math.Max(names, RunLetters);

            foreach (var line in (values.Text(runs.Key) ?? string.Empty).Split('\n').Select(line => line.Split('\t')))
            {
                switch (line)
                {
                    case ["C", .. var captions]:
                        Break();
                        Column(string.Empty, letters, runs.LabelColor);
                        Columns(captions, runs.LabelColor);
                        break;

                    case ["R", .. var numbers, var deviation, var outlier]:
                        Break();
                        Column($"{++number}", letters, runs.LabelColor);
                        Columns(numbers, outlier == "1" ? runs.OutlierColor : runs.Color);

                        if (deviation != "-")
                        {
                            Coloured($"  {deviation} %", runs.LabelColor, keepsSpace: true);
                        }

                        break;

                    case ["A", .. var result]:
                        Break();
                        Column("=", letters, runs.TitleColor);
                        Columns(result, runs.TitleColor);
                        break;
                }
            }
        }

        /// <summary>To the next line of the same row.</summary>
        private void Break() => _row.Append(_side).Append('\n').Append(_side);

        private static int Small(int size) => Math.Max(SmallestSize, (int)Math.Round(size * OverlayRowsPicture.UnitShare));

        private void Columns(IEnumerable<string> columns, OverlayRowColor color)
        {
            foreach (var column in columns)
            {
                Number(column, 8, color);
            }
        }

        private void Name(string? name, OverlayRowColor color, bool isFirst)
        {
            if (name is null)
            {
                return;
            }

            if (isFirst)
            {
                Column(name, names, color);
                return;
            }

            Coloured(name, color);
            _row.Append(' ');
        }

        // Not with a tab: RTSS counts its columns from the edge of the layer and leaves out the margin, so they do not line up where there is one.
        private void Column(string text, int letters, OverlayRowColor color) =>
            _row.Append(CultureInfo.InvariantCulture, $"<C={color.Hex}><A={letters}>{(Clean(text) is { Length: > 0 } clean ? clean : " ")}<A><C>");

        private void Coloured(string text, OverlayRowColor color, bool keepsSpace = false)
        {
            var clean = Clean(text);

            if (clean.Length > 0)
            {
                _row.Append(CultureInfo.InvariantCulture, $"<C={color.Hex}>{(keepsSpace ? $" {clean} " : clean)}<C>");
            }
        }

        private void Number(string text, int letters, OverlayRowColor color) =>
            _row.Append(CultureInfo.InvariantCulture, $"<C={color.Hex}><A=-{letters}>{Clean(text)}<A><C>");

        private void Unit(string unit, OverlayRowColor color)
        {
            if (Clean(unit) is { Length: > 0 } clean)
            {
                _row.Append(CultureInfo.InvariantCulture, $"<C={color.Hex}><S=-{_small}> {clean}<S={size}><C>");
            }
        }

        private void Graph(int width, int height, float minimum, float maximum, int flags, OverlayRowColor color, IReadOnlyList<float> data)
        {
            var bytes = GraphHead + (data.Count * sizeof(float));

            if (_objects.Length + bytes > RtssMemory.ObjectBytes)
            {
                return;
            }

            _row.Append(CultureInfo.InvariantCulture, $"<C={color.Hex}><OBJ={_objects.Length:X8}><C>");

            using var graph = new BinaryWriter(_objects, Encoding.Latin1, leaveOpen: true);
            graph.Write(GraphSignature);
            graph.Write(bytes);
            graph.Write(width);
            graph.Write(height == 0 ? -OverlayRowsPicture.ChartLines : height);
            graph.Write(1);
            graph.Write(flags);
            graph.Write(minimum);
            graph.Write(maximum);
            graph.Write(data.Count);

            foreach (var value in data)
            {
                graph.Write(float.IsFinite(value) ? value : 0);
            }
        }

        /// <summary>Adds what was written, as a whole or not at all: half a tag would be read as text.</summary>
        /// <param name="room">How many bytes stay free behind it.</param>
        private void Flush(int room = EndBytes)
        {
            var bytes = Ansi.GetBytes(_row.ToString());

            if (!_isFull && _text.Length + bytes.Length < RtssMemory.TextBytes - room)
            {
                _text.Write(bytes);
            }
            else
            {
                _isFull = true;
            }

            _row.Clear();
        }
    }
}
