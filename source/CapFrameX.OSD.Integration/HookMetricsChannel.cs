using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using CapFrameX.OSD.Interop;
using Serilog;

namespace CapFrameX.OSD.Integration
{
    /// <summary>
    /// Publishes CapFrameX's processed overlay entries (the same <c>OsdEntry</c> set the hook-free
    /// OSD renders — fps/lows/sensors/static rows) to the in-game hook through a named shared-memory
    /// block, <c>Global\CfxOsdMetricsV1</c>. The hook (in the game process) opens it read-only and
    /// feeds the entries, so the in-game OSD shows the same values as RTSS / hook-free.
    ///
    /// Layout is a fixed 32-byte header + up to <see cref="MaxEntries"/> fixed-size records (no
    /// offset math; only the first <c>EntryCount</c> records are written and read). The final
    /// four bytes of the v2 record carry the optional group color; v4 appends the per-entry text
    /// scales (group / value font size in percent); v5 adds the value display mode (380 bytes). A reader
    /// that predates v5 rejects the version and falls back to its local metrics rather than
    /// parsing misaligned records; a hook that old only exists in a game process that was
    /// injected before the app was updated. Updates use a
    /// SEQLOCK: the sequence counter is odd while writing, even when a consistent snapshot is
    /// published; the reader retries/uses-cached on an odd or changed sequence. The block carries a
    /// QPC timestamp for staleness detection. Same permissive SD (Everyone DACL + LOW integrity
    /// label) as <see cref="HookVisibilityChannel"/> so a medium/low-integrity game can open it.
    /// </summary>
    internal sealed class HookMetricsChannel : IDisposable
    {
        internal const string MapName = @"Global\CfxOsdMetricsV1";

        // ---- shared layout (MUST match the native reader in overlay_metrics_shm.cpp) ----
        internal const uint Magic = 0x31584643u; // 'C''F''X''1'
        // v2 = target PID; v4 = text scales; v5 = percentage value display mode.
        internal const uint Version = 5;
        // Raised 64 -> 256 (2026-07-28): the Enthusiast template enables one entry per core clock
        // AND per core load (plus per-thread loads where the CPU exposes them), so a 24-core CPU
        // already produced 68 entries. Publish() truncates, and GetTemplateSortOrder puts the
        // online metrics (70) and Framerate/Frametime (80) LAST — so the rows users notice first
        // were exactly the ones dropped, including the frametime graph. The reader's MAX_ENTRIES
        // must be raised in lockstep: it REJECTS a snapshot whose count exceeds its own bound.
        internal const int MaxEntries = 256;
        // header Flags bits (OffFlags). bit0 tells the hook the graph source is PresentMon (the
        // CfxOsdFrametimesV1 ring), not the hook's own local present ring.
        internal const uint FlagPresentMonGraph = 1u;
        // bit1: bits 8..15 carry the user's OSD background opacity (0..255). The hook falls back
        // to the theme defaults when the bit is absent (old publisher).
        internal const uint FlagBackgroundAlpha = 2u;
        // bit2 disables the renderer's historic numeric-value smoothing. Absence means enabled,
        // preserving the behavior of old publishers and configurations.
        internal const uint FlagDisableValueSmoothing = 4u;
        // bit3: bits 16..23 carry the overlay zoom in percent (50..200). Absence means 100 %,
        // which is what an old publisher implies for a new hook.
        internal const uint FlagZoom = 8u;
        // bit4: bits 24..31 carry the PresentMon replay-buffer baseline in 50 ms units.
        // Absence preserves the old native core's 500 ms baseline.
        internal const uint FlagReplayBuffer = 16u;
        // bit5: scale the panel and its margins with the back buffer's height over 1080 px
        // (CFX_METRICS_FLAG_RESOLUTION_SCALE). Old hooks ignore it and keep fixed pixel sizes.
        internal const uint FlagResolutionScale = 32u;
        // bit6: the classic layout's font family follows the records at OffFontFamily
        // (CFX_METRICS_FLAG_FONT_FAMILY). Publish sets it with the name; old hooks ignore both.
        internal const uint FlagFontFamily = 64u;
        // bit7: the classic layout's text style (bold text, outline) follows the font at
        // OffTextStyle (CFX_METRICS_FLAG_TEXT_STYLE). Publish sets it with every block; without it
        // the hook applies the core's default style.
        internal const uint FlagTextStyle = 128u;
        internal const int BackgroundAlphaShift = 8;
        internal const int ZoomShift = 16;
        internal const int ReplayBufferShift = 24;
        internal const int ReplayBufferUnitMs = 50;
        // header
        // v1 stored the redundant payload byte count at offset 16. v2 reuses that slot for the
        // target PID, keeping HeaderSize and every record offset binary-compatible.
        private const int OffMagic = 0, OffVersion = 4, OffSeq = 8, OffEntryCount = 12,
                          OffTargetPid = 16, OffFlags = 20, OffWriteQpc = 24;
        internal const int HeaderSize = 32;
        // record field offsets (relative to the record start) + sizes. v4 appended the two
        // text-scale fields behind the v2 group color. v5 appends the display mode;
        // every older field offset is unchanged.
        private const int RId = 0, SzId = 64, RGroup = 64, SzGroup = 64, RLabel = 128, SzLabel = 96,
                          RValueText = 224, SzValueText = 64, RUnit = 288, SzUnit = 16,
                          RValue = 304, RUpperLimit = 312, RLowerLimit = 320, RIsNumeric = 328,
                          RColor = 332, RShowGraph = 336, RDigits = 340, RHasUpper = 344,
                          RUpperColor = 348, RHasLower = 352, RLowerColor = 356, RSeparators = 360,
                          RGroupColor = 364, RGroupScale = 368, RValueScale = 372,
                          RValueDisplayMode = 376;
        internal const int RecordSize = 380;
        private const int MapSize = 131072; // > HeaderSize + MaxEntries*RecordSize (97312)
        // Behind the largest record area, so neither the record layout nor the version changes:
        // UTF-8, NUL-terminated within SzFontFamily (CFX_METRICS_FONT_FAMILY_OFFSET / _BYTES).
        internal const int OffFontFamily = 0x18000, SzFontFamily = 128;
        // u32 flags (bit0 bold, bit1 outline), u32 outlineRgba, i32 outlinePx, u32 reserved 0
        // (CFX_METRICS_TEXT_STYLE_OFFSET / _BYTES), right behind the font field.
        internal const int OffTextStyle = 0x18080, SzTextStyle = 16;
        // Style flag bit2: one byte per record index follows the style block (bit0 = the unit is
        // raised). The flag is only ever written with FlagTextStyle, whose block carries it.
        internal const uint TextStyleUnitStyles = 4u;
        internal const int OffUnitStyles = 0x18090, SzUnitStyles = 256;

