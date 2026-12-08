using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Security;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>The live stream: a WebSocket, guarded like every route, that carries the capture's frames.</summary>
public sealed class LiveStreamEndpointTests : IAsyncLifetime
{
    private readonly CaptureApiFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    private WebSocketClient Client(string? origin = null)
    {
        var client = ((TestServer)_factory.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()).CreateWebSocketClient();
        client.ConfigureRequest = request =>
        {
            request.Headers.Host = GuardedApiFactory.OwnHost;

            if (origin is not null)
            {
                request.Headers.Origin = origin;
            }
        };

        return client;
    }

    private static Uri Stream(string? token) =>
        new($"ws://localhost/api/stream{(token is null ? string.Empty : $"?{LocalApiGuard.TokenQueryName}={token}")}");

    [Fact]
    public async Task Without_the_token_the_socket_is_refused()
    {
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => Client().ConnectAsync(Stream(null), CancellationToken.None));

        Assert.Contains("401", failure.Message);
    }

    [Fact]
    public async Task A_foreign_origin_is_refused()
    {
        var failure = await Assert.ThrowsAnyAsync<Exception>(
            () => Client("https://evil.example").ConnectAsync(Stream(GuardedApiFactory.Token), CancellationToken.None));

        Assert.Contains("403", failure.Message);
    }

    [Fact]
    public async Task A_subscriber_receives_the_targets_frames_in_batches()
    {
        _factory.Source.Processes.Add(new PresentingProcess(4242, "Game"));

        using var socket = await Client("http://localhost:4200").ConnectAsync(Stream(GuardedApiFactory.Token), CancellationToken.None);
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"subscribe\":\"capture.live\"}"), WebSocketMessageType.Text, true, CancellationToken.None);

        var capture = _factory.Services.GetRequiredService<CaptureOrchestrator>();
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!_factory.Source.IsSubscribed(4242))
        {
            Assert.True(DateTime.UtcNow < deadline, "the subscription did not bring the target's frames");
            await Task.Delay(5);
        }

        _factory.Source.Present(4242, 10, TimeSpan.FromMilliseconds(500));

        while (capture.FramesReceived < 50)
        {
            Assert.True(DateTime.UtcNow < deadline, "the frames did not arrive");
            await Task.Delay(5);
        }

        // The target's subscription is up a moment before the topic listens to it, so the frames
        // above may all pass before it does. A game keeps presenting; so does the test, until a
        // batch arrives.
        var buffer = new byte[256 * 1024];
        var receiving = socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
        var waitUntil = DateTime.UtcNow.AddSeconds(8);

        while (!receiving.IsCompleted)
        {
            Assert.True(DateTime.UtcNow < waitUntil, "no batch arrived");
            _factory.Source.Present(4242, 10, TimeSpan.FromMilliseconds(70));
            await Task.Delay(10);
        }

        var result = await receiving;

        using var message = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count));
        Assert.Equal("capture.live", message.RootElement.GetProperty("topic").GetString());

        var payload = message.RootElement.GetProperty("payload");
        Assert.Equal(4242, payload.GetProperty("processId").GetInt32());
        Assert.True(payload.GetProperty("frameTimes").GetArrayLength() > 0);
        Assert.Equal(10, payload.GetProperty("frameTimes")[0].GetDouble());

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
    }
}
