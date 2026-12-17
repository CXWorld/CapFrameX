namespace CapFrameX.Service.Linux.Telemetry.Sensors;

/// <summary>
/// What the slow files held when they were last read, and when that was. Owned by the source for
/// its whole life, so a file that is read once every few seconds is not read again by every pass.
/// </summary>
internal sealed class KeptTexts
{
    private readonly Dictionary<string, (string? Text, long ReadAt)> _texts = new(StringComparer.Ordinal);

    /// <summary>The text a file held at its last read, and the clock's timestamp of that read.</summary>
    public bool TryGet(string path, out string? text, out long readAt)
    {
        if (_texts.TryGetValue(path, out var found))
        {
            (text, readAt) = found;
            return true;
        }

        text = null;
        readAt = 0;
        return false;
    }

    /// <summary>Keeps what a read found; <c>null</c> for a read that failed, which is not repeated earlier either.</summary>
    public void Set(string path, string? text, long readAt) => _texts[path] = (text, readAt);

    /// <summary>Forgets every text, so the next pass reads every file.</summary>
    public void Clear() => _texts.Clear();
}
