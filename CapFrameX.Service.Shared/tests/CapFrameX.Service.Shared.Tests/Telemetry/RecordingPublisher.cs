using CapFrameX.Service.Core.Bridge;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

/// <summary>Keeps what would have gone onto the event stream.</summary>
internal sealed class RecordingPublisher : IBridgeEventPublisher
{
    public List<(string Type, object Payload)> Events { get; } = [];

    public IEnumerable<T> Payloads<T>(string type) =>
        Events.Where(item => item.Type == type).Select(item => (T)item.Payload);

    public void Publish(string type, object payload, int version = 1) => Events.Add((type, payload));
}
