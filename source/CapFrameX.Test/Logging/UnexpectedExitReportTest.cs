using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace CapFrameX.Test.Logging
{
    [TestClass]
    public class UnexpectedExitReportTest
    {
        private const string Executable = "CapFrameX.exe";
        private static readonly DateTime Started = new DateTime(2026, 11, 26, 18, 36, 0, DateTimeKind.Utc);
        private static readonly SessionMarker Previous = new SessionMarker(0x1148, Started, "1.9.3.0", SessionPhase.Running);

        [TestMethod]
        public void ACrashNamesTheModuleAndTheExceptionCode()
        {
            Report report = Write(Previous, Crash(Executable, "0x1148", Started.AddSeconds(7), "amdadlx64.dll", "c0000005"));

            Assert.AreEqual(1, report.Reported);
            CollectionAssert.AreEqual(new[]
            {
                "The previous session (PID 4424, CapFrameX 1.9.3.0, started 2026-11-26 18:36:00 UTC) ended without shutting down.",
                "It crashed at 2026-11-26 18:36:07 UTC: exception 0xC0000005 (access violation) in amdadlx64.dll 2025.1.0.0 at offset 0x1A2B3C (C:\\Windows\\System32\\amdadlx64.dll).",
            }, report.Messages(LogEventLevel.Warning));
        }

        [TestMethod]
        public void OnlyTheCrashOfThePreviousSessionCounts()
        {
            Report report = Write(Previous,
                Crash("CONTROLResonant.exe", "0x1148", Started.AddSeconds(7), "KERNELBASE.dll", "c00000fd"),
                Crash(Executable, "0x2000", Started.AddSeconds(8), "KERNELBASE.dll", "c00000fd"),
                Crash(Executable, "0x1148", Started.AddMinutes(-5), "KERNELBASE.dll", "c00000fd"));

            Assert.AreEqual(0, report.Reported);
            Assert.AreEqual(1, report.Messages(LogEventLevel.Warning).Length);
            StringAssert.Contains(report.Messages(LogEventLevel.Information).Single(), "records no crash or hang of it");
        }

        [TestMethod]
        public void AStackOverflowReportOfTheRuntimeIsWritten()
        {
            const string stackOverflow = "Application: CapFrameX.exe\nCoreCLR Version: 11.0.25.52411\n.NET Version: 11.0.0\n"
                + "Description: The process was terminated due to stack overflow.\nStack:\n   at CapFrameX.View.ControlView.BuildTreeView()";

            Report report = Write(Previous,
                RuntimeReport(Started.AddSeconds(6), stackOverflow),
                RuntimeReport(Started.AddSeconds(9), "Application: PerfWatson2.exe\nDescription: The process was terminated due to an unhandled exception."));

            Assert.AreEqual(1, report.Reported);
            Assert.AreEqual("The .NET runtime reported at 2026-11-26 18:36:06 UTC: " + stackOverflow,
                report.Messages(LogEventLevel.Warning)[1]);
        }

        [TestMethod]
        public void ALongReportOfTheRuntimeIsCutOff()
        {
            string longReport = "Application: CapFrameX.exe\n" + new string('x', 2 * UnexpectedExitReport.MaxRuntimeReportLength);

            string message = Write(Previous, RuntimeReport(Started.AddSeconds(6), longReport)).Messages(LogEventLevel.Warning)[1];

            Assert.IsTrue(message.EndsWith(" [...]", StringComparison.Ordinal));
            Assert.IsTrue(message.Length < UnexpectedExitReport.MaxRuntimeReportLength + 100, $"The message has {message.Length} characters.");
        }

        [TestMethod]
        public void AHangOfThePreviousSessionIsReported()
        {
            Report report = Write(Previous, Hang(Executable, "0x1148", Started.AddMinutes(3)));

            Assert.AreEqual(1, report.Reported);
            Assert.AreEqual("It stopped responding and was ended at 2026-11-26 18:39:00 UTC (hang type Quiesce).",
                report.Messages(LogEventLevel.Warning)[1]);
        }

        [TestMethod]
        public void ABugCheckOfWindowsDuringTheSessionIsReported()
        {
            // Windows writes both at the next boot, seconds apart.
            Report report = Write(Previous,
                UnexpectedRestart(Started.AddMinutes(10), "268435583"),
                BugCheck(Started.AddMinutes(10).AddSeconds(7)));

            Assert.AreEqual(2, report.Reported);
            CollectionAssert.AreEqual(new[]
            {
                "Windows restarted without shutting down at 2026-11-26 18:46:00 UTC (Kernel-Power 41, bug check 0x1000007F).",
                "Windows recorded a bug check at 2026-11-26 18:46:07 UTC: 0x0000007f (0x0000000000000008, 0xffffc480c6768e70, 0xffff810b26d076d0, 0xfffff807ad0b99b7), dump C:\\WINDOWS\\Minidump\\112626-7562-01.dmp.",
            }, report.Messages(LogEventLevel.Warning).Skip(1).ToArray());
        }

        [TestMethod]
        public void ARestartWithoutABugCheckIsReported()
        {
            Report report = Write(Previous, UnexpectedRestart(Started.AddMinutes(20), "0"));

            Assert.AreEqual(1, report.Reported);
            Assert.AreEqual("Windows restarted without shutting down at 2026-11-26 18:56:00 UTC (Kernel-Power 41 without a bug check: a power loss, the reset button or a system that stopped responding).",
                report.Messages(LogEventLevel.Warning)[1]);
        }

        [TestMethod]
        public void EventsAfterTheEndOfTheSessionBelongToLaterSessions()
        {
            // The session ended with its crash; CapFrameX was not started again for two days.
            Report report = Write(Previous,
                Crash(Executable, "0x1148", Started.AddSeconds(7), "amdadlx64.dll", "c0000005"),
                UnexpectedRestart(Started.AddDays(2), "0"),
                BugCheck(Started.AddDays(2).AddSeconds(7)));

            Assert.AreEqual(1, report.Reported);
            StringAssert.StartsWith(report.Messages(LogEventLevel.Warning).Last(), "It crashed at 2026-11-26 18:36:07 UTC");
        }

        [TestMethod]
        public void ThePhaseTellsHowFarTheShutdownGot()
        {
            Report shuttingDown = Write(Previous with { Phase = SessionPhase.ShuttingDown });
            Assert.AreEqual("The previous session (PID 4424, CapFrameX 1.9.3.0, started 2026-11-26 18:36:00 UTC) did not finish its shutdown.",
                shuttingDown.Messages(LogEventLevel.Warning).Single());

            Report windowsEnded = Write(Previous with { Phase = SessionPhase.WindowsSessionEnding });
            Assert.AreEqual(0, windowsEnded.Messages(LogEventLevel.Warning).Length,
                "Windows ending CapFrameX for a shutdown is no failure of CapFrameX.");
            StringAssert.StartsWith(windowsEnded.Messages(LogEventLevel.Information).Single(), "Windows ended the previous session (PID 4424");
        }

        [TestMethod]
        public void AnUnreadableEventLogIsLoggedInsteadOfThrown()
        {
            Report report = Write(Previous, _ => throw new InvalidOperationException("The event log service is unavailable."));

            Assert.AreEqual(0, report.Reported);
            LogEvent failure = report.Events.Last();
            Assert.AreEqual(LogEventLevel.Warning, failure.Level);
            Assert.IsInstanceOfType<InvalidOperationException>(failure.Exception);
        }

        [TestMethod]
        public void AtMostTheEarliestEventsAreReportedInTheirOrder()
        {
            WindowsEventRecord[] reports = Enumerable.Range(1, UnexpectedExitReport.MaxReportedEvents + 2)
                .Reverse()
                .Select(second => RuntimeReport(Started.AddSeconds(second), $"Application: CapFrameX.exe\nReport {second}"))
                .ToArray();

            Report report = Write(Previous, reports);

            Assert.AreEqual(UnexpectedExitReport.MaxReportedEvents, report.Reported);
            CollectionAssert.AreEqual(Enumerable.Range(1, UnexpectedExitReport.MaxReportedEvents).Select(second => $"Report {second}").ToArray(),
                report.Messages(LogEventLevel.Warning).Skip(1).Select(message => message.Substring(message.LastIndexOf('\n') + 1)).ToArray());
        }

        [TestMethod]
        public void TheQueriesAreAcceptedByTheWindowsEventLog()
        {
            // An invalid query throws EventLogException; reading the Application and System logs
            // needs no administrator rights.
            Assert.IsNotNull(UnexpectedExitReport.ReadEvents(DateTime.UtcNow.AddMinutes(-10)));
        }

        [TestMethod]
        public void AnEventIsParsedFromItsXml()
        {
            WindowsEventRecord record = WindowsEventRecord.Parse(
                "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>"
                + "<Provider Name='.NET Runtime'/><EventID Qualifiers='0'>1026</EventID>"
                + "<TimeCreated SystemTime='2026-11-26T18:36:07.259150012Z'/></System>"
                + "<EventData><Data>Application: CapFrameX.exe</Data><Data Name='Extra'>1</Data></EventData></Event>");

            Assert.AreEqual(".NET Runtime", record.ProviderName);
            Assert.AreEqual(1026, record.Id);
            Assert.AreEqual(new DateTime(2026, 11, 26, 18, 36, 7, DateTimeKind.Utc).AddTicks(2591500), record.TimeCreatedUtc);
            Assert.AreEqual(DateTimeKind.Utc, record.TimeCreatedUtc.Kind);
            Assert.AreEqual("Application: CapFrameX.exe", record.Text);
            Assert.AreEqual("1", record.Get("Extra"));
            Assert.AreEqual(string.Empty, record.Get("Missing"));
        }

        private static Report Write(SessionMarker previous, params WindowsEventRecord[] events)
            => Write(previous, _ => events);

        private static Report Write(SessionMarker previous, Func<DateTime, IEnumerable<WindowsEventRecord>> readEvents)
        {
            var sink = new CollectingSink();
            using (var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger())
            {
                int reported = UnexpectedExitReport.Write(logger, previous, Executable, readEvents);
                return new Report(reported, sink.Events);
            }
        }

        private static WindowsEventRecord Crash(string application, string processId, DateTime timeUtc, string module, string exceptionCode)
            => Event("Application Error", 1000, timeUtc,
                ("AppName", application), ("AppVersion", "1.9.3.0"), ("AppTimeStamp", "6ac4318a"),
                ("ModuleName", module), ("ModuleVersion", "2025.1.0.0"), ("ModuleTimeStamp", "a3ff6954"),
                ("ExceptionCode", exceptionCode), ("FaultingOffset", "00000000001a2b3c"),
                ("ProcessId", processId), ("ProcessCreationTime", "0x1dd7dd4fc0b4ad4"),
                ("AppPath", @"C:\Program Files\CapFrameX\" + application), ("ModulePath", @"C:\Windows\System32\" + module),
                ("IntegratorReportId", "e220d95c-3a2b-47b4-876c-977dbedb771c"), ("PackageFullName", ""), ("PackageRelativeAppId", ""));

        private static WindowsEventRecord Hang(string application, string processId, DateTime timeUtc)
            => Event("Application Hang", 1002, timeUtc,
                ("AppName", application), ("AppVersion", "1.9.3.0"), ("ProcessId", processId),
                ("StartTime", "0x1dd63861cfe0b8e"), ("TerminationTime", "4294967295"),
                ("ExeFileName", @"C:\Program Files\CapFrameX\" + application), ("ReportId", "5d16e781-d941-4b7e-bb5f-e3b98fec2f84"),
                ("PackageFullName", ""), ("PackageRelativeAppId", ""), ("HangType", "Quiesce"));

        private static WindowsEventRecord RuntimeReport(DateTime timeUtc, string text)
            => Event(".NET Runtime", 1026, timeUtc, (null, text));

        private static WindowsEventRecord UnexpectedRestart(DateTime timeUtc, string bugCheckCode)
            => Event("Microsoft-Windows-Kernel-Power", 41, timeUtc,
                ("BugcheckCode", bugCheckCode), ("BugcheckParameter1", "0x8"), ("SleepInProgress", "0"));

        private static WindowsEventRecord BugCheck(DateTime timeUtc)
            => Event("Microsoft-Windows-WER-SystemErrorReporting", 1001, timeUtc,
                ("param1", "0x0000007f (0x0000000000000008, 0xffffc480c6768e70, 0xffff810b26d076d0, 0xfffff807ad0b99b7)"),
                ("param2", @"C:\WINDOWS\Minidump\112626-7562-01.dmp"), ("param3", "a14e4de3-fb31-4004-ab1c-d9f949f9d2ed"));

        // The events go through the parser in the layout EventRecord.ToXml returns.
        private static WindowsEventRecord Event(string provider, int id, DateTime timeUtc, params (string Name, string Value)[] data)
        {
            string values = string.Concat(data.Select(value => value.Name == null
                ? $"<Data>{SecurityElement.Escape(value.Value)}</Data>"
                : $"<Data Name='{value.Name}'>{SecurityElement.Escape(value.Value)}</Data>"));
            string time = timeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

            return WindowsEventRecord.Parse(
                "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>"
                + $"<Provider Name='{provider}' Guid='{{a0e9b465-b939-57d7-b27d-95d8e925ff57}}'/>"
                + $"<EventID Qualifiers='0'>{id}</EventID><Version>0</Version><Level>2</Level>"
                + $"<TimeCreated SystemTime='{time}'/><EventRecordID>1</EventRecordID>"
                + "<Channel>Application</Channel><Computer>PC</Computer></System>"
                + $"<EventData>{values}</EventData></Event>");
        }

        private sealed class Report
        {
            public Report(int reported, List<LogEvent> events)
            {
                Reported = reported;
                Events = events;
            }

            public int Reported { get; }

            public List<LogEvent> Events { get; }

            public string[] Messages(LogEventLevel level)
                => Events.Where(logEvent => logEvent.Level == level)
                    .Select(logEvent => logEvent.RenderMessage(CultureInfo.InvariantCulture))
                    .ToArray();
        }

        private sealed class CollectingSink : ILogEventSink
        {
            public List<LogEvent> Events { get; } = new List<LogEvent>();

            public void Emit(LogEvent logEvent) => Events.Add(logEvent);
        }
    }
}