        private const string Sddl = "D:(A;;GA;;;WD)S:(ML;;NW;;;LW)";
        private const uint SDDL_REVISION_1 = 1;
        private const uint PAGE_READWRITE = 0x04;
        private const uint FILE_MAP_WRITE = 0x0002;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        private readonly object _gate = new object();
        private IntPtr _mapHandle = IntPtr.Zero;
        private IntPtr _view = IntPtr.Zero;
        private int _seq;
        private int _targetPid = -1;
        // The header flags of the last snapshot: settings, not data of a process (see SetTargetPid).
        private uint _flags;
        // Last entry count we warned about, so an over-long entry set logs once per configuration
        // change instead of on every publish tick. -1 = nothing reported yet.
        private int _lastTruncationWarnCount = -1;
        // Publish encodes into these (guarded by _gate); sized for MaxEntries on first use.
        private byte[] _records = Array.Empty<byte>();
        private readonly byte[] _font = new byte[SzFontFamily];
        private readonly byte[] _style = new byte[SzTextStyle];
        private readonly byte[] _unitStyles = new byte[SzUnitStyles];
        private readonly byte[] _scratch = new byte[1024];

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public int bInheritHandle;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFileMappingW(IntPtr hFile, ref SECURITY_ATTRIBUTES sa,
            uint protect, uint maxSizeHigh, uint maxSizeLow, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr hMap, uint access, uint offHigh, uint offLow, UIntPtr bytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool UnmapViewOfFile(IntPtr view);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceCounter(out long count);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string sddl, uint revision, out IntPtr securityDescriptor, out int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr handle);

        public static HookMetricsChannel Create(int targetPid = 0)
            => Create(targetPid, MapName);

