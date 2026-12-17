using CapFrameX.Service.Linux.Capture.Protocol;
using CapFrameX.Service.Linux.Tests.Daemon;

namespace CapFrameX.Service.Linux.Tests.Protocol;

/// <summary>
/// The wire format is fixed by <c>capframex_protocol.h</c>, and decoding it is pure byte work, so
/// it is pinned down here on any machine rather than only on the Linux box that has a daemon.
/// </summary>
/// <remarks>
/// The bytes come from <see cref="DaemonWire"/>, which writes them at offsets typed in by hand;
/// that the readers' own offsets are the C compiler's is what <see cref="LayerProtocolLayoutTests"/>
/// checks.
/// </remarks>
public sealed class LayerProtocolTests
{
    private const uint Later = 0x2f0;

    private static byte[] Frames(params ulong[] numbers) =>
        DaemonWire.FramesMessage(4711, 0, [.. numbers.Select(number => DaemonWire.Frame(number, 1_000_000_000 + (number * 10_000_000)))]);

    private static ulong FirstFrameNumber(ReadOnlyMemory<byte> payload)
    {
        Assert.True(LayerFramesHeader.TryRead(payload.Span, out _));
        Assert.True(LayerFrame.TryRead(LayerFramesHeader.Frame(payload.Span, 0), out var frame));

        return frame.FrameNumber;
    }

    [Fact]
    public void Reads_one_message()
    {
        var reader = new LayerProtocolReader();
        reader.Append(DaemonWire.Message(DaemonWire.GoneType, new byte[8], timestampNs: 42));

        Assert.True(reader.TryReadMessage(out var header, out var payload));

        Assert.Equal(new LayerMessageHeader(LayerMessageType.ProcessGone, 8, 42), header);
        Assert.Equal(8, payload.Length);
        Assert.Equal(0, reader.PendingBytes);
    }

    [Fact]
    public void Message_split_across_reads_is_reassembled()
    {
        var message = Frames(99);
        var reader = new LayerProtocolReader();

        reader.Append(message.AsSpan(0, 7));
        Assert.False(reader.TryReadMessage(out _, out _));

        reader.Append(message.AsSpan(7, 20));
        Assert.False(reader.TryReadMessage(out _, out _));

        reader.Append(message.AsSpan(27));
        Assert.True(reader.TryReadMessage(out var header, out var payload));

        Assert.Equal(LayerMessageType.Frames, header.Type);
        Assert.Equal(99UL, FirstFrameNumber(payload));
    }

    [Fact]
    public void Several_messages_in_one_read_are_taken_in_order()
    {
        var reader = new LayerProtocolReader();
        reader.Append([.. DaemonWire.Welcome(2, accepted: true, daemonVersion: 1),
                       .. Frames(1),
                       .. DaemonWire.Gone(4711)]);

        Assert.True(reader.TryReadMessage(out var first, out _));
        Assert.True(reader.TryReadMessage(out var second, out _));
        Assert.True(reader.TryReadMessage(out var third, out _));
        Assert.False(reader.TryReadMessage(out _, out _));

        Assert.Equal(LayerMessageType.ClientWelcome, first.Type);
        Assert.Equal(LayerMessageType.Frames, second.Type);
        Assert.Equal(LayerMessageType.ProcessGone, third.Type);
    }

    [Fact]
    public void Several_messages_in_one_read_keep_their_own_payloads()
    {
        // The usual case at a high frame rate. A reader that compacts its buffer while handing a
        // payload out returns the bytes of the next message in its place.
        var reader = new LayerProtocolReader();
        reader.Append([.. Frames(1), .. Frames(2), .. Frames(3)]);

        var numbers = new List<ulong>();
        var payloads = new List<ReadOnlyMemory<byte>>();

        while (reader.TryReadMessage(out _, out var payload))
        {
            numbers.Add(FirstFrameNumber(payload));
            payloads.Add(payload);
        }

        Assert.Equal([1UL, 2UL, 3UL], numbers);

        // A payload stays readable until the next append, also after later messages were taken.
        Assert.Equal(1UL, FirstFrameNumber(payloads[0]));
        Assert.Equal(0, reader.PendingBytes);
    }

