using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Telemetry.Sensors;

/// <summary>
/// One read of the requested sensors: the files it has read so far, so no file is read twice.
/// </summary>
/// <remarks>
/// <para>
/// Sensors share files. Every CPU load comes from <c>/proc/stat</c>, the highest clock of a
/// processor reads the files its per-core clocks read, and "RAM Used" and "RAM Available" are two
/// lines of <c>/proc/meminfo</c>. Through the pass each of these files is read once per
/// <c>ReadAsync</c>, and all sensors of one read see the same moment.
/// </para>
/// <para>
/// A file is read when the first sensor asks for it, never ahead of that: the pass is also what
/// keeps the read to the files behind the requested ids.
/// </para>
/// </remarks>
/// <param name="fileSystem">The machine's files.</param>
/// <param name="time">The clock.</param>
/// <param name="kept">The texts of slow files, which outlive a pass; without them every file is read in every pass.</param>
internal sealed class ReadPass(ILinuxFileSystem fileSystem, TimeProvider time, KeptTexts? kept = null)
{
    private readonly Dictionary<string, string?> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<object, object?> _results = new(ReferenceEqualityComparer.Instance);

    /// <summary>A file's content, or <c>null</c> when it could not be read.</summary>
    public string? Text(string path)
    {
        if (!_texts.TryGetValue(path, out var text))
        {
            text = fileSystem.ReadText(path) is { IsOk: true } read ? read.Text : null;
            _texts[path] = text;
        }

        return text;
    }

    /// <summary>
    /// A file's content, read at most once per <paramref name="interval"/>: in between the pass
    /// hands out what the last read found.
    /// </summary>
    /// <remarks>
    /// For the files that are slow or have side effects - a fan behind an embedded controller
    /// takes milliseconds, a drive's temperature is a command to the drive - and whose values
    /// change in seconds anyway (see <see cref="ReadIntervals"/>).
    /// </remarks>
    /// <param name="path">The file.</param>
    /// <param name="interval">How long a read stands; <c>null</c> reads in every pass.</param>
    public string? Text(string path, TimeSpan? interval)
    {
        if (interval is not { } wait || kept is null)
        {
            return Text(path);
        }

        if (_texts.TryGetValue(path, out var text))
        {
            return text;
        }

        var now = time.GetTimestamp();

        if (!kept.TryGet(path, out text, out var readAt) || time.GetElapsedTime(readAt, now) >= wait)
        {
            text = fileSystem.ReadText(path) is { IsOk: true } read ? read.Text : null;
            kept.Set(path, text, now);
        }

        _texts[path] = text;

        return text;
    }

    /// <summary>A file's content as a whole number, or <c>null</c>.</summary>
    public long? Integer(string path) => Numbers.ParseInteger(Text(path));

    /// <summary>A file's content as a whole number, read at most once per <paramref name="interval"/>.</summary>
    public long? Integer(string path, TimeSpan? interval) => Numbers.ParseInteger(Text(path, interval));

    /// <summary>The names in a directory, in no particular order; empty when it cannot be listed.</summary>
    public IReadOnlyList<string> List(string path) => fileSystem.ListDirectory(path);

    /// <summary>Where a symbolic link points, as the link stores it, or <c>null</c>.</summary>
    public string? Link(string path) => fileSystem.ReadLink(path);

    /// <summary>The monotonic clock, for readings that are a difference over time.</summary>
    public long Timestamp() => time.GetTimestamp();

    /// <summary>The time between two values of <see cref="Timestamp"/>.</summary>
    public TimeSpan Elapsed(long from, long to) => time.GetElapsedTime(from, to);

    /// <summary>The wall clock, for times a library reports since the Unix epoch.</summary>
    public DateTimeOffset UtcNow() => time.GetUtcNow();

    /// <summary>
    /// A result several sensors share - the parsed <c>/proc/stat</c>, the power of an energy
    /// counter - computed by the first that asks and handed to the others.
    /// </summary>
    /// <param name="owner">Who computes it; one result per owner and pass.</param>
    /// <param name="compute">Computes it.</param>
    public T Once<T>(object owner, Func<ReadPass, T> compute)
    {
        if (_results.TryGetValue(owner, out var existing))
        {
            return (T)existing!;
        }

        var result = compute(this);
        _results[owner] = result;

        return result;
    }
}
