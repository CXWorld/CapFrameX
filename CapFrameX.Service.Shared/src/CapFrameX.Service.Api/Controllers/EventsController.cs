using System.Text.Json;
using CapFrameX.Service.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

namespace CapFrameX.Service.Api.Controllers;

[ApiController]
[Route("api/events")]
public sealed class EventsController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly BridgeEventStream _eventStream;
    private readonly IHostApplicationLifetime _lifetime;

    public EventsController(BridgeEventStream eventStream, IHostApplicationLifetime lifetime)
    {
        _eventStream = eventStream;
        _lifetime = lifetime;
    }

    /// <summary>The service's news, until the client goes or the service stops.</summary>
    /// <remarks>
    /// The stream has to end with the service by itself: the web server waits for every request that is still being answered,
    /// for thirty seconds, before it lets the service end (until 2026-12-23 an open frontend held it up that long).
    /// </remarks>
    /// <param name="aborted">The client went away.</param>
    [HttpGet]
    [Produces("text/event-stream")]
    public async Task Stream(CancellationToken aborted)
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(aborted, _lifetime.ApplicationStopping);

        try
        {
            await StreamAsync(ends.Token);
        }
        catch (OperationCanceledException) when (ends.IsCancellationRequested)
        {
            // That is how it ends.
        }
    }

    private async Task StreamAsync(CancellationToken cancellationToken)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        await using var subscription = _eventStream.Subscribe();
        await Response.WriteAsync("retry: 5000\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);

        await foreach (var envelope in subscription.Reader.ReadAllAsync(cancellationToken))
        {
            var payload = JsonSerializer.Serialize(envelope, JsonOptions);

            await Response.WriteAsync($"id: {envelope.Sequence}\n", cancellationToken);
            await Response.WriteAsync($"event: {envelope.Type}\n", cancellationToken);
            await Response.WriteAsync($"data: {payload}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }
    }
}