    [Fact]
    public void The_rest_of_a_read_is_joined_with_the_next_one()
    {
        var second = Frames(2);
        var reader = new LayerProtocolReader(initialCapacity: LayerMessageHeader.Size);

        reader.Append([.. Frames(1), .. second.AsSpan(0, 30)]);

        Assert.True(reader.TryReadMessage(out _, out var payload));
        Assert.Equal(1UL, FirstFrameNumber(payload));
        Assert.False(reader.TryReadMessage(out _, out _));
        Assert.Equal(30, reader.PendingBytes);

        reader.Append(second.AsSpan(30));

        Assert.True(reader.TryReadMessage(out _, out payload));
        Assert.Equal(2UL, FirstFrameNumber(payload));
        Assert.Equal(0, reader.PendingBytes);
    }

    [Fact]
    public void Empty_payload_is_a_complete_message()
    {
        var reader = new LayerProtocolReader();
        reader.Append(DaemonWire.Message(Later, []));

        Assert.True(reader.TryReadMessage(out var header, out var payload));

        Assert.Equal((LayerMessageType)Later, header.Type);
        Assert.Equal(0, payload.Length);
    }

    [Fact]
    public void A_message_of_an_unknown_type_is_handed_out_whole_so_that_it_can_be_skipped()
    {
        var reader = new LayerProtocolReader();
        reader.Append([.. DaemonWire.Message(Later, new byte[777]), .. DaemonWire.Gone(1)]);

        Assert.True(reader.TryReadMessage(out var unknown, out var payload));
        Assert.Equal(777, payload.Length);
        Assert.False(Enum.IsDefined(unknown.Type));

        Assert.True(reader.TryReadMessage(out var next, out _));
        Assert.Equal(LayerMessageType.ProcessGone, next.Type);
    }

    [Fact]
    public void The_largest_payload_the_protocol_allows_is_read_and_one_byte_more_is_not()
    {
        Assert.Equal(65536, LayerProtocolReader.MaxPayloadSize);

        var reader = new LayerProtocolReader();
        reader.Append(DaemonWire.Message(Later, new byte[LayerProtocolReader.MaxPayloadSize]));

        Assert.True(reader.TryReadMessage(out _, out var payload));
        Assert.Equal(LayerProtocolReader.MaxPayloadSize, payload.Length);

        reader.Append(DaemonWire.Header(Later, LayerProtocolReader.MaxPayloadSize + 1));

        Assert.Throws<InvalidDataException>(() => reader.TryReadMessage(out _, out _));
    }

    [Fact]
    public void Implausible_payload_length_is_rejected_instead_of_allocated()
    {
        var reader = new LayerProtocolReader();
        reader.Append(DaemonWire.Header(DaemonWire.FramesType, uint.MaxValue));

        var exception = Assert.Throws<InvalidDataException>(() => reader.TryReadMessage(out _, out _));

        Assert.Contains(uint.MaxValue.ToString(), exception.Message);
    }

    [Fact]
    public void The_header_is_written_as_it_is_read()
    {
        var header = new LayerMessageHeader(LayerMessageType.ClientSubscribe, 8, 123_456_789_012);
        var bytes = new byte[LayerMessageHeader.Size];

        header.Write(bytes);

        Assert.Equal(DaemonWire.Message(DaemonWire.SubscribeType, new byte[8], 123_456_789_012).AsSpan(0, 16).ToArray(), bytes);
        Assert.True(LayerMessageHeader.TryRead(bytes, out var read));
        Assert.Equal(header, read);
        Assert.False(LayerMessageHeader.TryRead(bytes.AsSpan(0, 15), out _));
    }

