using System.Net;
using System.Text.Json;
using CapFrameX.Service.Application.Server;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// Keeps the list of programs that are no games as CapFrameX' server has it, and suggests the user's own changes there where he wants that.
/// </summary>
/// <remarks>
/// <para>
/// 1.x' exchange of its process list, without the names of games: those are not asked for and not sent. The two switches are 1.x' as well, with its
/// defaults: the list is fetched, and nothing is suggested.
/// </para>
/// <para>
/// A suggestion is the name of a program and whether it should be on the list, and nothing else. It is sent once: one that does not arrive is no loss,
/// as others will have the same program. The user's own list never waits for any of this.
/// </para>
/// </remarks>
/// <param name="list">The list.</param>
/// <param name="settings">What the user wants.</param>
/// <param name="server">Where it is kept.</param>
/// <param name="logger">Hears of what did not work.</param>
/// <param name="time">The clock.</param>
public sealed class IgnoreListExchange(
    CaptureIgnoreList list, ICaptureSettings settings, ProjectServer server, ILogger<IgnoreListExchange> logger, TimeProvider time) : BackgroundService
{
    /// <summary>Where the list is on the server.</summary>
    public const string Route = "api/v1/ignored-processes";

    /// <summary>Not while everything else starts, which a game may wait for.</summary>
    public static readonly TimeSpan After = TimeSpan.FromSeconds(40);

    /// <summary>The service runs for days.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(24);

    private const int LargestList = 1 << 20;

    private readonly CancellationTokenSource _end = new();

    /// <inheritdoc />
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        list.ChangedByUser += OnChangedByUser;

        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        list.ChangedByUser -= OnChangedByUser;
        _end.Cancel();

        return base.StopAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(After, time, stoppingToken);

            for (; ; await Task.Delay(Every, time, stoppingToken))
            {
                if (settings.Current.UpdateIgnoreList)
                {
                    await RefreshAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The service ends.
        }
    }

    /// <summary>Fetches the list, where the server has another one than is here.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Whether there is another one now.</returns>
    public async Task<bool> RefreshAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var answer = await server.AskAsync(Route, list.DefaultsTag, LargestList, cancellationToken);

            if (answer.Status == HttpStatusCode.NotModified)
            {
                return false;
            }

            if (answer.Status != HttpStatusCode.OK)
            {
                logger.LogInformation("The server has no list of ignored programs for this version: {Status}.", (int)answer.Status);

                return false;
            }

            var document = JsonSerializer.Deserialize<Document>(answer.Body, JsonSerializerOptions.Web);

            if (document is not { SchemaVersion: 1, Names: { } names } || !list.UseDefaults(names, answer.Tag))
            {
                logger.LogWarning("The server's list of ignored programs is not one this version can use. The one that is here stays.");

                return false;
            }

            logger.LogInformation("The list of ignored programs is up to date, with {Count} names.", names.Count);

            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            logger.LogInformation("The list of ignored programs was not fetched; the one that is here stays. {Reason}", exception.Message);

            return false;
        }
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _end.Dispose();
        base.Dispose();
    }

    private void OnChangedByUser(string name, bool ignored)
    {
        if (settings.Current.SuggestIgnored)
        {
            _ = SuggestAsync(name, ignored, _end.Token);
        }
    }

    private async Task SuggestAsync(string name, bool ignored, CancellationToken cancellationToken)
    {
        try
        {
            var status = await server.TellAsync(Route, JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, consentVersion = 1, name, ignored }), cancellationToken);
            logger.LogInformation("Suggested to CapFrameX that '{Name}' is {Ignored}. The server: {Status}.", name, ignored ? "ignored" : "not ignored", (int)status);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            logger.LogInformation("'{Name}' was not suggested. {Reason}", name, exception.Message);
        }
    }

    private sealed record Document(int SchemaVersion, List<string>? Names);
}
