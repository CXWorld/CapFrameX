using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Overlay.Protocol;

/// <summary>The messages of the overlay protocol that the service sends or is sent (<c>CFX_MSG_OVERLAY_*</c>).</summary>
public enum OverlayMessageType : uint
{
    /// <summary>First message of the publisher.</summary>
    ClientHello = 0x401,

    /// <summary>Which process shows the overlay, and whether it is visible.</summary>
    Target = 0x402,

    /// <summary>Size and place.</summary>
    Options = 0x403,

    /// <summary>The values of a refresh.</summary>
    Values = 0x404,

    /// <summary>A scene of so many bytes follows.</summary>
    SceneBegin = 0x405,

    /// <summary>The next bytes of the scene.</summary>
    SceneData = 0x406,

    /// <summary>The scene is complete.</summary>
    SceneEnd = 0x407,

    /// <summary>The daemon's answer to the hello.</summary>
    ClientWelcome = 0x481,

    /// <summary>A process with the overlay layer, new or changed.</summary>
    Process = 0x482,

    /// <summary>Its layer disconnected.</summary>
    ProcessGone = 0x483,
}

/// <summary>What a layer does with the overlay (<c>CFX_OVERLAY_REPORT_*</c>).</summary>
public enum OverlayReportState : uint
{
    /// <summary>It said nothing yet.</summary>
    None = 0,

    /// <summary>It is composited into the process' presents.</summary>
    Drawing = 1,

    /// <summary>It was, and is hidden now.</summary>
    Hidden = 2,

    /// <summary>The scene cannot be used; the one before it stays.</summary>
    Rejected = 3,

    /// <summary>The layer cannot composite into this process.</summary>
    Failed = 4,
}

/// <summary>A process with the overlay layer, as the daemon describes it (<c>cfx_overlay_process</c>).</summary>
/// <param name="ProcessId">The process.</param>
/// <param name="State">What its layer does with the overlay.</param>
/// <param name="Width">Width of the swap chain the overlay is composited into; 0 while unknown.</param>
/// <param name="Height">Its height.</param>
/// <param name="SceneRevision">The scene the state is about.</param>
/// <param name="Detail">Why, in words; empty when there is nothing to say.</param>
public sealed record OverlayProcess(
    int ProcessId,
    OverlayReportState State,
    int Width,
    int Height,
    ulong SceneRevision,
    string Detail)
{
    /// <summary>Reads the message. Returns <c>false</c> when it is too short.</summary>
    /// <param name="payload">The payload.</param>
    /// <param name="process">The process when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> payload, out OverlayProcess process)
    {
        if (payload.Length < OverlayProtocol.Process.Size)
        {
            process = null!;

            return false;
        }

        var report = payload.Slice(OverlayProtocol.Process.Report.Offset, OverlayProtocol.Process.Report.Size);

        process = new OverlayProcess(
            OverlayProtocol.Process.Pid.ReadInt32(payload),
            (OverlayReportState)OverlayProtocol.Report.State.ReadUInt32(report),
            (int)Math.Min(OverlayProtocol.Report.Width.ReadUInt32(report), int.MaxValue),
            (int)Math.Min(OverlayProtocol.Report.Height.ReadUInt32(report), int.MaxValue),
            OverlayProtocol.Report.SceneRevision.ReadUInt64(report),
            OverlayProtocol.Report.Detail.ReadText(report));

        return true;
    }
}

/// <summary>Builds the messages the service sends, each a header and its payload in one buffer.</summary>
public static class OverlayMessageWriter
{
    /// <summary>The first message: this service publishes the overlay.</summary>
    public static byte[] Hello()
    {
        var message = Begin(OverlayMessageType.ClientHello, OverlayProtocol.ClientHello.Size, out var payload);

        OverlayProtocol.ClientHello.OverlayVersion.Write(payload, OverlayProtocol.Version);

        return message;
    }

    /// <summary>Which process shows the overlay, and whether it is visible there.</summary>
    /// <param name="processId">The process; 0 for none.</param>
    /// <param name="visible">Whether it is visible.</param>
    public static byte[] Target(int processId, bool visible)
    {
        var message = Begin(OverlayMessageType.Target, OverlayProtocol.Target.Size, out var payload);

        OverlayProtocol.Target.Pid.Write(payload, processId);
        OverlayProtocol.Target.Visible.Write(payload, visible ? 1u : 0u);

        return message;
    }