    [Fact]
    public void The_welcome_is_read_field_for_field()
    {
        var accepted = DaemonWire.Welcome(2, accepted: true, daemonVersion: 20_000)[16..];
        var refused = DaemonWire.Welcome(3, accepted: false, daemonVersion: 30_000)[16..];

        Assert.True(LayerWelcome.TryRead(accepted, out var welcome));
        Assert.Equal(new LayerWelcome(2, true, 20_000), welcome);

        Assert.True(LayerWelcome.TryRead(refused, out welcome));
        Assert.Equal(new LayerWelcome(3, false, 30_000), welcome);
    }

    [Fact]
    public void A_frame_is_read_field_for_field()
    {
        var bytes = DaemonWire.RawFrame(
            number: 7,
            presentStartNs: 123_456_789_000,
            presentEndNs: 123_456_799_000,
            previousStartNs: 123_440_000_000,
            previousEndNs: 123_440_010_000,
            displayedNs: 123_470_000_000,
            renderCompleteNs: 123_460_000_000,
            swapchain: 3,
            flags: 0x80000001);

        Assert.True(LayerFrame.TryRead(bytes, out var frame));

        Assert.Equal(
            new LayerFrame(7, 123_456_789_000, 123_456_799_000, 123_440_000_000, 123_440_010_000, 123_470_000_000, 123_460_000_000, 3, 0x80000001),
            frame);
    }

    [Fact]
    public void The_frames_of_a_message_are_read_each_from_its_place()
    {
        var message = DaemonWire.FramesMessage(
            31337, 12, DaemonWire.Frame(5, 1_000_000_000), DaemonWire.Frame(6, 1_010_000_000), DaemonWire.Frame(7, 1_020_000_000));
        var payload = message.AsSpan(16);

        Assert.True(LayerFramesHeader.TryRead(payload, out var header));
        Assert.Equal(new LayerFramesHeader(31337, 3, 12), header);

        var numbers = new List<ulong>();

        for (var index = 0; index < header.Count; index++)
        {
            Assert.True(LayerFrame.TryRead(LayerFramesHeader.Frame(payload, index), out var frame));
            numbers.Add(frame.FrameNumber);
        }

        Assert.Equal([5UL, 6UL, 7UL], numbers);
    }

    [Fact]
    public void A_full_frame_message_is_read_and_nothing_larger()
    {
        var frame = DaemonWire.Frame(1, 1_000_000_000);
        byte[][] full = [.. Enumerable.Repeat(frame, 63)];
        byte[][] tooMany = [.. Enumerable.Repeat(frame, 64)];

        Assert.Equal(63, LayerProtocol.MaxFramesPerMessage);
        Assert.True(LayerFramesHeader.TryRead(DaemonWire.FramesMessage(1, 0, full).AsSpan(16), out var header));
        Assert.Equal(63, header.Count);
        Assert.False(LayerFramesHeader.TryRead(DaemonWire.FramesMessage(1, 0, tooMany).AsSpan(16), out _));
    }

    [Theory]
    [InlineData(0u, 0)]
    [InlineData(0u, 1)]
    [InlineData(1u, 0)]
    [InlineData(1u, 2)]
    [InlineData(3u, 2)]
    [InlineData(uint.MaxValue, 1)]
    public void A_frame_message_whose_count_does_not_fit_its_length_is_not_read(uint count, int frames)
    {
        byte[][] carried = [.. Enumerable.Repeat(DaemonWire.Frame(1, 1_000_000_000), frames)];
        var message = DaemonWire.FramesMessage(1, count, 0, carried);

        Assert.False(LayerFramesHeader.TryRead(message.AsSpan(16), out _));
    }

