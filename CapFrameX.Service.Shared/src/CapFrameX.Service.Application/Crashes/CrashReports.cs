using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using CapFrameX.Service.Application.Server;
using CapFrameX.Service.Contracts.Crashes;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Crashes;

/// <summary>A report that was not sent. The message says why, for a user.</summary>
/// <param name="message">Why.</param>
public sealed class CrashReportNotSentException(string message) : Exception(message);

/// <summary>
/// What is left of an end with an error: kept on this PC, shown at the next start, and sent when the user says so, or else thrown away.
/// </summary>
/// <remarks>
/// <para>
/// One at a time, the last: a service that ends again and again does it for one reason. Nothing is sent by itself, and what is sent is what was shown,
/// word for word, with what the user adds. Names of users in the paths of folders are taken out when it is written, not when it is sent.
/// </para>
/// <para>The file lies with the logs, where whoever wants to look into it finds it.</para>
/// <para>
/// The desktop program leaves none itself. Whoever asks for what waits has a window open again, so that is when the platform is asked what became of the one before.
/// </para>
/// </remarks>
/// <param name="paths">Where the logs are.</param>
/// <param name="server">Where a report goes.</param>
/// <param name="logger">Hears what became of it.</param>
/// <param name="platform">What the PC runs, for the report of the desktop program.</param>
/// <param name="desktop">What is known of that program's ends; <c>null</c> where there is none.</param>
/// <param name="time">The clock.</param>
public sealed partial class CrashReports(
    IAppPaths paths,
    ProjectServer server,
    ILogger<CrashReports> logger,
    IPlatformInfo? platform = null,
    IDesktopCrashes? desktop = null,
    TimeProvider? time = null)
{
    /// <summary>The part that ended: this service.</summary>
    public const string Service = "service";

    /// <summary>The part that ended: the program with the window.</summary>
    public const string Desktop = "desktop";

    /// <summary>Beside the report: when the last end of the desktop program was that a report was made of. Each is asked about once.</summary>
    public const string DesktopFileName = "CrashReport.desktop.txt";

    /// <summary>What was longer ago is not asked about: nobody knows any more what he did then.</summary>
    public static readonly TimeSpan DesktopAge = TimeSpan.FromDays(7);

    /// <summary>Its name in the log folder.</summary>
    public const string FileName = "CrashReport.json";

    /// <summary>Where a report goes on the server.</summary>
    public const string Route = "api/v1/crash-reports";

    /// <summary>How much of the log goes with it, in characters.</summary>
    public const int MostLog = 200_000;

    private const int MostError = 30_000;
    private const int MostComment = 4000;
    private const long LargestFile = 4 << 20;

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>The one that waits for an answer, or nothing.</summary>
    public CrashReportDto? Pending =>
        Read() is { } report
            ? new CrashReportDto(
                report.ReportId, new DateTimeOffset(report.CreatedUtc, TimeSpan.Zero), report.AppVersion, report.Component, report.Os, report.Error, report.Log)
            : null;

    /// <summary>The one that waits for an answer, after a look at how the desktop program ended the last time.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    public async Task<CrashReportDto?> LookAsync(CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken);

        try
        {
            if (Pending is null && desktop is not null && platform is not null)
            {
                // Files and the event log of Windows, which may take a moment.
                await Task.Run(() => KeepDesktop(desktop, platform), cancellationToken);
            }

            return Pending;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// Writes one down. For the last moments of a service, or the first of the one after it: it needs nothing that is set up, and throws nothing.
    /// </summary>
    /// <param name="paths">Where the logs are.</param>
    /// <param name="platform">What the PC runs.</param>
    /// <param name="error">The error with its stack.</param>
    /// <param name="log">The end of the log.</param>
    /// <param name="at">When it happened; now, when left out.</param>
    /// <param name="version">The version that ran; this one, when left out.</param>
    /// <param name="component">What ended.</param>
    public static void Keep(
        IAppPaths paths, IPlatformInfo platform, string error, string log, DateTimeOffset? at = null, Version? version = null, string component = Service)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(platform);

        try
        {
            var report = new CrashReport
            {
                ReportId = Guid.NewGuid(),
                CreatedUtc = (at ?? DateTimeOffset.UtcNow).UtcDateTime,
                AppVersion = (version ?? typeof(CrashReports).Assembly.GetName().Version ?? new Version(0, 0, 0, 0)).ToString(),
                Component = component,
                Os = Plain(platform.Description + " " + platform.Architecture, 200, fromEnd: false),
                Error = Plain(error, MostError, fromEnd: false),
                Log = Plain(log, MostLog, fromEnd: true),
            };

            UserFiles.CreateFolder(paths.LogDirectory);
            UserFiles.WriteText(Path.Combine(paths.LogDirectory, FileName), JsonSerializer.Serialize(report, Format));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // There is the log, and nothing more to be done.
        }
    }

    /// <summary>Whether one was written down after some moment.</summary>
    /// <param name="paths">Where the logs are.</param>
    /// <param name="since">The moment.</param>
    public static bool HasOneSince(IAppPaths paths, DateTimeOffset since)
    {
        ArgumentNullException.ThrowIfNull(paths);

        try
        {
            return UserFiles.Look(Path.Combine(paths.LogDirectory, FileName)) is { } file && file.ModifiedUtc >= since.UtcDateTime;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Sends the one that waits.</summary>
    /// <param name="reportId">Which, so that nobody sends another than he has read.</param>
    /// <param name="comment">What the user says to it.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Whether there was one of that id.</returns>
    /// <exception cref="CrashReportNotSentException">It is still here.</exception>
    public async Task<bool> SendAsync(Guid reportId, string? comment, CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken);

        try
        {
            if (Read() is not { } report || report.ReportId != reportId)
            {
                return false;
            }

            var sent = report with { Comment = Clean(comment ?? "", MostComment, fromEnd: false) };
            var status = await server.TellAsync(Route, JsonSerializer.SerializeToUtf8Bytes(sent, Format), cancellationToken);

            // A conflict: it had arrived already, and only the answer had not. What was added to it since is lost.
            if (status is not (HttpStatusCode.Accepted or HttpStatusCode.Conflict))
            {
                logger.LogWarning("The server did not take crash report {ReportId}: {Status}.", reportId, (int)status);

                throw new CrashReportNotSentException(status switch
                {
                    HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable => "The server takes no reports at the moment. Try again later.",
                    _ => "The server did not take the report.",
                });
            }

            logger.LogInformation("Crash report {ReportId} was sent.", reportId);
            Delete();

            return true;
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning("Crash report {ReportId} was not sent. {Reason}", reportId, exception.Message);

            throw new CrashReportNotSentException("CapFrameX' server could not be reached. Try again later.");
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Throws the one that waits away.</summary>
    /// <param name="reportId">Which.</param>
    public void Discard(Guid reportId)
    {
        if (Read()?.ReportId == reportId)
        {
            Delete();
        }
    }

    /// <summary>A text without the names of users in it, as far as a folder tells them.</summary>
    /// <param name="text">The text.</param>
    public static string WithoutNames(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return UserFolder().Replace(text, "$1(user)");
    }

    private void KeepDesktop(IDesktopCrashes crashes, IPlatformInfo system)
    {
        var file = Path.Combine(paths.LogDirectory, DesktopFileName);
        var earliest = (time ?? TimeProvider.System).GetUtcNow() - DesktopAge;

        try
        {
            var asked = UserFiles.Look(file) is { Length: < 100 }
                && DateTimeOffset.TryParse(UserFiles.ReadText(file), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var last) ? last : earliest;

            if (crashes.After(asked > earliest ? asked : earliest) is not { } crash)
            {
                return;
            }

            // Before the report: whoever cannot be told that it was asked about would ask with every start.
            UserFiles.CreateFolder(paths.LogDirectory);
            UserFiles.WriteText(file, crash.At.ToString("O", CultureInfo.InvariantCulture));
            Keep(paths, system, crash.Error, crash.Log, crash.At, crash.Version, Desktop);
            logger.LogWarning("The window ended with an error at {At}: {Error}", crash.At, crash.Error);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Whether the window ended with an error is not known. {Reason}", exception.Message);
        }
    }

    private static string Plain(string text, int most, bool fromEnd) => Clean(WithoutNames(text), most, fromEnd);

    /// <summary>The server takes no control characters, and not more than it says.</summary>
    private static string Clean(string text, int most, bool fromEnd)
    {
        var cut = text.Length <= most ? text : fromEnd ? text[^most..] : text[..most];

        return string.Create(cut.Length, cut, (target, source) =>
        {
            for (var index = 0; index < source.Length; index++)
            {
                target[index] = char.IsControl(source[index]) && source[index] is not ('\n' or '\r' or '\t') ? ' ' : source[index];
            }
        });
    }

    private CrashReport? Read()
    {
        var path = Path.Combine(paths.LogDirectory, FileName);

        try
        {
            return UserFiles.Look(path) is { Length: <= LargestFile } && JsonSerializer.Deserialize<CrashReport>(UserFiles.ReadText(path), Format) is { Error.Length: > 0 } report
                ? report with { CreatedUtc = report.CreatedUtc.ToUniversalTime() }
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("'{Path}' could not be read. {Reason}", path, exception.Message);

            return null;
        }
    }

    private void Delete()
    {
        try
        {
            UserFiles.Delete(Path.Combine(paths.LogDirectory, FileName));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The crash report could not be removed. {Reason}", exception.Message);
        }
    }

    // C:\Users\Name\..., /home/name/..., and the same with slashes doubled by a JSON text. A name may have spaces, so it goes up to the next separator.
    [GeneratedRegex(@"([\\/]+(?:Users|home)[\\/]+)[^\\/""'<>|:*?\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserFolder();
}
