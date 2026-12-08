using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Core.Frames;

/// <summary>
/// Counts what every presenting process presents, in one bucket per pass, for the statistics of
/// <see cref="ProcessActivity"/>.
/// </summary>
/// <remarks>
/// A frame source feeds it every frame it sees and closes a pass once per second. The rules are the
/// ones CapFrameX 1.x applies (<c>PresentMonProcessList</c>): presents per second and the GPU busy
/// share over the last <see cref="ActivityWindowPasses"/> completed passes, because the current one is
/// still filling and frames arrive in waves; the dominant present mode over the current and the
/// previous pass. Shared rather than written per platform, because the numbers have to mean the same
/// thing whichever source counted them. Not thread-safe: the source calls it from one thread, or
/// under its own lock.
/// </remarks>
public sealed class PresentActivityTracker
{
    /// <summary>Completed passes the rates are measured over.</summary>
    public const int ActivityWindowPasses = 3;

    /// <summary>How many recent frame times a process keeps for its sparkline.</summary>
    public const int RecentFrameTimeCount = 48;

    private readonly Dictionary<int, Entry> _entries = [];
    private long _pass;

    /// <summary>Whether the source measures GPU busy time at all.</summary>
    public bool TracksGpuBusy { get; set; } = true;

    /// <summary>Counts one frame.</summary>
    /// <param name="frame">The frame.</param>
    public void Observe(in FrameSample frame)
    {
        if (!_entries.TryGetValue(frame.ProcessId, out var entry))
        {
            entry = new Entry(_pass);
            _entries.Add(frame.ProcessId, entry);
        }

        entry.Record(_pass, frame);
    }

    /// <summary>Closes the current pass; the source calls it once per second.</summary>
    public void CompletePass() => _pass++;

    /// <summary>Forgets a process, after it exited.</summary>
    /// <param name="processId">The process.</param>
    public void Forget(int processId) => _entries.Remove(processId);

    /// <summary>Forgets every process, when the source stands down.</summary>
    public void Clear() => _entries.Clear();

    /// <summary>The processes counted so far.</summary>
    public IReadOnlyCollection<int> ProcessIds => _entries.Keys;

    /// <summary>What one process presented lately, or <c>null</c> when nothing of it was counted.</summary>
    /// <param name="processId">The process.</param>
    public ProcessActivity? Get(int processId) =>
        _entries.TryGetValue(processId, out var entry) ? entry.ToActivity(_pass, TracksGpuBusy) : null;

    private sealed class Entry
    {
        private const int Buckets = ActivityWindowPasses + 1;

        private readonly long[] _bucketPass = new long[Buckets];
        private readonly int[] _presents = new int[Buckets];
        private readonly double[] _gpuBusyMs = new double[Buckets];
        private readonly List<(string Mode, int Count)>[] _modeVotes = new List<(string, int)>[Buckets];
        private readonly double[] _recent = new double[RecentFrameTimeCount];
        private readonly long _firstPass;
        private int _recentCount;
        private int _recentNext;
        private long _lastPresentPass;
        private long _lastGeneratedPass = long.MinValue;
        private string? _presentMode;

        public Entry(long pass)
        {
            _firstPass = pass;
            _lastPresentPass = pass;

            for (var i = 0; i < Buckets; i++)
            {
                _bucketPass[i] = -1;
                _modeVotes[i] = new List<(string, int)>(2);
            }
        }