    [Fact]
    public void A_frame_message_that_ends_inside_its_header_or_a_frame_is_not_read()
    {
        var message = DaemonWire.FramesMessage(1, 0, DaemonWire.Frame(1, 1_000_000_000));

        Assert.False(LayerFramesHeader.TryRead([], out _));
        Assert.False(LayerFramesHeader.TryRead(message.AsSpan(16, 15), out _));
        Assert.False(LayerFramesHeader.TryRead(message.AsSpan(16, 16), out _));
        Assert.False(LayerFramesHeader.TryRead(message.AsSpan(16, 79), out _));
        Assert.True(LayerFramesHeader.TryRead(message.AsSpan(16, 80), out _));
        Assert.False(LayerFramesHeader.TryRead([.. message.AsSpan(16), 0], out _));
    }

    [Fact]
    public void A_process_is_read_field_for_field()
    {
        // Every number field gets its own offset as its value, so that none can stand in for another.
        var bytes = DaemonWire.ProcessInfo(
            31337,
            "Cyberpunk2077.exe",
            executablePath: "/home/gamer/.steam/steam/steamapps/common/Proton 9.0/files/bin/wine64-preloader",
            programPath: "/games/steamapps/common/Cyberpunk 2077/bin/x64/Cyberpunk2077.exe",
            applicationName: "Cyberpunk2077.exe",
            engineName: "vkd3d",
            gpuName: "AMD Radeon RX 9070 XT (RADV GFX1201)",
            launcher: "Steam > Proton");

        for (var offset = 4; offset < 72; offset += 4)
        {
            DaemonWire.Put(bytes, offset, (uint)(1000 + offset));
        }

        Assert.True(LayerProcessInfo.TryRead(bytes, out var info));

        Assert.Equal(
            new LayerProcessInfo
            {
                ProcessId = 31337,
                LayerProcessId = 1004,
                Flags = 1008,
                LayerVersion = 1012,
                PointerBits = 1016,
                SwapchainCount = 1020,
                Width = 1024,
                Height = 1028,
                Format = 1032,
                ColorSpace = 1036,
                PresentMode = 1040,
                MinImageCount = 1044,
                VendorId = 1048,
                DeviceId = 1052,
                DriverVersion = 1056,
                ApiVersion = 1060,
                EngineVersion = 1064,
                ApplicationVersion = 1068,
                Name = "Cyberpunk2077.exe",
                ExecutablePath = "/home/gamer/.steam/steam/steamapps/common/Proton 9.0/files/bin/wine64-preloader",
                ProgramPath = "/games/steamapps/common/Cyberpunk 2077/bin/x64/Cyberpunk2077.exe",
                ApplicationName = "Cyberpunk2077.exe",
                EngineName = "vkd3d",
                GpuName = "AMD Radeon RX 9070 XT (RADV GFX1201)",
                Launcher = "Steam > Proton",
            },
            info);
    }

    [Theory]
    [InlineData(0u, false)]
    [InlineData(1u, true)]
    [InlineData(2u, false)]
    [InlineData(0xffffffffu, true)]
    public void Wine_is_one_bit_of_the_flags(uint flags, bool isWine)
    {
        Assert.True(LayerProcessInfo.TryRead(DaemonWire.ProcessInfo(1, "x", flags: flags), out var info));

        Assert.Equal(isWine, info.IsWine);
    }

    [Fact]
    public void A_process_id_is_signed_as_the_kernel_has_it()
    {
        Assert.True(LayerProcessInfo.TryRead(DaemonWire.ProcessInfo(-7, "x"), out var info));
        Assert.True(LayerProcessRef.TryRead(DaemonWire.Gone(-7).AsSpan(16), out var process));

        Assert.Equal(-7, info.ProcessId);
        Assert.Equal(new LayerProcessRef(-7), process);
    }