        // Allow protocol tests to use an isolated session-local section without requiring
        // SeCreateGlobalPrivilege or sharing the live application's metrics mapping.
        internal static HookMetricsChannel Create(int targetPid, string mapName)
        {
            var ch = new HookMetricsChannel();
            try
            {
                if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(Sddl, SDDL_REVISION_1, out IntPtr psd, out _))
                {
                    Log.Warning("HookOverlay: metrics SD build failed ({err}); in-game OSD uses local metrics only",
                        Marshal.GetLastWin32Error());
                    return ch;
                }
                try
                {
                    var sa = new SECURITY_ATTRIBUTES
                    {
                        nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                        lpSecurityDescriptor = psd,
                        bInheritHandle = 0
                    };
                    ch._mapHandle = CreateFileMappingW(INVALID_HANDLE_VALUE, ref sa, PAGE_READWRITE, 0, MapSize, mapName);
                    int err = Marshal.GetLastWin32Error();
                    if (ch._mapHandle == IntPtr.Zero)
                    {
                        Log.Warning("HookOverlay: CreateFileMapping('{name}') failed ({err})", mapName, err);
                        return ch;
                    }
                    ch._view = MapViewOfFile(ch._mapHandle, FILE_MAP_WRITE, 0, 0, new UIntPtr(MapSize));
                    if (ch._view == IntPtr.Zero)
                    {
                        Log.Warning("HookOverlay: MapViewOfFile failed ({err})", Marshal.GetLastWin32Error());
                        CloseHandle(ch._mapHandle); ch._mapHandle = IntPtr.Zero;
                        return ch;
                    }
                    int existingSeq = Marshal.ReadInt32(ch._view, OffSeq);
                    ch._seq = existingSeq & ~1;
                    ch._seq++; // odd => initialize the full header atomically
                    Marshal.WriteInt32(ch._view, OffSeq, ch._seq);
                    Thread.MemoryBarrier();
                    Marshal.WriteInt32(ch._view, OffMagic, unchecked((int)Magic));
                    Marshal.WriteInt32(ch._view, OffVersion, (int)Version);
                    Marshal.WriteInt32(ch._view, OffTargetPid, NormalizePid(targetPid));
                    Marshal.WriteInt32(ch._view, OffEntryCount, 0);
                    Marshal.WriteInt32(ch._view, OffFlags, 0);
                    Marshal.WriteInt64(ch._view, OffWriteQpc, 0);
                    ch._targetPid = NormalizePid(targetPid);
                    Thread.MemoryBarrier();
                    ch._seq++; // even => consistent empty snapshot ready
                    Marshal.WriteInt32(ch._view, OffSeq, ch._seq);
                    Log.Information("HookOverlay: metrics channel '{name}' created", mapName);
                }
                finally
                {
                    if (psd != IntPtr.Zero) LocalFree(psd);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "HookOverlay: could not create the metrics channel");
            }
            return ch;
        }

