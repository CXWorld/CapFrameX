using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Data
{
    // Read-only counterpart of the DXGI hook's render_trace_ring.h. Keep the mapping
    // alive if the game exits during capture. No sampling or polling from CapFrameX.
    internal sealed class OsdCaptureTrace : IDisposable
    {
        private const int Magic = 0x31584643;
        private const int HeaderBytes = 64;
        private const int EventBytes = 40;
        private const int Capacity = 1 << 18;
        private readonly MemoryMappedViewAccessor _view;
        private readonly int _pid;
        private readonly long _firstTicket;

        private enum EventKind : uint
        {
            Hook = 1, HookNoDraw, EntryFeed, PanelForced, PanelChart, PanelMetric, PanelRow,
            PanelOther, PanelSkipped, PanelPublish, Upload11, Upload12, Charts, Rebuild,
            DesignSubmit, DesignApply, PanelFrozen, D3D11StateBackup, D3D11StateRestore,
            VisibilityCheck, RendererSelection, D3D11Resources, ColorInfo, FrameDrain,
            MetricsCheck, DesignFeed
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TraceEvent
        {
            public long Sequence;
            public long Start;
            public long End;
            public ulong Value;
            public EventKind Kind;
            public uint ThreadId;
        }

        private OsdCaptureTrace(MemoryMappedViewAccessor view, int pid)
        {
            _view = view;
            _pid = pid;
            _firstTicket = checked(view.ReadInt64(0) + 1);
        }

        internal static OsdCaptureTrace TryAttach(int pid, ILogger logger)
        {
            MemoryMappedViewAccessor view = null;
            try
            {
                using var map = MemoryMappedFile.OpenExisting(
                    $@"Local\CapFrameX.OsdTrace.v1.{pid}", MemoryMappedFileRights.Read);
                view = map.CreateViewAccessor(0, HeaderBytes + Capacity * EventBytes, MemoryMappedFileAccess.Read);
                if (view.ReadInt32(28) != Magic || view.ReadInt32(16) != pid ||
                    view.ReadInt64(8) != Stopwatch.Frequency || view.ReadInt32(20) != Capacity ||
                    view.ReadInt32(24) != EventBytes || view.ReadInt64(0) < 0)
                    throw new InvalidDataException("Invalid OSD capture trace header.");

                var trace = new OsdCaptureTrace(view, pid);
                view = null;
                return trace;
            }
            catch (FileNotFoundException)
            {
                // Normal case: tracing disabled, a different renderer, or an older hook.
                return null;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Cannot attach OSD capture trace for PID {Pid}", pid);
                return null;
            }
            finally
            {
                view?.Dispose();
            }
        }

        // Events commit on completion and may overlap. Only accept a slot when the
        // same positive ticket brackets the entire copy (also across a ring wrap).
        private bool TryRead(long ticket, out TraceEvent entry)
        {
            long offset = HeaderBytes + ((ticket - 1) & (Capacity - 1)) * EventBytes;
            entry = default;
            if (_view.ReadInt64(offset) != ticket) return false;
            Thread.MemoryBarrier();
            _view.Read(offset, out entry);
            Thread.MemoryBarrier();
            return _view.ReadInt64(offset) == ticket && entry.Sequence == ticket &&
                entry.Start > 0 && entry.End >= entry.Start;
        }

        internal void Export(double firstFrameSeconds, long stopQpc, string directory, ILogger logger,
            string runHash = null)
        {
            try
            {
                long zero = checked((long)Math.Round(firstFrameSeconds * Stopwatch.Frequency));
                long last = _view.ReadInt64(0);
                if (last < _firstTicket || last == long.MaxValue || zero <= 0 || stopQpc < zero) return;
                long first = Math.Max(_firstTicket, last - Capacity + 1);
                long lost = first - _firstTicket;
                var events = new List<TraceEvent>((int)(last - first + 1));
                for (long ticket = first; ticket <= last; ticket++)
                {
                    if (!TryRead(ticket, out var item))
                    {
                        lost++;
                        continue;
                    }
                    if (item.End >= zero && item.Start <= stopQpc) events.Add(item);
                }

                if (lost != 0)
                    logger.LogWarning("OSD trace for PID {Pid} missing {Lost} slots since attach", _pid, lost);
                if (events.Count == 0) return;
                events.Sort((a, b) => a.Start != b.Start
                    ? a.Start.CompareTo(b.Start) : a.Sequence.CompareTo(b.Sequence));
                directory ??= Path.Combine(Path.GetTempPath(), "cfx-osd-logs");
                Directory.CreateDirectory(directory);
                string suffix = runHash is { Length: 40 } && runHash.All(char.IsAsciiHexDigit)
                    ? $"_{runHash}" : string.Empty;
                string path = Path.Combine(directory, $"cfx_trace_{_pid}_{zero}{suffix}.csv");
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(file))
                {
                    writer.WriteLine("Sequence,ThreadId,Event,Value,StartQpc,EndQpc,StartMs,DurationUs,FirstFrameQpc,QpcFrequency,LostSlots");
                    foreach (var e in events)
                    {
                        double startMs = (e.Start - zero) * 1000d / Stopwatch.Frequency;
                        double durationUs = (e.End - e.Start) * 1e6 / Stopwatch.Frequency;
                        writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"{e.Sequence},{e.ThreadId},{e.Kind},{e.Value},{e.Start},{e.End},{startMs:F6},{durationUs:F3},{zero},{Stopwatch.Frequency},{lost}"));
                    }
                }
                logger.LogInformation("Saved {Count} OSD events for PID {Pid} to {Path}", events.Count, _pid, path);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Cannot export OSD trace for PID {Pid}", _pid);
            }
        }

        public void Dispose() => _view.Dispose();
    }
}
