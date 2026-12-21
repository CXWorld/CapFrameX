using System;
using System.Collections.Generic;

namespace CapFrameX.ApiInterface
{
    /// <summary>
    /// Lets a repeated refusal be logged once per interval with the number held back meanwhile: a
    /// browser source or a network scanner retries every few seconds.
    /// </summary>
    public sealed class RefusalLog
    {
        private const int MaximumEntries = 256;

        private readonly long _intervalMs;
        private readonly Dictionary<string, (long LoggedMs, int Suppressed)> _entries = new Dictionary<string, (long, int)>();
        private readonly object _sync = new object();

        public RefusalLog(TimeSpan interval)
        {
            _intervalMs = (long)interval.TotalMilliseconds;
        }

        public bool ShouldLog(string key, long nowMs, out int suppressed)
        {
            lock (_sync)
            {
                if (_entries.TryGetValue(key, out var entry) && nowMs - entry.LoggedMs < _intervalMs)
                {
                    _entries[key] = (entry.LoggedMs, entry.Suppressed + 1);
                    suppressed = 0;
                    return false;
                }

                if (_entries.Count >= MaximumEntries)
                    _entries.Clear();

                suppressed = entry.Suppressed;
                _entries[key] = (nowMs, 0);
                return true;
            }
        }
    }
}