    [Fact]
    public void Text_without_a_terminating_zero_ends_with_its_field_and_not_in_the_next_one()
    {
        var bytes = new byte[LayerProcessInfo.Size];

        // Every text field full to its last byte, each with a letter of its own.
        bytes.AsSpan(72, 256).Fill((byte)'n');
        bytes.AsSpan(328, 4096).Fill((byte)'e');
        bytes.AsSpan(4424, 4096).Fill((byte)'p');
        bytes.AsSpan(8520, 128).Fill((byte)'a');
        bytes.AsSpan(8648, 64).Fill((byte)'g');
        bytes.AsSpan(8712, 256).Fill((byte)'u');
        bytes.AsSpan(8968, 256).Fill((byte)'l');

        Assert.True(LayerProcessInfo.TryRead(bytes, out var info));

        Assert.Equal(new string('n', 256), info.Name);
        Assert.Equal(new string('e', 4096), info.ExecutablePath);
        Assert.Equal(new string('p', 4096), info.ProgramPath);
        Assert.Equal(new string('a', 128), info.ApplicationName);
        Assert.Equal(new string('g', 64), info.EngineName);
        Assert.Equal(new string('u', 256), info.GpuName);
        Assert.Equal(new string('l', 256), info.Launcher);
    }

    [Fact]
    public void Text_ends_at_its_first_zero_whatever_follows_in_the_field()
    {
        var bytes = DaemonWire.ProcessInfo(1, "vkcube");

        // Not zero-padded, as the protocol asks: what a sender left behind the name is not the name.
        "leftover"u8.CopyTo(bytes.AsSpan(72 + 7));

        Assert.True(LayerProcessInfo.TryRead(bytes, out var info));

        Assert.Equal("vkcube", info.Name);
        Assert.Equal(string.Empty, info.Launcher);
    }

    [Fact]
    public void Text_that_is_no_utf8_is_read_with_replacement_characters_and_does_not_throw()
    {
        var bytes = DaemonWire.ProcessInfo(1, "placeholder");

        // A lone continuation byte, a sequence cut off by the terminator, and bytes UTF-8 never has.
        byte[] name = [(byte)'A', 0x80, (byte)'B', 0xC3, 0];
        byte[] launcher = [0xFF, 0xFE, (byte)'x', 0];
        byte[] path = [(byte)'/', 0xE2, 0x82, 0];

        bytes.AsSpan(72, 256).Clear();
        name.CopyTo(bytes, 72);
        launcher.CopyTo(bytes, 8968);
        path.CopyTo(bytes, 328);

        Assert.True(LayerProcessInfo.TryRead(bytes, out var info));

        Assert.Equal("A\uFFFDB\uFFFD", info.Name);
        Assert.Equal("\uFFFD\uFFFDx", info.Launcher);
        Assert.Equal("/\uFFFD", info.ExecutablePath);
    }

    [Fact]
    public void Text_in_utf8_is_read_as_it_was_written()
    {
        var bytes = DaemonWire.ProcessInfo(1, "Spiel f\u00FCr Zwei \u2013 \u30B2\u30FC\u30E0.exe", launcher: "Steam > Proton");

        Assert.True(LayerProcessInfo.TryRead(bytes, out var info));

        Assert.Equal("Spiel f\u00FCr Zwei \u2013 \u30B2\u30FC\u30E0.exe", info.Name);
    }

    [Fact]
    public void A_payload_of_another_length_is_not_the_structure()
    {
        var process = DaemonWire.ProcessInfo(1, "x");

        Assert.False(LayerProcessInfo.TryRead(process.AsSpan(0, LayerProcessInfo.Size - 1), out var info));
        Assert.Null(info);
        Assert.False(LayerProcessInfo.TryRead([.. process, 0], out _));
        Assert.False(LayerProcessInfo.TryRead([], out _));

        Assert.False(LayerWelcome.TryRead(new byte[LayerWelcome.Size - 1], out _));
        Assert.False(LayerWelcome.TryRead(new byte[LayerWelcome.Size + 1], out _));
        Assert.False(LayerProcessRef.TryRead(new byte[LayerProcessRef.Size - 4], out _));
        Assert.False(LayerProcessRef.TryRead(new byte[LayerProcessRef.Size + 8], out _));

        // A frame is read from the front of what is left of its message.
        Assert.False(LayerFrame.TryRead(new byte[LayerFrame.Size - 1], out _));
        Assert.True(LayerFrame.TryRead(new byte[LayerFrame.Size + 1], out _));
    }