        /// <summary>
        /// Seqlock-publish the current entry set (truncated to <see cref="MaxEntries"/>).
        /// <paramref name="flags"/> is stamped into the header (e.g. <see cref="FlagPresentMonGraph"/>)
        /// so the hook knows which graph source to use. A non-empty <paramref name="fontFamily"/>
        /// travels in the same snapshot and sets <see cref="FlagFontFamily"/>; without one the hook
        /// keeps the classic layout on its default font. <paramref name="textStyle"/> always travels
        /// with <see cref="FlagTextStyle"/>; the default style equals the hook's own default.
        /// </summary>
        public void Publish(System.Collections.Generic.IReadOnlyList<OsdEntry> entries, uint flags, int targetPid,
            string fontFamily = null, OsdTextStyle textStyle = default)
        {
            if (entries == null) return;
            targetPid = NormalizePid(targetPid);
            flags &= ~FlagFontFamily;
            if (!string.IsNullOrWhiteSpace(fontFamily)) flags |= FlagFontFamily;
            flags |= FlagTextStyle;
            lock (_gate)
            {
                if (_view == IntPtr.Zero) return;
                int count = Math.Min(entries.Count, MaxEntries);
                // Truncation drops the TAIL of a list the template sorter deliberately ends with
                // the online metrics and Framerate/Frametime — i.e. the rows a user misses first,
                // and the frametime graph with them. Never let that happen silently again.
                if (entries.Count > MaxEntries && entries.Count != _lastTruncationWarnCount)
                {
                    _lastTruncationWarnCount = entries.Count;
                    Log.Warning("HookOverlay: {total} overlay entries exceed the metrics channel " +
                        "capacity of {max}; the last {dropped} ({names}) are not shown in the " +
                        "in-game overlay", entries.Count, MaxEntries, entries.Count - MaxEntries,
                        string.Join(", ", DroppedNames(entries)));
                }
                else if (entries.Count <= MaxEntries)
                {
                    _lastTruncationWarnCount = -1;
                }

                // The records, the font and the style are encoded before the sequence opens, into
                // buffers the channel keeps: two arrays per string and refresh (WriteStr) became none,
                // and the write window shrinks to a few block copies.
                int recordBytes = count * RecordSize;
                if (_records.Length < recordBytes) _records = new byte[MaxEntries * RecordSize];
                Array.Clear(_unitStyles);
                for (int i = 0; i < count; i++)
                {
                    EncodeRecord(_records.AsSpan(i * RecordSize, RecordSize), entries[i]);
                    _unitStyles[i] = entries[i].UnitRaised ? (byte)1 : (byte)0;
                }
                PutString(_font, 0, SzFontFamily,
                    (flags & FlagFontFamily) != 0 ? TruncateUtf8(fontFamily.Trim(), SzFontFamily - 1) : null);
                BinaryPrimitives.WriteUInt32LittleEndian(_style, textStyle.Flags | TextStyleUnitStyles);
                BinaryPrimitives.WriteUInt32LittleEndian(_style.AsSpan(4), textStyle.OutlineRgba);
                BinaryPrimitives.WriteInt32LittleEndian(_style.AsSpan(8), textStyle.OutlinePx);
                BinaryPrimitives.WriteUInt32LittleEndian(_style.AsSpan(12), 0);

                _seq++; // odd => write in progress
                Marshal.WriteInt32(_view, OffSeq, _seq);
                Thread.MemoryBarrier();

                QueryPerformanceCounter(out long qpc);
                Marshal.WriteInt64(_view, OffWriteQpc, qpc);
                Marshal.WriteInt32(_view, OffFlags, unchecked((int)flags));
                Marshal.WriteInt32(_view, OffEntryCount, count);
                Marshal.WriteInt32(_view, OffTargetPid, targetPid);
                _targetPid = targetPid;
                _flags = flags;
                if (recordBytes > 0) Marshal.Copy(_records, 0, IntPtr.Add(_view, HeaderSize), recordBytes);
                Marshal.Copy(_font, 0, IntPtr.Add(_view, OffFontFamily), SzFontFamily);
                Marshal.Copy(_style, 0, IntPtr.Add(_view, OffTextStyle), SzTextStyle);
                Marshal.Copy(_unitStyles, 0, IntPtr.Add(_view, OffUnitStyles), SzUnitStyles);

                Thread.MemoryBarrier();
                _seq++; // even => consistent snapshot ready
                Marshal.WriteInt32(_view, OffSeq, _seq);
            }
        }

        public void SetTargetPid(int targetPid)
        {
            targetPid = NormalizePid(targetPid);
            lock (_gate)
            {
                if (_view == IntPtr.Zero || targetPid == _targetPid) return;

                _seq++; // odd => write in progress
                Marshal.WriteInt32(_view, OffSeq, _seq);
                Thread.MemoryBarrier();

                // Never leave the previous process' entries addressable under a new PID. The flags
                // stay: they carry settings (graph source, zoom, replay buffer, opacity), and a hook
                // that reads flags 0 switches to its own presents, which clears its charts, and to
                // 100 % zoom until the next snapshot.
                Marshal.WriteInt32(_view, OffTargetPid, targetPid);
                Marshal.WriteInt32(_view, OffEntryCount, 0);
                Marshal.WriteInt32(_view, OffFlags, unchecked((int)_flags));
                Marshal.WriteInt64(_view, OffWriteQpc, 0);
                _targetPid = targetPid;

                Thread.MemoryBarrier();
                _seq++; // even => consistent empty snapshot ready
                Marshal.WriteInt32(_view, OffSeq, _seq);
            }
        }

        private static int NormalizePid(int targetPid) => targetPid > 0 ? targetPid : 0;

