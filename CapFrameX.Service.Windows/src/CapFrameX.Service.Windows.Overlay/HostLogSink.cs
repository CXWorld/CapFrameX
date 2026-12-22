#nullable enable

using System.IO;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The log lines of 1.9's files in the service's log, word for word: they write to Serilog's logger of the process, which
/// nobody in the service sets up.
/// </summary>
internal sealed class HostLogSink(Microsoft.Extensions.Logging.ILogger logger) : ILogEventSink
{
    // As the log file of 1.9 writes them: without quotes around the texts it fills in.
    private static readonly MessageTemplateTextFormatter Line = new("{Message:lj}");

    /// <summary>Sends them there from now on.</summary>
    public static void Connect(ILoggerFactory loggers) =>
        Log.Logger = new LoggerConfiguration().WriteTo.Sink(new HostLogSink(loggers.CreateLogger("CapFrameX1"))).CreateLogger();

    /// <inheritdoc />
    public void Emit(LogEvent logEvent)
    {
        var level = logEvent.Level switch
        {
            LogEventLevel.Verbose => LogLevel.Trace,
            LogEventLevel.Debug => LogLevel.Debug,
            LogEventLevel.Information => LogLevel.Information,
            LogEventLevel.Warning => LogLevel.Warning,
            LogEventLevel.Error => LogLevel.Error,
            _ => LogLevel.Critical,
        };

        if (logger.IsEnabled(level))
        {
            using var text = new StringWriter();

            Line.Format(logEvent, text);
            logger.Log(level, logEvent.Exception, "{Line}", text.ToString());
        }
    }
}
