using Swan;
using Swan.Threading;
using System;
using System.Reflection;

namespace CapFrameX.Remote
{
    /// <summary>
    /// Stops the timer with which Swan, the library below EmbedIO, writes console output.
    /// </summary>
    /// <remarks>
    /// The first message the web server logs runs the static constructor of <see cref="Terminal"/>.
    /// It starts a timer that looks every 15 ms for text to write to the console, for the rest of the
    /// process and also in an app without a console, where the queue stays empty. That cost about 1 %
    /// of a CPU core, a third to a half of what the idle app used (measured on 2026-12-27). Swan has no
    /// switch for it, so the private field is read by reflection; without the field, everything keeps
    /// working and the timer runs on.
    /// </remarks>
    public static class SwanConsoleTimer
    {
        internal const string TimerFieldName = "DequeueOutputTimer";

        /// <summary>
        /// Stops the timer, unless the process has a console: Swan then queues its log for it, and only
        /// the timer empties that queue. Never throws.
        /// </summary>
        /// <returns>Whether the timer is stopped.</returns>
        public static bool Stop()
        {
            try
            {
                return Stop(Terminal.IsConsolePresent);
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static bool Stop(bool isConsolePresent)
        {
            if (isConsolePresent)
                return false;

            var timer = Find();
            // A callback that runs right now re-arms the timer with its period, which Pause sets to
            // infinite first.
            timer?.Pause();
            return timer != null;
        }

        /// <summary>Reading the field runs the static constructor, so the timer exists afterwards.</summary>
        internal static ExclusiveTimer Find()
            => typeof(Terminal).GetField(TimerFieldName, BindingFlags.NonPublic | BindingFlags.Static)
                ?.GetValue(null) as ExclusiveTimer;
    }
}
