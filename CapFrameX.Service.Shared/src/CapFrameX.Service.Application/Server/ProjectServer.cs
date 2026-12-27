using System.Net;
using System.Net.Http.Headers;

namespace CapFrameX.Service.Application.Server;

/// <summary>What the server answered.</summary>
/// <param name="Status">How it went.</param>
/// <param name="Body">What came with it.</param>
/// <param name="Tag">What to ask with the next time, so that the same is not sent again.</param>
public sealed record ServerAnswer(HttpStatusCode Status, byte[] Body, string? Tag);

/// <summary>
/// CapFrameX' server, for what goes there besides updates: the list of programs that are no games, and reports a user sends.
/// </summary>
/// <remarks>
/// Its address is in the program and no setting: whoever could change it would have what users send. Nothing about the user or the PC goes with a
/// request but what it says itself. The updates have a client of their own (<see cref="Updates.AppUpdates"/>), with rules of theirs.
/// </remarks>
public sealed class ProjectServer : IDisposable
{
    /// <summary>Where it is.</summary>
    public static readonly Uri Address = new("https://updates.capframex.com/");

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Lazy<HttpClient> _http;

    /// <summary>Creates it. Nothing is asked yet.</summary>
    /// <param name="way">The way to the server; the network's when left out.</param>
    public ProjectServer(HttpMessageHandler? way = null) => _http = new(() =>
    {
        // It goes nowhere but there: an answer that sends it elsewhere is an error.
        var client = new HttpClient(way ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = Address, Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CX_Client", "2"));

        return client;
    });

    /// <summary>Asks for something.</summary>
    /// <param name="route">What, without a slash in front.</param>
    /// <param name="tag">That of the answer that is here already, or <c>null</c>.</param>
    /// <param name="most">How many bytes the answer may have.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <exception cref="HttpRequestException">There is no answer.</exception>
    public Task<ServerAnswer> AskAsync(string route, string? tag, int most, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, route);

        if (tag is not null && EntityTagHeaderValue.TryParse(tag, out var known))
        {
            request.Headers.IfNoneMatch.Add(known);
        }

        return SendAsync(request, most, cancellationToken);
    }

    /// <summary>Tells it something.</summary>
    /// <param name="route">Where, without a slash in front.</param>
    /// <param name="json">What.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <exception cref="HttpRequestException">There is no answer.</exception>
    public async Task<HttpStatusCode> TellAsync(string route, byte[] json, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = new ByteArrayContent(json) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        return (await SendAsync(request, 1 << 14, cancellationToken)).Status;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_http.IsValueCreated)
        {
            _http.Value.Dispose();
        }
    }

    private async Task<ServerAnswer> SendAsync(HttpRequestMessage request, int most, CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);

        try
        {
            using var _ = request;
            using var answer = await _http.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, patience.Token);
            await using var source = await answer.Content.ReadAsStreamAsync(patience.Token);
            var buffer = new byte[most + 1];
            var length = await source.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, patience.Token);

            return length > most
                ? throw new HttpRequestException("The server's answer is larger than one of it can be.")
                : new ServerAnswer(answer.StatusCode, buffer[..length], answer.Headers.ETag?.ToString());
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The server does not answer.", exception);
        }
        catch (IOException exception)
        {
            throw new HttpRequestException("The server's answer broke off.", exception);
        }
    }
}