    /// <summary>Size and place; what lies outside the protocol's bounds is brought inside.</summary>
    /// <param name="options">The options.</param>
    public static byte[] Options(OverlayOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var message = Begin(OverlayMessageType.Options, OverlayProtocol.Options.Size, out var payload);

        OverlayProtocol.Options.ZoomPercent.Write(payload, (uint)Math.Clamp(options.ZoomPercent, OverlayProtocol.MinZoom, OverlayProtocol.MaxZoom));
        OverlayProtocol.Options.Anchor.Write(payload, options.Anchor switch
        {
            OverlayAnchor.TopRight => OverlayProtocol.AnchorTopRight,
            OverlayAnchor.BottomLeft => OverlayProtocol.AnchorBottomLeft,
            OverlayAnchor.BottomRight => OverlayProtocol.AnchorBottomRight,
            OverlayAnchor.TopCenter => OverlayProtocol.AnchorTopCenter,
            _ => OverlayProtocol.AnchorTopLeft,
        });
        OverlayProtocol.Options.MarginX.Write(payload, (uint)Math.Clamp(options.MarginX, 0, OverlayProtocol.MaxMargin));
        OverlayProtocol.Options.MarginY.Write(payload, (uint)Math.Clamp(options.MarginY, 0, OverlayProtocol.MaxMargin));
        OverlayProtocol.Options.Flags.Write(payload, options.ScaleWithResolution ? OverlayProtocol.OptionResolutionScale : 0u);

        return message;
    }

    /// <summary>The values of a refresh.</summary>
    /// <param name="values">The JSON object, at most <see cref="OverlayProtocol.MaxValues"/> bytes.</param>
    /// <param name="revision">Their number.</param>
    public static byte[] Values(ReadOnlySpan<byte> values, ulong revision)
    {
        var message = Begin(OverlayMessageType.Values, OverlayProtocol.Revision.Size + values.Length, out var payload);

        OverlayProtocol.Revision.Number.Write(payload, revision);
        values.CopyTo(payload[OverlayProtocol.Revision.Size..]);

        return message;
    }

    /// <summary>Sends a scene, in pieces the daemon takes.</summary>
    /// <param name="stream">The connection.</param>
    /// <param name="file">The scene file.</param>
    /// <param name="revision">Its number, the one in the file.</param>
    /// <param name="cancellationToken">Gives up.</param>
    public static async Task WriteSceneAsync(Stream stream, ReadOnlyMemory<byte> file, ulong revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var begin = Begin(OverlayMessageType.SceneBegin, OverlayProtocol.SceneRef.Size, out var payload);

        OverlayProtocol.SceneRef.Revision.Write(payload, revision);
        OverlayProtocol.SceneRef.SceneSize.Write(payload, (uint)file.Length);
        await stream.WriteAsync(begin, cancellationToken);

        for (var offset = 0; offset < file.Length; offset += OverlayProtocol.MaxRequest)
        {
            var piece = file.Slice(offset, Math.Min(OverlayProtocol.MaxRequest, file.Length - offset));

            await stream.WriteAsync(Message(OverlayMessageType.SceneData, piece.Span), cancellationToken);
        }

        var end = Begin(OverlayMessageType.SceneEnd, OverlayProtocol.Revision.Size, out payload);

        OverlayProtocol.Revision.Number.Write(payload, revision);
        await stream.WriteAsync(end, cancellationToken);
    }

    private static byte[] Message(OverlayMessageType type, ReadOnlySpan<byte> content)
    {
        var message = Begin(type, content.Length, out var payload);

        content.CopyTo(payload);

        return message;
    }

    private static byte[] Begin(OverlayMessageType type, int size, out Span<byte> payload)
    {
        var message = new byte[LayerMessageHeader.Size + size];

        // The daemon does not read the time stamp of what it is sent.
        new LayerMessageHeader((LayerMessageType)type, (uint)size, 0).Write(message);
        payload = message.AsSpan(LayerMessageHeader.Size);

        return message;
    }
}

/// <summary>One message of the daemon.</summary>
/// <param name="Type">Its type.</param>
/// <param name="Payload">Its payload.</param>
public readonly record struct OverlayMessage(OverlayMessageType Type, byte[] Payload);

/// <summary>Cuts the daemon's byte stream into messages.</summary>
/// <param name="stream">The connection.</param>
public sealed class OverlayMessageReader(Stream stream)
{
    private readonly byte[] _header = new byte[LayerMessageHeader.Size];

    /// <summary>The next message, or <c>null</c> when the daemon closed the connection.</summary>
    /// <param name="cancellationToken">Gives up; the stream cannot be read on after that.</param>
    /// <exception cref="InvalidDataException">What arrives is not the protocol.</exception>
    public async Task<OverlayMessage?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await stream.ReadAtLeastAsync(_header, _header.Length, throwOnEndOfStream: false, cancellationToken) < _header.Length
                || !LayerMessageHeader.TryRead(_header, out var header))
            {
                return null;
            }

            if (header.PayloadSize > LayerProtocol.MaxClientPayload)
            {
                throw new InvalidDataException("The CapFrameX daemon sent a message of an impossible size.");
            }

            var payload = new byte[header.PayloadSize];

            return await stream.ReadAtLeastAsync(payload, payload.Length, throwOnEndOfStream: false, cancellationToken) < payload.Length
                ? null
                : new OverlayMessage((OverlayMessageType)(uint)header.Type, payload);
        }
        catch (IOException)
        {
            return null; // reset by the daemon
        }
    }
}
