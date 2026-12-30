using System;

namespace CapFrameX.PresentMonInterface
{
    /// <summary>Non-consuming current frame scalars over the most recent 500 ms of delivered frames.</summary>
    public sealed class OnlineFrameTelemetrySnapshot
    {
        /// <summary>
        /// How long the live values of the target stay after its last row. PresentMon holds back the rows of every
        /// program for up to 2 s when one present never ends, and delivers in waves of about a second, so the rows of a
        /// steady game arrive up to 3 s apart (measured on 2026-12-30). Another target drops the values at once.
        /// </summary>
        public static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(5);

        public DateTime TimestampUtc { get; init; }
        public string ProcessName { get; init; }
        public string Runtime { get; init; }
        public double Framerate { get; init; }
        public double Frametime { get; init; }
        public double DisplayTime { get; init; }
    }
}