    [Fact]
    public void A_field_is_not_read_as_a_type_of_another_size()
    {
        var bytes = new byte[LayerFrame.Size];

        Assert.Throws<InvalidOperationException>(() => LayerProtocol.Frame.FrameNumber.ReadUInt32(bytes));
        Assert.Throws<InvalidOperationException>(() => LayerProtocol.Frame.SwapchainId.ReadUInt64(bytes));
        Assert.Throws<InvalidOperationException>(() => LayerProtocol.ProcessInfo.Name.ReadInt32(new byte[LayerProcessInfo.Size]));
        Assert.Throws<InvalidOperationException>(() => LayerProtocol.Frame.SwapchainId.Write(bytes, 1UL));
    }

    [Fact]
    public void The_hello_says_which_protocol_the_client_speaks()
    {
        var hello = LayerMessageWriter.Hello(timestampNs: 7);

        // The header, then cfx_client_hello: the version and a reserved field that stays zero.
        var payload = new byte[8];
        DaemonWire.Put(payload, 0, 2u);

        Assert.Equal(DaemonWire.Message(DaemonWire.HelloType, payload, timestampNs: 7), hello);
        Assert.Equal(24, hello.Length);
        Assert.Equal(2u, LayerProtocol.Version);
    }

    [Fact]
    public void Subscribe_and_unsubscribe_name_their_process()
    {
        var subscribe = LayerMessageWriter.Subscribe(31337, timestampNs: 9);
        var unsubscribe = LayerMessageWriter.Unsubscribe(31337, timestampNs: 11);

        // cfx_process_ref: the process id as the kernel's pid_t, and a reserved field that stays zero.
        var process = new byte[8];
        DaemonWire.Put(process, 0, 31337u);

        Assert.Equal(DaemonWire.Message(DaemonWire.SubscribeType, process, timestampNs: 9), subscribe);
        Assert.Equal(DaemonWire.Message(DaemonWire.UnsubscribeType, process, timestampNs: 11), unsubscribe);
        Assert.Equal(24, subscribe.Length);

        Assert.True(LayerProcessRef.TryRead(subscribe.AsSpan(16), out var read));
        Assert.Equal(31337, read.ProcessId);
    }

    [Fact]
    public void A_client_message_is_one_buffer_of_header_and_payload()
    {
        var message = LayerMessageWriter.Message((LayerMessageType)Later, [1, 2, 3], timestampNs: 5);

        Assert.Equal(DaemonWire.Message(Later, [1, 2, 3], timestampNs: 5), message);
    }

    [Theory]
    [InlineData(0u, "IMMEDIATE", 0, true)]
    [InlineData(1u, "MAILBOX", 0, false)]
    [InlineData(2u, "FIFO", 1, false)]
    [InlineData(3u, "FIFO_RELAXED", 1, true)]
    public void A_present_mode_says_whether_it_waits_for_the_display_and_whether_it_tears(uint value, string name, int syncInterval, bool tears)
    {
        var mode = LayerPresentMode.From(value);

        Assert.Equal(new LayerPresentMode(name, syncInterval, tears), mode);
        Assert.Same(mode, LayerPresentMode.From(value));
    }

    [Theory]
    [InlineData(4u)]
    [InlineData(1000111000u)]
    [InlineData(1000111001u)]
    [InlineData(uint.MaxValue)]
    public void A_present_mode_this_service_does_not_know_keeps_its_number_and_claims_nothing(uint value)
    {
        Assert.Equal(new LayerPresentMode($"VkPresentModeKHR({value})", null, null), LayerPresentMode.From(value));
    }
}