        public void Record(long pass, in FrameSample frame)
        {
            var index = (int)(pass % Buckets);

            if (_bucketPass[index] != pass)
            {
                _bucketPass[index] = pass;
                _presents[index] = 0;
                _gpuBusyMs[index] = 0;
                _modeVotes[index].Clear();
            }

            _presents[index]++;
            _gpuBusyMs[index] += frame.MsGpuBusy ?? 0;
            _lastPresentPass = pass;

            if (!string.IsNullOrEmpty(frame.PresentMode))
            {
                _presentMode = frame.PresentMode;
                Vote(_modeVotes[index], frame.PresentMode);
            }

            if (FrameTypes.IsGenerated(frame.FrameType))
            {
                _lastGeneratedPass = pass;
            }

            if (frame.MsBetweenPresents > 0 && double.IsFinite(frame.MsBetweenPresents))
            {
                _recent[_recentNext] = frame.MsBetweenPresents;
                _recentNext = (_recentNext + 1) % _recent.Length;
                _recentCount = Math.Min(_recentCount + 1, _recent.Length);
            }
        }

        public ProcessActivity ToActivity(long pass, bool tracksGpuBusy)
        {
            // Only completed passes count: the current one is still filling.
            var completed = Math.Min(ActivityWindowPasses, pass - _firstPass);
            var presents = 0;
            var gpuBusyMs = 0d;

            for (var i = 0; i < Buckets; i++)
            {
                if (_bucketPass[i] >= pass - completed && _bucketPass[i] < pass)
                {
                    presents += _presents[i];
                    gpuBusyMs += _gpuBusyMs[i];
                }
            }

            // Several swap chains of one process can add up to more than the time measured.
            double? gpuBusyShare = completed > 0 && tracksGpuBusy ? Math.Min(1.0, gpuBusyMs / (completed * 1000.0)) : null;
            var presentsPerSecond = completed > 0 ? presents / (double)completed : 0;
            var idleSeconds = (int)Math.Min(int.MaxValue, pass - _lastPresentPass);

            return new ProcessActivity(
                idleSeconds,
                presentsPerSecond,
                gpuBusyShare,
                _presentMode,
                DominantPresentMode(pass),
                _lastGeneratedPass >= pass - ActivityWindowPasses,
                RecentFrameTimes());
        }

        private double[] RecentFrameTimes()
        {
            var values = new double[_recentCount];
            var start = (_recentNext - _recentCount + _recent.Length) % _recent.Length;

            for (var i = 0; i < _recentCount; i++)
            {
                values[i] = _recent[(start + i) % _recent.Length];
            }

            return values;
        }

        // The current pass is still filling and frames arrive in waves, so the previous pass counts
        // too. A tie goes to the mode of the latest present.
        private string? DominantPresentMode(long pass)
        {
            var previous = VotesOf(pass - 1);
            var current = VotesOf(pass);
            string? dominant = null;
            var dominantCount = 0;

            Consider(previous);
            Consider(current);

            return dominant;

            void Consider(List<(string Mode, int Count)>? votes)
            {
                if (votes is null)
                {
                    return;
                }

                foreach (var vote in votes)
                {
                    var count = CountOf(previous, vote.Mode) + CountOf(current, vote.Mode);

                    if (count > dominantCount ||
                        (count == dominantCount && string.Equals(vote.Mode, _presentMode, StringComparison.Ordinal)))
                    {
                        dominant = vote.Mode;
                        dominantCount = count;
                    }
                }
            }
        }

        private List<(string Mode, int Count)>? VotesOf(long pass)
        {
            if (pass < 0)
            {
                return null;
            }

            var index = (int)(pass % Buckets);

            return _bucketPass[index] == pass ? _modeVotes[index] : null;
        }

        private static int CountOf(List<(string Mode, int Count)>? votes, string mode)
        {
            if (votes is null)
            {
                return 0;
            }

            foreach (var vote in votes)
            {
                if (string.Equals(vote.Mode, mode, StringComparison.Ordinal))
                {
                    return vote.Count;
                }
            }

            return 0;
        }

        private static void Vote(List<(string Mode, int Count)> votes, string mode)
        {
            for (var i = 0; i < votes.Count; i++)
            {
                if (string.Equals(votes[i].Mode, mode, StringComparison.Ordinal))
                {
                    votes[i] = (votes[i].Mode, votes[i].Count + 1);

                    return;
                }
            }

            votes.Add((mode, 1));
        }
    }
}
