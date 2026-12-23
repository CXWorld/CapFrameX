#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// How a game reaches the display, by most of its pictures in this second and the one before: 1.9's rule (its process list's
/// <c>DominantPresentMode</c>). One picture that differs does not decide, since they come in waves; of two alike the latest does.
/// </summary>
internal sealed class DominantPresentMode
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Counts> _modes = new(StringComparer.Ordinal);
    private long _second;
    private long _order;

    /// <summary>Takes a picture.</summary>
    /// <param name="mode">PresentMon's name for its way.</param>
    /// <param name="timeInSeconds">When it began, on the clock of the frames.</param>
    public void Observe(string? mode, double timeInSeconds)
    {
        if (string.IsNullOrEmpty(mode) || !double.IsFinite(timeInSeconds))
        {
            return;
        }

        lock (_gate)
        {
            Move((long)timeInSeconds);

            // Found by value: the parser makes a new string for every row, and this keeps the first of them.
            _modes.TryGetValue(mode, out var counts);
            counts.Now++;
            counts.Order = ++_order;
            _modes[mode] = counts;
        }
    }

    /// <summary>The way of most pictures; <c>null</c> where none came lately.</summary>
    /// <param name="nowInSeconds">The time on the same clock.</param>
    public string? At(double nowInSeconds)
    {
        lock (_gate)
        {
            // PresentMon's frames are behind by up to a second or two.
            if (nowInSeconds - _second > 4)
            {
                return null;
            }

            string? most = null;
            var best = default(Counts);

            foreach (var (mode, counts) in _modes)
            {
                if (counts.All > 0 && (counts.All, counts.Order).CompareTo((best.All, best.Order)) > 0)
                {
                    (most, best) = (mode, counts);
                }
            }

            return most;
        }
    }

    /// <summary>Another game.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _modes.Clear();
            _second = 0;
        }
    }

    private void Move(long second)
    {
        if (second <= _second)
        {
            return;
        }

        var next = second == _second + 1;
        _second = second;

        foreach (var mode in _modes.Keys)
        {
            var counts = _modes[mode];
            _modes[mode] = counts with { Before = next ? counts.Now : 0, Now = 0 };
        }
    }

    private record struct Counts(int Now, int Before, long Order)
    {
        public readonly int All => Now + Before;
    }
}
