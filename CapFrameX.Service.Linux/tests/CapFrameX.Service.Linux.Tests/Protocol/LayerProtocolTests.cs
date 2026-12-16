using System.Buffers.Binary;
using System.Text;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Tests.Protocol;

/// <summary>
/// The wire format is fixed by the native <c>common.h</c>, and decoding it is pure byte work, so
/// it is pinned down here on any machine rather than only on the Linux box that has a layer.
/// </summary>
public sealed class LayerProtocolTests
{
    private static byte[] Message(LayerMessageType type, ReadOnlySpan<byte> payload, ulong timestampNs = 42)
    {
        var buffer = new byte[LayerMessageHeader.Size + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)type);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), (uint)payload.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(8), timestampNs);
        payload.CopyTo(buffer.AsSpan(LayerMessageHeader.Size));
        return buffer;
    }

    private static byte[] Frame(
        ulong frameNumber = 1,
        ulong timestampNs = 1_000_000_000,
        float frametimeMs = 16.6f,
        float fps = 60f,
        int processId = 4711,
        ulong actualPresentTimeNs = 0,
        float msUntilRenderComplete = 0,
        float msUntilDisplayed = 0,
        float actualFrametimeMs = 0)
    {
        var buffer = new byte[LayerFrameData.Size];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, frameNumber);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(8), timestampNs);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(16), frametimeMs);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(20), fps);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(24), processId);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(28), actualPresentTimeNs);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(36), msUntilRenderComplete);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(40), msUntilDisplayed);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(44), actualFrametimeMs);
        return buffer;
    }

    [Fact]
    public void Wire_sizes_match_the_native_header()
    {
        Assert.Equal(16, LayerMessageHeader.Size);
        Assert.Equal(52, LayerFrameData.Size);
    }

    [Fact]
    public void Reads_one_message()
    {
        var reader = new LayerProtocolReader();
        reader.Append(Message(LayerMessageType.FrametimeData, Frame()));

        Assert.True(reader.TryReadMessage(out var header, out var payload));

        Assert.Equal(LayerMessageType.FrametimeData, header.Type);
        Assert.Equal((uint)LayerFrameData.Size, header.PayloadSize);
        Assert.Equal(42UL, header.TimestampNs);
        Assert.Equal(LayerFrameData.Size, payload.Length);
        Assert.Equal(0, reader.PendingBytes);
    }

    [Fact]
    public void Message_split_across_reads_is_reassembled()
    {
        var message = Message(LayerMessageType.FrametimeData, Frame(processId: 99));
        var reader = new LayerProtocolReader();

        reader.Append(message.AsSpan(0, 7));
        Assert.False(reader.TryReadMessage(out _, out _));

        reader.Append(message.AsSpan(7, 20));
        Assert.False(reader.TryReadMessage(out _, out _));

        reader.Append(message.AsSpan(27));
        Assert.True(reader.TryReadMessage(out var header, out var payload));

        Assert.Equal(LayerMessageType.FrametimeData, header.Type);
        Assert.True(LayerFrameData.TryRead(payload.Span, out var frame));
        Assert.Equal(99, frame.ProcessId);
    }

    [Fact]
    public void Several_messages_in_one_read_are_taken_in_order()
    {
        var reader = new LayerProtocolReader();
        reader.Append([.. Message(LayerMessageType.LayerHello, []),
                       .. Message(LayerMessageType.FrametimeData, Frame()),
                       .. Message(LayerMessageType.Ping, [])]);

        Assert.True(reader.TryReadMessage(out var first, out _));
        Assert.True(reader.TryReadMessage(out var second, out _));
        Assert.True(reader.TryReadMessage(out var third, out _));
        Assert.False(reader.TryReadMessage(out _, out _));

        Assert.Equal(LayerMessageType.LayerHello, first.Type);
        Assert.Equal(LayerMessageType.FrametimeData, second.Type);
        Assert.Equal(LayerMessageType.Ping, third.Type);
    }

    [Fact]
    public void Several_messages_in_one_read_keep_their_own_payloads()
    {
        // The usual case at a high frame rate. A reader that compacts its buffer while handing a
        // payload out returns the bytes of the next message in its place.
        var reader = new LayerProtocolReader();
        reader.Append([.. Message(LayerMessageType.FrametimeData, Frame(frameNumber: 1)),
                       .. Message(LayerMessageType.FrametimeData, Frame(frameNumber: 2)),
                       .. Message(LayerMessageType.FrametimeData, Frame(frameNumber: 3))]);

        var numbers = new List<ulong>();
        var payloads = new List<ReadOnlyMemory<byte>>();

        while (reader.TryReadMessage(out _, out var payload))
        {
            Assert.True(LayerFrameData.TryRead(payload.Span, out var frame));
            numbers.Add(frame.FrameNumber);
            payloads.Add(payload);
        }

        Assert.Equal([1UL, 2UL, 3UL], numbers);

        // A payload stays readable until the next append, also after later messages were taken.
        Assert.True(LayerFrameData.TryRead(payloads[0].Span, out var first));
        Assert.Equal(1UL, first.FrameNumber);
        Assert.Equal(0, reader.PendingBytes);
    }

    [Fact]
    public void The_rest_of_a_read_is_joined_with_the_next_one()
    {
        var second = Message(LayerMessageType.FrametimeData, Frame(frameNumber: 2));
        var reader = new LayerProtocolReader(initialCapacity: LayerMessageHeader.Size);

        reader.Append([.. Message(LayerMessageType.FrametimeData, Frame(frameNumber: 1)), .. second.AsSpan(0, 30)]);

        Assert.True(reader.TryReadMessage(out _, out var payload));
        Assert.True(LayerFrameData.TryRead(payload.Span, out var frame));
        Assert.Equal(1UL, frame.FrameNumber);
        Assert.False(reader.TryReadMessage(out _, out _));
        Assert.Equal(30, reader.PendingBytes);

        reader.Append(second.AsSpan(30));

        Assert.True(reader.TryReadMessage(out _, out payload));
        Assert.True(LayerFrameData.TryRead(payload.Span, out frame));
        Assert.Equal(2UL, frame.FrameNumber);
        Assert.Equal(0, reader.PendingBytes);
    }

    [Fact]
    public void Empty_payload_is_a_complete_message()
    {
        var reader = new LayerProtocolReader();
        reader.Append(Message(LayerMessageType.Ping, []));

        Assert.True(reader.TryReadMessage(out var header, out var payload));

        Assert.Equal(LayerMessageType.Ping, header.Type);
        Assert.Equal(0, payload.Length);
    }

    [Fact]
    public void Implausible_payload_length_is_rejected_instead_of_allocated()
    {
        var reader = new LayerProtocolReader();
        var header = new byte[LayerMessageHeader.Size];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)LayerMessageType.FrametimeData);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), uint.MaxValue);
        reader.Append(header);

        Assert.Throws<InvalidDataException>(() => reader.TryReadMessage(out _, out _));
    }

    [Fact]
    public void Frame_batch_is_read_completely()
    {
        var reader = new LayerProtocolReader();
        byte[] batch = [.. Frame(frameNumber: 1), .. Frame(frameNumber: 2), .. Frame(frameNumber: 3)];
        reader.Append(Message(LayerMessageType.FrametimeData, batch));
        reader.TryReadMessage(out _, out var payload);

        var frames = LayerProtocolReader.ReadFrames(payload).ToArray();

        Assert.Equal([1UL, 2UL, 3UL], frames.Select(f => f.FrameNumber));
    }

    [Fact]
    public void Trailing_partial_frame_is_ignored()
    {
        byte[] batch = [.. Frame(frameNumber: 1), .. Frame().AsSpan(0, 10).ToArray()];

        var frames = LayerProtocolReader.ReadFrames(batch).ToArray();

        Assert.Equal(1UL, Assert.Single(frames).FrameNumber);
    }

    [Fact]
    public void Frame_fields_are_read_from_their_native_offsets()
    {
        var bytes = Frame(
            frameNumber: 7,
            timestampNs: 123_456_789_000,
            frametimeMs: 8.25f,
            fps: 121.2f,
            processId: 31337,
            actualPresentTimeNs: 123_456_790_000,
            msUntilRenderComplete: 3.5f,
            msUntilDisplayed: 4.25f,
            actualFrametimeMs: 8.5f);

        Assert.True(LayerFrameData.TryRead(bytes, out var frame));

        Assert.Equal(7UL, frame.FrameNumber);
        Assert.Equal(123_456_789_000UL, frame.TimestampNs);
        Assert.Equal(8.25f, frame.FrametimeMs);
        Assert.Equal(121.2f, frame.Fps, 3);
        Assert.Equal(31337, frame.ProcessId);
        Assert.Equal(123_456_790_000UL, frame.ActualPresentTimeNs);
        Assert.Equal(3.5f, frame.MsUntilRenderComplete);
        Assert.Equal(4.25f, frame.MsUntilDisplayed);
        Assert.Equal(8.5f, frame.ActualFrametimeMs);
    }

    [Fact]
    public void Truncated_buffers_are_not_decoded()
    {
        Assert.False(LayerFrameData.TryRead(new byte[LayerFrameData.Size - 1], out _));
        Assert.False(LayerMessageHeader.TryRead(new byte[LayerMessageHeader.Size - 1], out _));
        Assert.False(LayerGameInfo.TryRead(new byte[LayerGameInfo.Size - 1], out _));
        Assert.False(LayerGameInfo.TryReadProcessId(new byte[3], out _));
    }

    [Fact]
    public void Game_fields_are_read_from_their_native_offsets()
    {
        // GameDetectedPayload of common.h: pid_t, game_name[256], exe_path[PATH_MAX], launcher[256],
        // gpu_name[256], two uint32_t, uint8_t and three bytes of padding.
        var bytes = new byte[4880];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, 31337);
        Encoding.UTF8.GetBytes("Cyberpunk2077.e").CopyTo(bytes, 4);
        Encoding.UTF8.GetBytes("/home/gamer/.steam/steam/steamapps/common/Proton 9.0/files/bin/wine64-preloader").CopyTo(bytes, 260);
        Encoding.UTF8.GetBytes("Steam > Proton").CopyTo(bytes, 4356);
        Encoding.UTF8.GetBytes("AMD Radeon RX 9070 XT (RADV GFX1201)").CopyTo(bytes, 4612);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4868), 3840);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4872), 2160);
        bytes[4876] = 1;

        Assert.Equal(4880, LayerGameInfo.Size);
        Assert.True(LayerGameInfo.TryRead(bytes, out var game));

        Assert.Equal(31337, game.ProcessId);
        Assert.Equal("Cyberpunk2077.e", game.Name);
        Assert.Equal("/home/gamer/.steam/steam/steamapps/common/Proton 9.0/files/bin/wine64-preloader", game.ExecutablePath);
        Assert.Equal("Steam > Proton", game.Launcher);
        Assert.Equal("AMD Radeon RX 9070 XT (RADV GFX1201)", game.GpuName);
        Assert.Equal(3840u, game.ResolutionWidth);
        Assert.Equal(2160u, game.ResolutionHeight);
        Assert.True(game.PresentTimingSupported);

        Assert.True(LayerGameInfo.TryReadProcessId(bytes.AsSpan(0, 4), out var processId));
        Assert.Equal(31337, processId);
    }

    [Fact]
    public void A_name_field_without_terminator_ends_with_the_field()
    {
        var bytes = new byte[LayerGameInfo.Size];
        bytes.AsSpan(4, LayerGameInfo.NameLength).Fill((byte)'x');
        bytes.AsSpan(4 + LayerGameInfo.NameLength, LayerGameInfo.PathLength).Fill((byte)'/');

        Assert.True(LayerGameInfo.TryRead(bytes, out var game));

        Assert.Equal(new string('x', LayerGameInfo.NameLength), game.Name);
        Assert.Equal(new string('/', LayerGameInfo.PathLength), game.ExecutablePath);
        Assert.Equal(string.Empty, game.Launcher);
    }

    [Fact]
    public void Client_messages_are_one_buffer_of_header_and_payload()
    {
        var status = LayerMessageWriter.StatusRequest(timestampNs: 7);
        var start = LayerMessageWriter.StartCapture(31337, timestampNs: 9);

        Assert.Equal(LayerMessageHeader.Size, status.Length);
        Assert.True(LayerMessageHeader.TryRead(status, out var statusHeader));
        Assert.Equal(new LayerMessageHeader(LayerMessageType.StatusRequest, 0, 7), statusHeader);

        // The daemon reads the payload as a pid_t: four bytes, little endian.
        Assert.Equal(LayerMessageHeader.Size + 4, start.Length);
        Assert.True(LayerMessageHeader.TryRead(start, out var startHeader));
        Assert.Equal(new LayerMessageHeader(LayerMessageType.StartCapture, 4, 9), startHeader);
        Assert.Equal(31337, BinaryPrimitives.ReadInt32LittleEndian(start.AsSpan(LayerMessageHeader.Size)));
    }
}