        // Identifiers past the capacity, capped so a pathological config can't produce a
        // multi-kilobyte log line.
        private static System.Collections.Generic.IEnumerable<string> DroppedNames(
            System.Collections.Generic.IReadOnlyList<OsdEntry> entries)
        {
            const int maxNames = 12;
            for (int i = MaxEntries; i < entries.Count && i < MaxEntries + maxNames; i++)
                yield return entries[i].Identifier ?? "?";
            if (entries.Count > MaxEntries + maxNames) yield return "…";
        }

        // One record as the native reader expects it (overlay_metrics_shm.cpp); every byte of it is
        // a field, so the whole record is written.
        private void EncodeRecord(Span<byte> rec, OsdEntry e)
        {
            PutString(rec, RId, SzId, e.Identifier);
            PutString(rec, RGroup, SzGroup, e.Group);
            PutString(rec, RLabel, SzLabel, e.Label);
            PutString(rec, RValueText, SzValueText, e.ValueText);
            PutString(rec, RUnit, SzUnit, e.Unit);
            BinaryPrimitives.WriteInt64LittleEndian(rec.Slice(RValue), BitConverter.DoubleToInt64Bits(e.Value));
            BinaryPrimitives.WriteInt64LittleEndian(rec.Slice(RUpperLimit), BitConverter.DoubleToInt64Bits(e.UpperLimit));
            BinaryPrimitives.WriteInt64LittleEndian(rec.Slice(RLowerLimit), BitConverter.DoubleToInt64Bits(e.LowerLimit));
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RIsNumeric), e.IsNumeric ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RColor), unchecked((int)e.Color));
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RShowGraph),
                e.GraphOnly ? 2 : e.ShowGraph ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RDigits), e.Digits);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RHasUpper), e.HasUpper ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RUpperColor), unchecked((int)e.UpperColor));
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RHasLower), e.HasLower ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RLowerColor), unchecked((int)e.LowerColor));
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RSeparators), e.Separators);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RGroupColor), unchecked((int)e.GroupColor));
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RGroupScale), e.GroupScalePercent);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RValueScale), e.ValueScalePercent);
            BinaryPrimitives.WriteInt32LittleEndian(rec.Slice(RValueDisplayMode), (int)e.ValueDisplayMode);
        }

        // The field zeroed (NUL terminator and a clean tail), then the UTF-8 bytes cut to size - 1
        // at a byte boundary, as WriteStr wrote them before.
        private void PutString(Span<byte> target, int offset, int size, string s)
        {
            Span<byte> field = target.Slice(offset, size);
            field.Clear();
            if (string.IsNullOrEmpty(s)) return;
            int maximum = Encoding.UTF8.GetMaxByteCount(s.Length);
            byte[] scratch = maximum <= _scratch.Length ? _scratch : new byte[maximum];
            int length = Encoding.UTF8.GetBytes(s, 0, s.Length, scratch, 0);
            scratch.AsSpan(0, Math.Min(length, size - 1)).CopyTo(field);
        }

        // WriteStr cuts at a byte boundary; a font name must not end in half a UTF-8 sequence,
        // or the hook would ask DirectWrite for a family with a replacement character.
        internal static string TruncateUtf8(string s, int maxBytes)
        {
            if (Encoding.UTF8.GetByteCount(s) <= maxBytes) return s;
            var builder = new StringBuilder();
            int bytes = 0;
            foreach (var rune in s.EnumerateRunes())
            {
                bytes += rune.Utf8SequenceLength;
                if (bytes > maxBytes) break;
                builder.Append(rune.ToString());
            }
            return builder.ToString();
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_view != IntPtr.Zero)
                {
                    _seq++;
                    Marshal.WriteInt32(_view, OffSeq, _seq);
                    Thread.MemoryBarrier();
                    Marshal.WriteInt32(_view, OffTargetPid, 0);
                    Marshal.WriteInt32(_view, OffEntryCount, 0);
                    Marshal.WriteInt32(_view, OffFlags, 0);
                    Marshal.WriteInt64(_view, OffWriteQpc, 0);
                    Thread.MemoryBarrier();
                    _seq++;
                    Marshal.WriteInt32(_view, OffSeq, _seq);
                    _targetPid = 0;
                }
                if (_view != IntPtr.Zero) { UnmapViewOfFile(_view); _view = IntPtr.Zero; }
                if (_mapHandle != IntPtr.Zero) { CloseHandle(_mapHandle); _mapHandle = IntPtr.Zero; }
            }
        }
    }
}
