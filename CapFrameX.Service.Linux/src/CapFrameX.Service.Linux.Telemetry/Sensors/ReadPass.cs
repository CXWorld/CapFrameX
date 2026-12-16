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
internal sealed class ReadPass(ILinuxFileSystem fileSystem, TimeProvider time)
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

    /// <summary>A file's content as a whole number, or <c>null</c>.</summary>
    public long? Integer(string path) => Numbers.ParseInteger(Text(path));

    /// <summary>The monotonic clock, for readings that are a difference over time.</summary>
    public long Timestamp() => time.GetTimestamp();

    /// <summary>The time between two values of <see cref="Timestamp"/>.</summary>
    public TimeSpan Elapsed(long from, long to) => time.GetElapsedTime(from, to);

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
