using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CapFrameX.Service.Core.Bridge;

namespace CapFrameX.Service.Api.Services;

/// <summary>
/// One client of the live stream: what it subscribed to, and the messages on their way to it.
/// </summary>
/// <remarks>
/// <para>
/// A client sends <c>{"subscribe":"capture.live"}</c> and <c>{"unsubscribe":"capture.live"}</c>;
/// the service answers with <c>{"topic":"capture.live","payload":{...}}</c> at the topic's cadence.
/// Every subscription ends with the connection, so a view that closes - or a frontend that crashes -
/// leaves nothing running.
/// </para>
/// <para>
/// Messages are JSON text. The plan names binary batches; at 15 batches a second of one target's
/// frames a batch is a few kilobytes on loopback, and text keeps the protocol readable in a browser's
/// developer tools. A topic that needs more can send binary later without changing the others.
/// </para>
/// <para>
/// The queue to the client is bounded and drops the oldest message when full: a client that cannot
/// keep up gets fewer batches, and the service does not keep memory for it.
/// </para>
/// </remarks>
public sealed class LiveStreamSession
{
    /// <summary>Messages kept for a client that is behind.</summary>
    public const int QueueLength = 64;

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web);

    private readonly WebSocket _socket;
    private readonly Dictionary<string, ILiveTopic> _topics;
    private readonly Dictionary<string, IDisposable> _subscriptions = new(StringComparer.Ordinal);
    private readonly Channel<string> _outbox = Channel.CreateBounded<string>(new BoundedChannelOptions(QueueLength)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
    });

    /// <summary>Creates a session over an accepted socket.</summary>
    /// <param name="socket">The client's socket.</param>
    /// <param name="topics">Every topic the service offers.</param>
    public LiveStreamSession(WebSocket socket, IEnumerable<ILiveTopic> topics)
    {
        _socket = socket;
        _topics = topics.ToDictionary(topic => topic.Name, StringComparer.Ordinal);
    }

    /// <summary>Serves the client until it closes the connection or the service stops.</summary>
    /// <param name="cancellationToken">Ends the session.</param>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sending = SendAsync(stop.Token);

        try
        {
            await ReceiveAsync(stop.Token);
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The client went away, or the service is stopping.
        }
        finally
        {
            lock (_subscriptions)
            {
                foreach (var subscription in _subscriptions.Values)
                {
                    subscription.Dispose();
                }

                _subscriptions.Clear();
            }

            _outbox.Writer.TryComplete();
            await stop.CancelAsync();

            try
            {
                await sending;
            }
            catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
            {
                // Already closing.
            }
        }

        if (_socket.State == WebSocketState.CloseReceived)
        {
            await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }
    }

    private async Task ReceiveAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];

        while (_socket.State == WebSocketState.Open)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;

            do
            {
                result = await _socket.ReceiveAsync(buffer, cancellationToken);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                message.Write(buffer, 0, result.Count);

                // A command is a few dozen bytes; anything far larger is not one.
                if (message.Length > 64 * 1024)
                {
                    return;
                }
            }
            while (!result.EndOfMessage);

            Handle(message.ToArray());
        }
    }

    private void Handle(byte[] message)
    {
        Command? command;

        try
        {
            command = JsonSerializer.Deserialize<Command>(message, Format);
        }
        catch (JsonException)
        {
            return;
        }

        if (command?.Subscribe is { } subscribe && _topics.TryGetValue(subscribe, out var topic))
        {
            lock (_subscriptions)
            {
                if (!_subscriptions.ContainsKey(subscribe))
                {
                    _subscriptions[subscribe] = topic.Subscribe(payload => Enqueue(subscribe, payload));
                }
            }
        }

        if (command?.Unsubscribe is { } unsubscribe)
        {
            lock (_subscriptions)
            {
                if (_subscriptions.Remove(unsubscribe, out var subscription))
                {
                    subscription.Dispose();
                }
            }
        }
    }

    private void Enqueue(string topic, object payload) =>
        _outbox.Writer.TryWrite(JsonSerializer.Serialize(new Message(topic, payload), Format));

    private async Task SendAsync(CancellationToken cancellationToken)
    {
        await foreach (var text in _outbox.Reader.ReadAllAsync(cancellationToken))
        {
            if (_socket.State != WebSocketState.Open)
            {
                return;
            }

            await _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }
    }

    private sealed record Command(string? Subscribe, string? Unsubscribe);

    private sealed record Message(string Topic, object Payload);
}
