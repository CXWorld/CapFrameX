using CapFrameX.Service.Api.Services;
using CapFrameX.Service.Core.Bridge;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// The live stream: a WebSocket for data that changes many times a second - the capture's frame
/// times now, sensor snapshots later. Low-frequency news stays on the event stream.
/// </summary>
/// <remarks>
/// Authenticated like every other route: the guard accepts the token in the query here, because a
/// browser's WebSocket cannot send a header, and checks Host and Origin as everywhere.
/// </remarks>
/// <param name="topics">Every topic the service offers.</param>
/// <param name="lifetime">Ends the stream when the service stops, which waits for it otherwise.</param>
[ApiController]
[Route("api/stream")]
public sealed class StreamController(IEnumerable<ILiveTopic> topics, IHostApplicationLifetime lifetime) : ControllerBase
{
    /// <summary>Upgrades the request to a WebSocket and serves it until it closes.</summary>
    /// <param name="cancellationToken">The client went away.</param>
    [HttpGet]
    public async Task Get(CancellationToken cancellationToken)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await HttpContext.Response.WriteAsJsonAsync(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "This is a WebSocket.",
                    Detail = "Connect with a WebSocket client and subscribe to a topic, for example {\"subscribe\":\"capture.live\"}.",
                },
                cancellationToken);

            return;
        }

        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.ApplicationStopping);
        using var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
        await new LiveStreamSession(socket, topics).RunAsync(ends.Token);
    }
}
