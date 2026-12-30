using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CapFrameX.Capture.Contracts;

namespace CapFrameX.Test.Mocks
{
    /// <summary>
    /// Takes the place of PresentMon behind <see cref="ICaptureService"/> and delivers a game's rows as the real one
    /// does, on a clock of its own: ten seconds of a game take a test some milliseconds, and always the same way.
    /// <para>
    /// The rows are those of <see cref="MockCaptureService"/>. This class decides when they arrive, which is what a
    /// consumer cannot see in the rows themselves (CX-PresentMon 2.6.1, measured on 2026-12-30 with vkcube at 60 fps):
    /// </para>
    /// <list type="bullet">
    /// <item>They come in waves, at most 1.1 s apart while nothing disturbs PresentMon.</item>
    /// <item>A present whose end PresentMon never sees (<see cref="HangPresent"/>), of any program, holds back every
    /// present behind it, until one completes that started more than 2 s later. The rows then arrive at once, 2 to
    /// 3 s after the last ones. No frame is missing, and their times show a steady game.</item>
    /// <item>A game that presents nothing (<see cref="PauseGame"/>) sends no rows either. Only the frame time of its
    /// next row tells this from the case above.</item>
    /// </list>
    /// </summary>
    public sealed class PresentMonSimulation : IDisposable
    {
        /// <summary>PresentMon's mDeferralTimeLimit.</summary>
        public static readonly TimeSpan DeferralLimit = TimeSpan.FromSeconds(2);

        private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

        private readonly Queue<Present> _written = new Queue<Present>();
        private readonly List<TimeSpan> _hangingPresents = new List<TimeSpan>();
        private readonly List<Present> _delivered = new List<Present>();
        private TimeSpan _nextWave;
        private TimeSpan _lastPresent;
        private bool _paused;

        public PresentMonSimulation(string gameName = "game", int gameProcessId = 42)
        {
            GameName = gameName;
            GameProcessId = gameProcessId;
            _nextWave = WaveInterval;
            Mock.EmissionIntervalMs = 0;
            Mock.StartCaptureService(null);
        }

        private MockCaptureService Mock { get; } = new MockCaptureService(seed: 42);

        /// <summary>What the application gets instead of <c>PresentMonCaptureService</c>.</summary>
        public ICaptureService CaptureService => Mock;

        public SimulatedClock Clock { get; } = new SimulatedClock();

        public string GameName { get; }

        public int GameProcessId { get; }

        /// <summary>The frame time of the game from now on, in milliseconds.</summary>
        public double Frametime { get; set; } = 1000d / 60;

        public TimeSpan WaveInterval { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>The rows delivered so far, in order.</summary>
        public IReadOnlyList<Present> Delivered => _delivered;

        /// <summary>The presents of the game whose rows PresentMon still holds back.</summary>
        public int HeldBack => _written.Count;

        /// <summary>A program ends or freezes in the middle of a present: PresentMon never sees its end.</summary>
        public void HangPresent() => _hangingPresents.Add(Clock.Elapsed);

        public void PauseGame() => _paused = true;

        public void ResumeGame() => _paused = false;

        /// <summary>
        /// Lets the time pass in steps of 100 ms, the interval of PresentMon's output thread.
        /// <paramref name="afterStep"/> gets the time since the start after each of them.
        /// </summary>
        public void Run(TimeSpan duration, Action<TimeSpan> afterStep = null)
        {
            for (var end = Clock.Elapsed + duration; Clock.Elapsed < end;)
            {
                Clock.Advance(Step);
                Render();
                if (Clock.Elapsed >= _nextWave)
                {
                    _nextWave += WaveInterval;
                    DeliverWave();
                }
                afterStep?.Invoke(Clock.Elapsed);
            }
        }

        // The game presents up to now. The first frame after a pause is as long as the pause.
        private void Render()
        {
            if (_paused)
                return;
            var frametime = TimeSpan.FromMilliseconds(Frametime);
            if (Clock.Elapsed - _lastPresent > Step + frametime)
                Add(Clock.Elapsed);
            while (_lastPresent + frametime <= Clock.Elapsed)
                Add(_lastPresent + frametime);

            void Add(TimeSpan time)
            {
                _written.Enqueue(new Present(time, (time - _lastPresent).TotalMilliseconds));
                _lastPresent = time;
            }
        }

        private void DeliverWave()
        {
            // A hanging present is given up once one completes that started more than the limit after it.
            if (_written.Count > 0)
            {
                var newest = _written.Last().Time;
                _hangingPresents.RemoveAll(hanging => newest - hanging > DeferralLimit);
            }
            var limit = _hangingPresents.Count > 0 ? _hangingPresents.Min() : TimeSpan.MaxValue;
            while (_written.Count > 0 && _written.Peek().Time <= limit)
            {
                var present = _written.Dequeue();
                _delivered.Add(present with { Arrival = Clock.Elapsed });
                Mock.EmitCustomFrame(GameName + ".exe", GameProcessId, present.Frametime, present.Frametime,
                    cpuBusy: present.Frametime / 4, gpuBusy: present.Frametime / 2);
            }
        }

        public void Dispose() => Mock.Dispose();

        /// <summary>A present of the game: its time since the start, its frame time in ms, and when its row arrived.</summary>
        public sealed record Present(TimeSpan Time, double Frametime)
        {
            public TimeSpan Arrival { get; init; }
        }
    }

    /// <summary>A clock that only moves when a test moves it.</summary>
    public sealed class SimulatedClock : TimeProvider
    {
        private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        // Read by the threads of the services under test.
        private long _ticks;

        public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));

        public DateTime UtcNow => GetUtcNow().UtcDateTime;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;

        public override DateTimeOffset GetUtcNow() => Start + Elapsed;

        public void Advance(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);
    }
}
