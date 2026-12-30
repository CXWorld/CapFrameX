using System.Runtime.InteropServices;

namespace CapFrameX.Service.Capture.FrameSource;

/// <summary>Asks Windows about one ETW trace session by its name, without the process that logman costs.</summary>
internal static class TraceSession
{
    private const uint Query = 0;

    private const uint Success = 0;
    private const uint AccessDenied = 5;
    private const uint MoreData = 234;

    // The longest name of a session or a log file, in characters.
    private const int MaxNameLength = 1024;

    /// <summary>Whether there is such a session.</summary>
    /// <param name="name">Its name.</param>
    public static bool Exists(string name) => Control(name, out _) is Success or AccessDenied or MoreData;

    /// <summary>The events Windows has dropped for the session so far; <c>null</c> without the session or access to it.</summary>
    /// <param name="name">Its name.</param>
    public static uint? GetLostEvents(string name) => Control(name, out var properties) == Success ? properties.EventsLost : null;

    private static uint Control(string name, out EventTraceProperties properties)
    {
        var headerSize = Marshal.SizeOf<EventTraceProperties>();
        var size = headerSize + (2 * MaxNameLength * sizeof(char));
        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            // Windows writes the names of the session and of its log file behind the structure.
            Marshal.StructureToPtr(new EventTraceProperties
            {
                WnodeBufferSize = (uint)size,
                LoggerNameOffset = (uint)headerSize,
                LogFileNameOffset = (uint)(headerSize + (MaxNameLength * sizeof(char))),
            }, buffer, false);

            var result = ControlTrace(0, name, buffer, Query);
            properties = Marshal.PtrToStructure<EventTraceProperties>(buffer);

            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")]
    private static extern uint ControlTrace(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

    /// <summary>EVENT_TRACE_PROPERTIES with its WNODE_HEADER.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct EventTraceProperties
    {
        public uint WnodeBufferSize;
        public uint ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext;
        public uint Flags;

        public uint BufferSize;
        public uint MinimumBuffers;
        public uint MaximumBuffers;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint FlushTimer;
        public uint EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset;
        public uint LoggerNameOffset;
    }
}
