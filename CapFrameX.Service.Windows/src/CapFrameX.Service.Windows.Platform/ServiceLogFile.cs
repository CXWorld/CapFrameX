using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;
using Serilog.Formatting;
using Serilog.Formatting.Display;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// The service's log file: the only place it can say something when it was started without a console, as it is by its task.
/// </summary>
/// <remarks>
/// <para>
/// Five files of five megabytes; the oldest goes. A full one is followed by one with a number (<c>CapFrameX.Service_001.log</c>).
/// Every line is written at once, so that the last ones before a crash are there.
/// </para>
/// <para>
/// No line leaves with a session token in it (<see cref="TokenRedaction"/>), whatever is set to be logged.
/// </para>
/// <para>
/// It is not the logger 1.9's code writes to (<c>Serilog.Log.Logger</c>), which the overlay sets up: those lines come through the
/// service's logging like all others.
/// </para>
/// </remarks>
public sealed class ServiceLogFile : IDisposable
{
    /// <summary>Its name in the log folder.</summary>
    public const string FileName = "CapFrameX.Service.log";

    /// <summary>The size at which the next one begins.</summary>
    public const long FileSize = 5 * 1024 * 1024;

    /// <summary>How many are kept.</summary>
    public const int FileCount = 5;

    private readonly Logger _logger;

    /// <summary>Opens the file; where that is not possible the service runs without.</summary>
    /// <param name="paths">Supplies the log folder.</param>
    /// <param name="token">This session's token, which must not get into it.</param>
    /// <param name="fileSize">The size at which the next one begins.</param>
    public ServiceLogFile(IAppPaths paths, SessionToken token, long fileSize = FileSize)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(token);

        Path = System.IO.Path.Combine(paths.LogDirectory, FileName);

        // What is worth a line is decided by the levels of the host's logging.
        _logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.Sink(new UsersFile(Path, UserFiles.Access.Use(Path, () => new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.File(new Lines(token), Path, fileSizeLimitBytes: fileSize, rollOnFileSizeLimit: true, retainedFileCountLimit: FileCount)
                .CreateLogger())))
            .CreateLogger();
    }

    /// <summary>The first file.</summary>
    public string Path { get; }

    /// <summary>The last lines there are, also of a service before this one.</summary>
    /// <param name="paths">Supplies the log folder.</param>
    /// <param name="most">How many characters at most.</param>
    /// <returns>Nothing where there is no log or none that can be read.</returns>
    public static string Tail(IAppPaths paths, int most)
    {
        ArgumentNullException.ThrowIfNull(paths);

        try
        {
            var last = UserFiles.List(paths.LogDirectory, System.IO.Path.ChangeExtension(FileName, null) + "*.log")
                .Select(file => (File: file, UserFiles.Look(file)?.ModifiedUtc))
                .MaxBy(file => file.ModifiedUtc).File;

            if (last is null)
            {
                return "";
            }

            // Open for writing still, by this very service.
            using var file = UserFiles.Open(last, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[Math.Min(file.Length, most)];
            file.Seek(-buffer.Length, SeekOrigin.End);
            file.ReadExactly(buffer);
            var text = System.Text.Encoding.UTF8.GetString(buffer);

            // Whole lines, where it does not begin with the first.
            return file.Length == buffer.Length ? text : text[(text.IndexOf('\n', StringComparison.Ordinal) + 1)..];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>Takes the lines of the host's logging. The file stays open when the host is disposed: its end is logged too.</summary>
    public ILoggerProvider CreateProvider() => new SerilogLoggerProvider(_logger, dispose: false);

    /// <summary>A line of the host itself, before and after there is any logging.</summary>
    /// <param name="level">How much it matters.</param>
    /// <param name="line">The line.</param>
    /// <param name="exception">What went wrong.</param>
    public void Write(LogLevel level, string line, Exception? exception = null) =>
        _logger.ForContext(Constants.SourceContextPropertyName, "CapFrameX.Service").Write(
            level switch
            {
                LogLevel.Critical => LogEventLevel.Fatal,
                LogLevel.Error => LogEventLevel.Error,
                LogLevel.Warning => LogEventLevel.Warning,
                _ => LogEventLevel.Information,
            },
            exception,
            "{Line:l}",
            line);

    /// <inheritdoc />
    public void Dispose() => _logger.Dispose();

    /// <summary>Any line may be the one with which a new file begins and the oldest is deleted.</summary>
    private sealed class UsersFile(string path, Logger file) : ILogEventSink, IDisposable
    {
        public void Emit(LogEvent logEvent) => UserFiles.Use(path, () => file.Write(logEvent));

        public void Dispose() => UserFiles.Use(path, file.Dispose);
    }

    private sealed class Lines(SessionToken token) : ITextFormatter
    {
        private readonly MessageTemplateTextFormatter _format = new(
            "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}", CultureInfo.InvariantCulture);

        public void Format(LogEvent logEvent, TextWriter output)
        {
            using var line = new StringWriter(CultureInfo.InvariantCulture);

            _format.Format(logEvent, line);
            output.Write(TokenRedaction.Redact(line.ToString(), token));
        }
    }
}

/// <summary>Whether anybody reads what the service writes to its console.</summary>
public static partial class ServiceConsole
{
    /// <summary>
    /// Whether there is somebody: a window of its own or a terminal's, or a file or program the output goes to.
    /// </summary>
    /// <remarks>
    /// Without one the console logger does more than work in vain. It waits for its reader once its queue is full, and with it
    /// everybody who logs.
    /// </remarks>
    /// <param name="background">Whether whoever started it says that there is nobody.</param>
    [SupportedOSPlatform("windows")]
    public static bool IsRead(bool background) => !background && (Console.IsOutputRedirected || GetConsoleWindow() != 0);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();
}
