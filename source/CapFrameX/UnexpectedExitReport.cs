using Serilog;
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;

namespace CapFrameX
{
    /// <summary>
    /// Writes to the log how the previous session ended when it left its <see cref="SessionMarker"/>
    /// behind: the crash, the hang or the failure of Windows that the Windows event log recorded for
    /// it. A native crash or a stack overflow end CapFrameX without the crash dialog and without a
    /// line in its log, and only the event log names the module and the exception code.
    /// </summary>
    public static class UnexpectedExitReport
    {
        /// <summary>
        /// Events this long before the recorded process start still count, for clock granularity.
        /// </summary>
        public static readonly TimeSpan StartTolerance = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Every event reported ends the session: a crash, a hang that Windows ended, a restart of
        /// Windows. Events later than this after the first of them belong to later sessions; the
        /// window covers the reports written right after it, such as the bug check that follows
        /// Kernel-Power 41 at the next boot.
        /// </summary>
        public static readonly TimeSpan SessionEndTolerance = TimeSpan.FromMinutes(10);

        /// <summary>
        /// At most this many events are written, the earliest first.
        /// </summary>
        public const int MaxReportedEvents = 5;

        /// <summary>
        /// How much of a report of the .NET runtime is written. The runtime already folds the
        /// repeated frames of a stack overflow.
        /// </summary>
        public const int MaxRuntimeReportLength = 6000;

        private const string ApplicationErrorProvider = "Application Error";
        private const string ApplicationHangProvider = "Application Hang";
        private const string DotNetRuntimeProvider = ".NET Runtime";
        private const string KernelPowerProvider = "Microsoft-Windows-Kernel-Power";
        private const string BugCheckProvider = "Microsoft-Windows-WER-SystemErrorReporting";

        private static readonly Dictionary<uint, string> ExceptionNames = new Dictionary<uint, string>
        {
            [0xC0000005] = "access violation",
            [0xC00000FD] = "stack overflow",
            [0xC0000409] = "stack buffer overrun or fail-fast",
            [0xC0000374] = "heap corruption",
            [0xC000001D] = "illegal instruction",
            [0xC0000094] = "integer division by zero",
            [0xE0434352] = ".NET exception",
            [0x80000003] = "breakpoint",
        };

        /// <summary>
        /// Writes how the session of <paramref name="previous"/> ended. <paramref name="readEvents"/>
        /// returns the events written since the time it is given, normally <see cref="ReadEvents"/>.
        /// Returns the number of events written.
        /// </summary>
        public static int Write(ILogger logger, SessionMarker previous, string executableName,
            Func<DateTime, IEnumerable<WindowsEventRecord>> readEvents)
        {
            string started = FormatTime(previous.StartedUtc);
            switch (previous.Phase)
            {
                case SessionPhase.WindowsSessionEnding:
                    logger.Information("Windows ended the previous session (PID {ProcessId}, CapFrameX {Version:l}, started {Started:l}) for a shutdown, restart or sign-out before its shutdown finished.",
                        previous.ProcessId, previous.Version, started);
                    break;
                case SessionPhase.ShuttingDown:
                    logger.Warning("The previous session (PID {ProcessId}, CapFrameX {Version:l}, started {Started:l}) did not finish its shutdown.",
                        previous.ProcessId, previous.Version, started);
                    break;
                default:
                    logger.Warning("The previous session (PID {ProcessId}, CapFrameX {Version:l}, started {Started:l}) ended without shutting down.",
                        previous.ProcessId, previous.Version, started);
                    break;
            }

            DateTime sinceUtc = previous.StartedUtc - StartTolerance;
            List<WindowsEventRecord> events;
            try
            {
                events = (readEvents(sinceUtc) ?? Enumerable.Empty<WindowsEventRecord>())
                    .Where(record => record.TimeCreatedUtc >= sinceUtc && Concerns(record, previous, executableName))
                    .OrderBy(record => record.TimeCreatedUtc)
                    .ToList();
                if (events.Count > 0)
                {
                    DateTime endUtc = events[0].TimeCreatedUtc + SessionEndTolerance;
                    events = events.TakeWhile(record => record.TimeCreatedUtc <= endUtc).Take(MaxReportedEvents).ToList();
                }
            }
            catch (Exception ex)
            {
                logger.Warning(ex, "The Windows event log could not be read for the previous session.");
                return 0;
            }

            foreach (WindowsEventRecord record in events)
                WriteEvent(logger, record);

            if (events.Count == 0 && previous.Phase != SessionPhase.WindowsSessionEnding)
                logger.Information("The Windows event log records no crash or hang of it and no failure of Windows. Another program, such as Task Manager or an installer, may have ended it.");

            return events.Count;
        }

        /// <summary>
        /// Reads the crashes, hangs and .NET runtime reports of the Application log and the
        /// unexpected restarts and bug checks of the System log written since <paramref name="sinceUtc"/>.
        /// </summary>
        public static IReadOnlyList<WindowsEventRecord> ReadEvents(DateTime sinceUtc)
        {
            var records = new List<WindowsEventRecord>();
            Read("Application", ApplicationQuery(sinceUtc), records);
            Read("System", SystemQuery(sinceUtc), records);
            return records;
        }

        /// <summary>
        /// The query of the Application log: crashes (Application Error 1000), hangs (Application
        /// Hang 1002) and the fatal errors of the .NET runtime (1023, 1025 fail-fast, 1026 unhandled
        /// exception or stack overflow).
        /// </summary>
        public static string ApplicationQuery(DateTime sinceUtc)
            => "*[System[("
                + $"(Provider[@Name='{ApplicationErrorProvider}'] and EventID=1000)"
                + $" or (Provider[@Name='{ApplicationHangProvider}'] and EventID=1002)"
                + $" or (Provider[@Name='{DotNetRuntimeProvider}'] and (EventID=1023 or EventID=1025 or EventID=1026))"
                + $") and TimeCreated[@SystemTime>='{FormatQueryTime(sinceUtc)}']]]";

