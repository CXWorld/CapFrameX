using System.Globalization;
using System.Reflection;
using CapFrameX.Service.Linux.Capture.Daemon;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Tests.Protocol;

/// <summary>
/// The service's copy of the protocol against the protocol itself: every constant, size and offset
/// of <see cref="LayerProtocol"/> is compared with <c>native/tests/protocol-layout.txt</c>, which
/// is what the C compiler makes of <c>capframex_protocol.h</c>.
/// </summary>
/// <remarks>
/// <para>
/// The native build compares the same file with the compiled header (<c>ctest</c>,
/// <c>protocol_layout</c>), so the file stands between the two sides: neither can change the
/// protocol without failing its own test. That only holds while this test knows everything in the
/// file. So whatever the file lists has to be accounted for here - compared with the service's
/// copy, or named below as something a client never meets. A constant, a structure or a field
/// that is new to the file fails until somebody decided which of the two it is.
/// </para>
/// <para>
/// The members are found by name, as <see cref="LayerProtocol"/> describes: a nested class says
/// which structure it mirrors, and each of its fields is called like the C field in Pascal case.
/// </para>
/// </remarks>
public sealed class LayerProtocolLayoutTests
{
    /// <summary>The structures a client of the daemon reads or writes.</summary>
    private static readonly string[] ClientStructures =
    [
        "cfx_message_header",
        "cfx_welcome",
        "cfx_client_hello",
        "cfx_process_ref",
        "cfx_client_frames_header",
        "cfx_frame",
        "cfx_process_info",
        "cfx_hotkey",
        "cfx_hotkeys",
        "cfx_client_hotkey_press",
    ];

    /// <summary>What only a layer and the daemon say to each other.</summary>
    private static readonly string[] LayerStructures =
    [
        "cfx_layer_hello",
        "cfx_layer_swapchain",
        "cfx_frames_header",
        "cfx_layer_stream",
        "cfx_hotkey_press",
        "cfx_hotkey_state",
    ];

    /// <summary>The numbers of the file the service has a copy of.</summary>
    private static readonly Dictionary<string, ulong> Numbers = new()
    {
        ["CFX_PROTOCOL_VERSION"] = LayerProtocol.Version,
        ["CFX_MAX_CLIENT_PAYLOAD"] = LayerProtocol.MaxClientPayload,
        ["CFX_MAX_FRAMES_PER_MESSAGE"] = LayerProtocol.MaxFramesPerMessage,
        ["CFX_PROCESS_WINE"] = LayerProtocol.ProcessWine,
        ["CFX_PROCESS_HOTKEYS_READ"] = LayerProtocol.ProcessHotkeysRead,
        ["CFX_PROCESS_HOTKEYS_FAILED"] = LayerProtocol.ProcessHotkeysFailed,
        ["CFX_PROCESS_X11"] = LayerProtocol.ProcessX11,
        ["CFX_PROCESS_WAYLAND"] = LayerProtocol.ProcessWayland,
        ["CFX_FEATURE_HOTKEYS"] = LayerProtocol.FeatureHotkeys,
        ["CFX_MAX_HOTKEYS"] = LayerProtocol.MaxHotkeys,
        ["CFX_MODIFIER_CTRL"] = LayerProtocol.ModifierCtrl,
        ["CFX_MODIFIER_ALT"] = LayerProtocol.ModifierAlt,
        ["CFX_MODIFIER_SHIFT"] = LayerProtocol.ModifierShift,
        ["CFX_MODIFIER_SUPER"] = LayerProtocol.ModifierSuper,
    };

    /// <summary>The texts of the file the service has a copy of.</summary>
    private static readonly Dictionary<string, string> Texts = new()
    {
        ["CFX_SOCKET_DIRECTORY_ENV"] = LayerProtocol.SocketDirectoryVariable,
        ["CFX_SOCKET_DIRECTORY"] = LayerProtocol.SocketDirectory,
        ["CFX_CLIENT_SOCKET_NAME"] = LayerProtocol.ClientSocketName,
    };

    /// <summary>
    /// What the file lists and a client has no use for: the layers' socket and the limits of what
    /// a layer sends, the limit of what a client sends (its largest message is 152 bytes), the
    /// states of a swap chain message, and those of a layer's message about its keys.
    /// </summary>
    private static readonly string[] NotForClients =
    [
        "CFX_LAYER_SOCKET_NAME",
        "CFX_MAX_LAYER_MESSAGE",
        "CFX_MAX_CLIENT_REQUEST",
        "CFX_SWAPCHAIN_DESTROYED",
        "CFX_SWAPCHAIN_CREATED",
        "CFX_HOTKEYS_UNREAD",
        "CFX_HOTKEYS_READ",
        "CFX_HOTKEYS_FAILED",
        "CFX_WINDOW_SYSTEM_OTHER",
        "CFX_WINDOW_SYSTEM_X11",
        "CFX_WINDOW_SYSTEM_WAYLAND",
    ];

