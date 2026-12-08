using CapFrameX.Service.Capture.Frames;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Capture.FrameSource;

/// <summary>
/// Reads PresentMon's standard output line by line: the header binds the columns, every row after
/// it becomes the presenting process' name and a <see cref="FrameSample"/>.
/// </summary>
/// <remarks>
/// The only place besides the column mapping that knows PresentMon's text. Not thread-safe: the
/// lines arrive on PresentMon's output thread, one after another.
/// </remarks>
public sealed class PresentMonOutputParser
{
    private PresentMonColumnLayout _layout = PresentMonColumnLayout.FromHeader(PresentMonKnownLayouts.WithPcLatency);
    private PresentMonFrameMapper _mapper;
    private int _application;

    /// <summary>Creates a parser that assumes the pinned build's columns until the header arrives.</summary>
    public PresentMonOutputParser()
    {
        _mapper = new PresentMonFrameMapper(_layout);
        _application = _layout.IndexOf(PresentMonColumns.Application);
    }

    /// <summary>Whether the header PresentMon wrote has been read.</summary>
    public bool HasHeader { get; private set; }

    /// <summary>The optional metrics of the current column set.</summary>
    public FrameMetrics AvailableMetrics => _mapper.AvailableMetrics;

    /// <summary>Reads one line.</summary>
    /// <param name="line">The line, without its line break.</param>
    /// <param name="processName">The executable without <c>.exe</c>, for a frame row.</param>
    /// <param name="frame">The frame, for a frame row.</param>
    /// <returns>Whether the line was a frame row.</returns>
    public bool TryParse(string? line, out string processName, out FrameSample frame)
    {
        processName = string.Empty;
        frame = default;

        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        if (line.StartsWith(PresentMonKnownLayouts.HeaderPrefix, StringComparison.Ordinal))
        {
            try
            {
                _layout = PresentMonColumnLayout.FromHeader(line);
                _mapper = new PresentMonFrameMapper(_layout);
                _application = _layout.IndexOf(PresentMonColumns.Application);
                HasHeader = true;
            }
            catch (ArgumentException)
            {
                // A header without the mandatory columns: keep reading with the previous ones.
            }

            return false;
        }

        var row = line.Split(',', _layout.ColumnCount + 1);

        if (!_mapper.TryMap(row, out frame))
        {
            return false;
        }

        var name = _application >= 0 ? row[_application].Trim() : string.Empty;
        processName = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

        return processName.Length > 0;
    }
}
