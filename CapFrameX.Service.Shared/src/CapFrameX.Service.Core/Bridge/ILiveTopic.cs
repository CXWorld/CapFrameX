namespace CapFrameX.Service.Core.Bridge;

/// <summary>
/// One kind of live data the WebSocket stream (<c>/api/stream</c>) carries: the capture's frame
/// times and metrics, later the sensor snapshots.
/// </summary>
/// <remarks>
/// A client subscribes to a topic by its <see cref="Name"/>; the topic then produces for that
/// client until the subscription is disposed - when the client unsubscribes, closes the view or
/// drops the connection. A topic does its expensive work only while it has subscribers, so a view
/// that is closed costs nothing (architecture plan 8.1).
/// </remarks>
public interface ILiveTopic
{
    /// <summary>The name a client subscribes with, for example <c>capture.live</c>.</summary>
    string Name { get; }

    /// <summary>Starts producing for one subscriber.</summary>
    /// <param name="publish">Receives each payload; called on a background thread, at the topic's own cadence.</param>
    /// <returns>Stops producing when disposed.</returns>
    IDisposable Subscribe(Action<object> publish);
}