    private const string MessagePrefix = "CFX_MSG_";
    private const string LayerMessagePrefix = "CFX_MSG_LAYER_";

    private static readonly Layout Native = Layout.Load();

    public static TheoryData<string> Structures
    {
        get
        {
            var structures = new TheoryData<string>();

            foreach (var structure in ClientStructures)
            {
                structures.Add(structure);
            }

            return structures;
        }
    }

    [Fact]
    public void The_layout_file_of_the_native_build_is_here_and_lists_the_protocol()
    {
        Assert.NotEmpty(Native.Constants);
        Assert.NotEmpty(Native.Texts);
        Assert.NotEmpty(Native.Structures);
        Assert.All(Native.Structures.Values, structure => Assert.NotEmpty(structure.Fields));
    }

    [Fact]
    public void Every_structure_a_client_meets_has_its_layout_in_the_service()
    {
        Assert.Equal(ClientStructures.Order(), Mirrors().Keys.Order());
    }

    [Theory]
    [MemberData(nameof(Structures))]
    public void A_structure_is_as_large_as_the_C_compiler_makes_it(string name)
    {
        var size = Mirrors()[name].GetField("Size", BindingFlags.Public | BindingFlags.Static);

        Assert.NotNull(size);
        Assert.True(size.IsLiteral, $"{name}: Size is not a constant.");
        Assert.Equal(Native.Structures[name].Size, (int)size.GetRawConstantValue()!);
    }

    [Theory]
    [MemberData(nameof(Structures))]
    public void Every_field_of_a_structure_lies_where_the_C_compiler_put_it(string name)
    {
        var mirror = Fields(Mirrors()[name]);

        foreach (var (field, expected) in Native.Structures[name].Fields)
        {
            Assert.True(
                mirror.TryGetValue(Pascal(field), out var actual),
                $"{name}.{field} is in the protocol, and LayerProtocol has no {Pascal(field)} for it.");
            Assert.True(
                expected == actual,
                $"{name}.{field} lies at offset {expected.Offset} with {expected.Size} bytes; LayerProtocol says {actual.Offset} and {actual.Size}.");
        }
    }

    [Theory]
    [MemberData(nameof(Structures))]
    public void The_service_knows_no_field_the_protocol_does_not_have(string name)
    {
        var known = Native.Structures[name].Fields.Keys.Select(Pascal).ToHashSet();

        Assert.All(Fields(Mirrors()[name]).Keys, field => Assert.Contains(field, known));
    }

    [Fact]
    public void Every_structure_of_the_protocol_is_one_a_client_meets_or_one_it_never_sees()
    {
        Assert.Equal(ClientStructures.Concat(LayerStructures).Order(), Native.Structures.Keys.Order());
    }

    [Fact]
    public void The_numbers_of_the_protocol_are_the_services()
    {
        foreach (var (name, value) in Numbers)
        {
            Assert.True(Native.Constants.TryGetValue(name, out var expected), $"The protocol has no {name} any more.");
            Assert.True(expected == value, $"{name} is {expected} in the protocol and {value} in the service.");
        }
    }

    [Fact]
    public void The_texts_of_the_protocol_are_the_services()
    {
        foreach (var (name, value) in Texts)
        {
            Assert.True(Native.Texts.TryGetValue(name, out var expected), $"The protocol has no {name} any more.");
            Assert.True(expected == value, $"{name} is '{expected}' in the protocol and '{value}' in the service.");
        }

        // The name the host reads the variable by is that very one.
        Assert.True(Native.Texts["CFX_SOCKET_DIRECTORY_ENV"] == DaemonSocketPath.DirectoryVariable);
    }

    [Fact]
    public void Every_message_a_client_sends_or_is_sent_has_its_type_in_the_service()
    {
        var expected = Native.Constants
            .Where(constant => constant.Key.StartsWith(MessagePrefix, StringComparison.Ordinal)
                && !constant.Key.StartsWith(LayerMessagePrefix, StringComparison.Ordinal))
            .ToDictionary(constant => Pascal(constant.Key[MessagePrefix.Length..].ToLowerInvariant()), constant => constant.Value);

        var actual = Enum.GetValues<LayerMessageType>().ToDictionary(type => type.ToString(), type => (ulong)type);

        Assert.NotEmpty(expected);
        Assert.Equal(expected.OrderBy(type => type.Value), actual.OrderBy(type => type.Value));
    }

