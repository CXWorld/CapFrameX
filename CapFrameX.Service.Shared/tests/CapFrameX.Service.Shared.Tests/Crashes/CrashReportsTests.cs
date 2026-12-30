using System.Net;
using System.Text.Json;
using CapFrameX.Service.Application.Crashes;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Server;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Crashes;

/// <summary>What is kept of an end with an error, and what of it leaves the PC.</summary>
public sealed class CrashReportsTests : IDisposable
{
    private readonly PlayedServer _server = new();
    private readonly CrashReports _reports;

    public CrashReportsTests() => _reports = new CrashReports(_server, _server.Way, NullLogger<CrashReports>.Instance);

    public void Dispose() => _server.Dispose();

    private string File => Path.Combine(_server.LogDirectory, CrashReports.FileName);

    [Fact]
    public async Task It_is_kept_until_the_user_sends_it_and_what_is_sent_is_what_was_shown()
    {
        Assert.Null(_reports.Pending);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        CrashReports.Keep(_server, _server, "System.InvalidOperationException: \"gone\"\r\n   at A.B()", "one\ntwo\n", version: new Version(2, 0, 1, 7));

        var shown = _reports.Pending!;
        Assert.Equal(("2.0.1.7", "Windows 11 10.0.26300 X64", "one\ntwo\n"), (shown.AppVersion, shown.Os, shown.Log));
        Assert.InRange(shown.CreatedUtc, before, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.True(CrashReports.HasOneSince(_server, before));
        Assert.False(CrashReports.HasOneSince(_server, DateTimeOffset.UtcNow.AddMinutes(1)));
        Assert.Empty(_server.Heard);

        Assert.False(await _reports.SendAsync(Guid.NewGuid(), null));
        Assert.True(await _reports.SendAsync(shown.ReportId, "Pressed F11.\u001b"));

        var (what, body) = Assert.Single(_server.Heard);
        Assert.Equal("POST https://updates.capframex.com/api/v1/crash-reports", what);
        using var sent = JsonDocument.Parse(body);
        Assert.Equal(
            ["schemaVersion", "consentVersion", "reportId", "createdUtc", "appVersion", "component", "os", "error", "log", "comment"],
            sent.RootElement.EnumerateObject().Select(field => field.Name));
        Assert.Equal(shown.Error, sent.RootElement.GetProperty("error").GetString());
        Assert.Equal("Pressed F11. ", sent.RootElement.GetProperty("comment").GetString());
        Assert.EndsWith("Z", sent.RootElement.GetProperty("createdUtc").GetString());
        Assert.Null(_reports.Pending);
        Assert.False(System.IO.File.Exists(File));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "The server did not take the report.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "The server takes no reports at the moment. Try again later.")]
    [InlineData(null, "CapFrameX' server could not be reached. Try again later.")]
    public async Task One_that_was_not_taken_stays(HttpStatusCode? status, string why)
    {
        CrashReports.Keep(_server, _server, "error", "");
        var id = _reports.Pending!.ReportId;
        _server.Answer = _ => status is { } code ? new HttpResponseMessage(code) : throw new HttpRequestException("No way there.");

        Assert.Equal(why, (await Assert.ThrowsAsync<CrashReportNotSentException>(() => _reports.SendAsync(id, null))).Message);
        Assert.Equal(id, _reports.Pending!.ReportId);

        // The first try had arrived after all, with other words of the user.
        _server.Answer = _ => new HttpResponseMessage(HttpStatusCode.Conflict);
        Assert.True(await _reports.SendAsync(id, "more"));
        Assert.Null(_reports.Pending);
    }

    [Fact]
    public void One_that_is_not_to_be_sent_is_gone()
    {
        CrashReports.Keep(_server, _server, "error", "");
        _reports.Discard(Guid.NewGuid());
        Assert.NotNull(_reports.Pending);

        _reports.Discard(_reports.Pending!.ReportId);
        Assert.Null(_reports.Pending);
        Assert.Empty(_server.Heard);
    }

    [Theory]
    [InlineData(@"C:\Users\Jane Doe\AppData\x.json", @"C:\Users\(user)\AppData\x.json")]
    [InlineData(@"'c:\users\jane' is", "'c:\\users\\(user)' is")]
    [InlineData(@"{""a"":""C:\\Users\\Jane\\b""}", @"{""a"":""C:\\Users\\(user)\\b""}")]
    [InlineData("/home/jane/.config\n/home/jane", "/home/(user)/.config\n/home/(user)")]
    [InlineData("Users of Intel(R) Core at home", "Users of Intel(R) Core at home")]
    public void Names_of_users_are_not_in_it(string text, string without) => Assert.Equal(without, CrashReports.WithoutNames(text));

    [Fact]
    public void It_is_never_larger_than_the_server_takes()
    {
        CrashReports.Keep(_server, _server, "begin" + new string('\\', 100_000), new string('\u20ac', 1_000_000) + "end");
        var kept = _reports.Pending!;

        // The begin of the error and the end of the log say most.
        Assert.StartsWith("begin", kept.Error);
        Assert.EndsWith("end", kept.Log);
        Assert.InRange(new FileInfo(File).Length, 1, 1024 * 1024 - 4 * 4000);
    }

    [Fact]
    public async Task An_end_of_the_window_is_asked_about_once_and_not_before_that_of_the_service()
    {
        var desktop = new Windows();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        CrashReports Reports() => new(_server, _server.Way, NullLogger<CrashReports>.Instance, _server, desktop, time);
        var first = time.GetUtcNow().AddHours(-3);
        desktop.Ends.Add(first.AddDays(-7));
        Assert.Null(await Reports().LookAsync());

        desktop.Ends.Add(first);
        CrashReports.Keep(_server, _server, "of the service", "");
        var ofTheService = (await Reports().LookAsync())!;
        Assert.Equal((CrashReports.Service, "of the service"), (ofTheService.Component, ofTheService.Error));
        Reports().Discard(ofTheService.ReportId);

        var ofTheWindow = (await Reports().LookAsync())!;
        Assert.Equal((CrashReports.Desktop, "2.0.1.7", first, "log"), (ofTheWindow.Component, ofTheWindow.AppVersion, ofTheWindow.CreatedUtc, ofTheWindow.Log));

        // Closed without an answer, it is the same one that waits; answered, it does not come back, also not with the next service.
        Assert.Equal(ofTheWindow.ReportId, (await Reports().LookAsync())!.ReportId);
        Assert.True(await Reports().SendAsync(ofTheWindow.ReportId, null));
        Assert.Contains("\"component\":\"desktop\"", Assert.Single(_server.Heard).Body);
        Assert.Null(await Reports().LookAsync());

        desktop.Ends.Add(time.GetUtcNow());
        Assert.Equal(time.GetUtcNow(), (await Reports().LookAsync())!.CreatedUtc);
    }

    private sealed class Windows : IDesktopCrashes
    {
        public List<DateTimeOffset> Ends { get; } = [];

        public DesktopCrash? After(DateTimeOffset moment) =>
            Ends.Where(end => end > moment).Select(end => new DesktopCrash(end, new Version(2, 0, 1, 7), "error", "log")).LastOrDefault();
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{ "reportId": "5e0a9d2c-9d1c-4a4e-8f39-0d2f3c1c2b11" }""")]
    public void A_file_that_is_none_is_none(string text)
    {
        Directory.CreateDirectory(_server.LogDirectory);
        System.IO.File.WriteAllText(File, text);

        Assert.Null(_reports.Pending);
    }
}