        /// <summary>
        /// The query of the System log: restarts without a shutdown (Kernel-Power 41) and bug checks
        /// (BugCheck 1001), which a ring-0 access gone wrong would cause.
        /// </summary>
        public static string SystemQuery(DateTime sinceUtc)
            => "*[System[("
                + $"(Provider[@Name='{KernelPowerProvider}'] and EventID=41)"
                + $" or (Provider[@Name='{BugCheckProvider}'] and EventID=1001)"
                + $") and TimeCreated[@SystemTime>='{FormatQueryTime(sinceUtc)}']]]";

        private static void Read(string logName, string query, List<WindowsEventRecord> records)
        {
            using (var reader = new EventLogReader(new EventLogQuery(logName, PathType.LogName, query)))
            {
                for (EventRecord record = reader.ReadEvent(); record != null; record = reader.ReadEvent())
                {
                    using (record)
                    {
                        try
                        {
                            records.Add(WindowsEventRecord.Parse(record.ToXml()));
                        }
                        catch (Exception ex)
                        {
                            Log.Logger.Debug(ex, "Skipped an event of the {LogName} log that could not be parsed.", logName);
                        }
                    }
                }
            }
        }

        private static bool Concerns(WindowsEventRecord record, SessionMarker previous, string executableName)
        {
            switch (record.ProviderName)
            {
                case ApplicationErrorProvider when record.Id == 1000:
                case ApplicationHangProvider when record.Id == 1002:
                    return string.Equals(record.Get("AppName"), executableName, StringComparison.OrdinalIgnoreCase)
                        && TryParseProcessId(record.Get("ProcessId"), out int processId)
                        && processId == previous.ProcessId;
                case DotNetRuntimeProvider when record.Id is 1023 or 1025 or 1026:
                    // The runtime names the executable, not the process ID.
                    return record.Text.Contains("Application: " + executableName, StringComparison.OrdinalIgnoreCase);
                case KernelPowerProvider when record.Id == 41:
                case BugCheckProvider when record.Id == 1001:
                    return true;
                default:
                    return false;
            }
        }

        private static void WriteEvent(ILogger logger, WindowsEventRecord record)
        {
            string time = FormatTime(record.TimeCreatedUtc);
            switch (record.ProviderName)
            {
                case ApplicationErrorProvider:
                    logger.Warning("It crashed at {Time:l}: exception {ExceptionCode:l} ({ExceptionName:l}) in {Module:l} {ModuleVersion:l} at offset {Offset:l} ({ModulePath:l}).",
                        time, FormatExceptionCode(record.Get("ExceptionCode"), out string exceptionName), exceptionName,
                        record.Get("ModuleName"), record.Get("ModuleVersion"), FormatHex(record.Get("FaultingOffset")),
                        record.Get("ModulePath"));
                    break;
                case ApplicationHangProvider:
                    logger.Warning("It stopped responding and was ended at {Time:l} (hang type {HangType:l}).",
                        time, NonEmpty(record.Get("HangType")));
                    break;
                case DotNetRuntimeProvider:
                    logger.Warning("The .NET runtime reported at {Time:l}: {Report:l}",
                        time, Truncate(record.Text, MaxRuntimeReportLength));
                    break;
                case KernelPowerProvider:
                    if (ulong.TryParse(record.Get("BugcheckCode"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong bugCheck)
                        && bugCheck != 0)
                    {
                        logger.Warning("Windows restarted without shutting down at {Time:l} (Kernel-Power 41, bug check {BugCheck:l}).",
                            time, "0x" + bugCheck.ToString("X8", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        logger.Warning("Windows restarted without shutting down at {Time:l} (Kernel-Power 41 without a bug check: a power loss, the reset button or a system that stopped responding).",
                            time);
                    }
                    break;
                case BugCheckProvider:
                    logger.Warning("Windows recorded a bug check at {Time:l}: {BugCheck:l}, dump {DumpFile:l}.",
                        time, NonEmpty(record.Get("param1")), NonEmpty(record.Get("param2")));
                    break;
            }
        }

        private static bool TryParseProcessId(string value, out int processId)
        {
            value = value.Trim();
            return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(value.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out processId)
                : int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out processId);
        }

        private static string FormatExceptionCode(string value, out string name)
        {
            string digits = StripHexPrefix(value);
            if (uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint code))
            {
                name = ExceptionNames.TryGetValue(code, out string knownName) ? knownName : "unknown exception";
                return "0x" + code.ToString("X8", CultureInfo.InvariantCulture);
            }

            name = "unknown exception";
            return NonEmpty(value);
        }

        private static string FormatHex(string value)
        {
            string digits = StripHexPrefix(value);
            return ulong.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong number)
                ? "0x" + number.ToString("X", CultureInfo.InvariantCulture)
                : NonEmpty(value);
        }

        private static string StripHexPrefix(string value)
        {
            value = value.Trim();
            return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value.Substring(2) : value;
        }

        private static string Truncate(string text, int maxLength)
            => text.Length <= maxLength ? text : text.Substring(0, maxLength) + " [...]";

        private static string NonEmpty(string value)
            => string.IsNullOrWhiteSpace(value) ? "unknown" : value;

        private static string FormatTime(DateTime utc)
            => utc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);

        private static string FormatQueryTime(DateTime utc)
            => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }
}