    [Fact]
    public void Every_constant_of_the_protocol_is_one_the_service_has_or_one_a_client_never_needs()
    {
        var accounted = Numbers.Keys.Concat(Texts.Keys).Concat(NotForClients).ToHashSet();
        var listed = Native.Constants.Keys.Concat(Native.Texts.Keys).ToList();

        Assert.All(
            listed.Where(name => !name.StartsWith(MessagePrefix, StringComparison.Ordinal)),
            name => Assert.Contains(name, accounted));

        // And nothing is accounted for that the protocol dropped.
        Assert.All(accounted, name => Assert.Contains(name, listed));
    }

    [Fact]
    public void The_types_that_read_the_structures_have_their_sizes()
    {
        (string Structure, int Size)[] readers =
        [
            ("cfx_message_header", LayerMessageHeader.Size),
            ("cfx_welcome", LayerWelcome.Size),
            ("cfx_process_ref", LayerProcessRef.Size),
            ("cfx_client_frames_header", LayerFramesHeader.Size),
            ("cfx_frame", LayerFrame.Size),
            ("cfx_process_info", LayerProcessInfo.Size),
            ("cfx_client_hotkey_press", LayerHotkeyPress.Size),
        ];

        Assert.All(readers, reader => Assert.Equal(Native.Structures[reader.Structure].Size, reader.Size));
        Assert.True(Native.Constants["CFX_MAX_CLIENT_PAYLOAD"] == LayerProtocolReader.MaxPayloadSize);

        // A full frame message, and a process, fit what the daemon may send a client: the reader
        // must not take the largest message of the protocol for one it cannot believe.
        var payloadLimit = (int)Native.Constants["CFX_MAX_CLIENT_PAYLOAD"];
        var fullFrameMessage = Native.Structures["cfx_client_frames_header"].Size
            + ((int)Native.Constants["CFX_MAX_FRAMES_PER_MESSAGE"] * Native.Structures["cfx_frame"].Size);

        Assert.InRange(fullFrameMessage, 1, payloadLimit);
        Assert.InRange(Native.Structures["cfx_process_info"].Size, 1, payloadLimit);
    }

    /// <summary>The nested classes of <see cref="LayerProtocol"/>, by the structure each one mirrors.</summary>
    private static Dictionary<string, Type> Mirrors() =>
        typeof(LayerProtocol)
            .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .ToDictionary(type => type.GetField("Struct", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string
                ?? throw new InvalidOperationException($"LayerProtocol.{type.Name} does not say which structure it mirrors."));

    /// <summary>The fields a nested class of <see cref="LayerProtocol"/> describes, by their names.</summary>
    private static Dictionary<string, LayerField> Fields(Type mirror) =>
        mirror
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(LayerField))
            .ToDictionary(field => field.Name, field => (LayerField)field.GetValue(null)!);

    /// <summary><c>render_complete_ns</c> as a C# member is called: <c>RenderCompleteNs</c>.</summary>
    private static string Pascal(string name) =>
        string.Concat(name.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>
    /// <c>protocol-layout.txt</c>: lines of <c>const NAME value</c>, <c>text NAME value</c>,
    /// <c>struct NAME size</c> and <c>field STRUCT.FIELD offset size</c>.
    /// </summary>
    private sealed class Layout
    {
        public Dictionary<string, ulong> Constants { get; } = [];

        public Dictionary<string, string> Texts { get; } = [];

        public Dictionary<string, Structure> Structures { get; } = [];

        public static Layout Load()
        {
            var layout = new Layout();
            var path = Path.Combine(AppContext.BaseDirectory, "Protocol", "protocol-layout.txt");

            foreach (var line in File.ReadLines(path))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                switch (parts)
                {
                    case []:
                        break;

                    case ["const", var name, var value]:
                        layout.Constants.Add(name, ulong.Parse(value, CultureInfo.InvariantCulture));
                        break;

                    case ["text", var name, var value]:
                        layout.Texts.Add(name, value);
                        break;

                    case ["struct", var name, var size]:
                        layout.Structures.Add(name, new Structure(int.Parse(size, CultureInfo.InvariantCulture)));
                        break;

                    case ["field", var name, var offset, var size] when name.Split('.') is [var structure, var field]:
                        layout.Structures[structure].Fields.Add(
                            field,
                            new LayerField(int.Parse(offset, CultureInfo.InvariantCulture), int.Parse(size, CultureInfo.InvariantCulture)));
                        break;

                    default:
                        // A kind of line this test does not know is a part of the protocol it does not check.
                        throw new InvalidDataException($"protocol-layout.txt has a line this test cannot read: '{line}'.");
                }
            }

            return layout;
        }
    }

    private sealed record Structure(int Size)
    {
        public Dictionary<string, LayerField> Fields { get; } = [];
    }
}
