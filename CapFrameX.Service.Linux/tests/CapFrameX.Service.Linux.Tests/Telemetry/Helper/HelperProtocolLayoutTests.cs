using System.Globalization;
using System.Reflection;
using CapFrameX.Service.Linux.Telemetry.Helper;

namespace CapFrameX.Service.Linux.Tests.Telemetry.Helper;

/// <summary>
/// The service's copy of the telemetry helper's protocol against the protocol itself: every
/// constant, size and offset of <see cref="HelperProtocol"/> and its enumerations is compared with
/// <c>native/tests/helper-protocol-layout.txt</c>, what the C compiler makes of
/// <c>capframex_helper_protocol.h</c> - the same arrangement as the capture protocol's
/// <c>LayerProtocolLayoutTests</c>. Whatever the file lists has to be accounted for here.
/// </summary>
public sealed class HelperProtocolLayoutTests
{
    /// <summary>The numbers of the file the service has a copy of.</summary>
    private static readonly Dictionary<string, ulong> Numbers = new()
    {
        ["CFX_HELPER_PROTOCOL_VERSION"] = HelperProtocol.Version,
        ["CFX_HELPER_MAGIC"] = HelperProtocol.Magic,
        ["CFX_HELPER_MAX_MESSAGE"] = HelperProtocol.MaxMessage,
        ["CFX_HELPER_MAX_CATALOG_PER_MESSAGE"] = HelperProtocol.MaxCatalogPerMessage,
        ["CFX_HELPER_MAX_SUBSCRIBED"] = HelperProtocol.MaxSubscribed,
        ["CFX_HELPER_MIN_INTERVAL_MS"] = HelperProtocol.MinIntervalMs,
        ["CFX_HELPER_MAX_INTERVAL_MS"] = HelperProtocol.MaxIntervalMs,
        ["CFX_HELPER_REGISTER_INTERVAL_MS"] = HelperProtocol.RegisterIntervalMs,
        ["CFX_HELPER_IDLE_EXIT_MS"] = HelperProtocol.IdleExitMs,
        ["CFX_HELPER_ACCESS_PERF"] = HelperProtocol.AccessPerf,
        ["CFX_HELPER_ACCESS_REGISTERS"] = HelperProtocol.AccessRegisters,
    };

    /// <summary>The texts of the file the service has a copy of.</summary>
    private static readonly Dictionary<string, string> Texts = new()
    {
        ["CFX_HELPER_SOCKET_DIRECTORY"] = HelperProtocol.SocketDirectory,
        ["CFX_HELPER_SOCKET_NAME"] = HelperProtocol.SocketName,
        ["CFX_HELPER_LOWLEVEL_SOCKET_NAME"] = HelperProtocol.LowLevelSocketName,
    };

    /// <summary>The prefixes of the constants that are the members of an enumeration.</summary>
    private static readonly Dictionary<string, Type> Enumerations = new()
    {
        ["CFX_HELPER_MSG_"] = typeof(HelperMessageType),
        ["CFX_HELPER_KIND_"] = typeof(HelperValueKind),
        ["CFX_HELPER_SOURCE_"] = typeof(HelperValueSource),
        ["CFX_HELPER_VALUE_"] = typeof(HelperReadingStatus),
    };

    /// <summary>What the file lists and a client has no use for: how many connections the helper takes.</summary>
    private static readonly string[] NotForClients = ["CFX_HELPER_MAX_CONNECTIONS"];

    private static readonly Layout Native = Layout.Load();

    public static TheoryData<string> Structures
    {
        get
        {
            var structures = new TheoryData<string>();

            foreach (var structure in Layout.Load().Structures.Keys)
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
        Assert.Equal(7, Native.Structures.Count);
        Assert.All(Native.Structures.Values, structure => Assert.NotEmpty(structure.Fields));
    }

    [Fact]
    public void Every_structure_of_the_protocol_has_its_layout_in_the_service()
    {
        Assert.Equal(Native.Structures.Keys.Order(), Mirrors().Keys.Order());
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
                $"{name}.{field} is in the protocol, and HelperProtocol has no {Pascal(field)} for it.");
            Assert.True(
                expected == actual,
                $"{name}.{field} lies at offset {expected.Offset} with {expected.Size} bytes; HelperProtocol says {actual.Offset} and {actual.Size}.");
        }

        var known = Native.Structures[name].Fields.Keys.Select(Pascal).ToHashSet();

        Assert.All(mirror.Keys, field => Assert.Contains(field, known));
    }

    [Fact]
    public void The_numbers_and_texts_of_the_protocol_are_the_services()
    {
        foreach (var (name, value) in Numbers)
        {
            Assert.True(Native.Constants.TryGetValue(name, out var expected), $"The protocol has no {name} any more.");
            Assert.True(expected == value, $"{name} is {expected} in the protocol and {value} in the service.");
        }

        foreach (var (name, value) in Texts)
        {
            Assert.True(Native.Texts.TryGetValue(name, out var expected), $"The protocol has no {name} any more.");
            Assert.True(expected == value, $"{name} is '{expected}' in the protocol and '{value}' in the service.");
        }
    }

    [Fact]
    public void Every_member_of_an_enumeration_of_the_protocol_is_one_of_the_service()
    {
        foreach (var (prefix, type) in Enumerations)
        {
            var expected = Native.Constants
                .Where(constant => constant.Key.StartsWith(prefix, StringComparison.Ordinal))
                .ToDictionary(constant => Pascal(constant.Key[prefix.Length..].ToLowerInvariant()), constant => constant.Value);

            var actual = Enum.GetValues(type).Cast<object>().ToDictionary(value => value.ToString()!, value => Convert.ToUInt64(value, CultureInfo.InvariantCulture));

            Assert.NotEmpty(expected);
            Assert.Equal(expected.OrderBy(member => member.Key), actual.OrderBy(member => member.Key));
        }
    }

    [Fact]
    public void Every_constant_of_the_protocol_is_accounted_for()
    {
        var accounted = Numbers.Keys.Concat(Texts.Keys).Concat(NotForClients).ToHashSet();
        var listed = Native.Constants.Keys.Concat(Native.Texts.Keys).ToList();

        Assert.All(
            listed.Where(name => !Enumerations.Keys.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))),
            name => Assert.Contains(name, accounted));
        Assert.All(accounted, name => Assert.Contains(name, listed));
    }

    [Fact]
    public void The_largest_messages_fit_what_a_receiver_accepts()
    {
        var limit = (int)Native.Constants["CFX_HELPER_MAX_MESSAGE"];

        Assert.InRange(
            HelperProtocol.Header.Size + HelperProtocol.Catalog.Size + (HelperProtocol.MaxCatalogPerMessage * HelperProtocol.ValueInfo.Size),
            1,
            limit);
        Assert.InRange(
            HelperProtocol.Header.Size + HelperProtocol.Values.Size + (HelperProtocol.MaxSubscribed * HelperProtocol.Reading.Size),
            1,
            limit);
        Assert.Equal(HelperProtocol.Header.Size + HelperProtocol.Hello.Size, HelperMessages.Hello().Length);
    }

    private static Dictionary<string, Type> Mirrors() =>
        typeof(HelperProtocol)
            .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .ToDictionary(type => type.GetField("Struct", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string
                ?? throw new InvalidOperationException($"HelperProtocol.{type.Name} does not say which structure it mirrors."));

    private static Dictionary<string, HelperField> Fields(Type mirror) =>
        mirror
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(HelperField))
            .ToDictionary(field => field.Name, field => (HelperField)field.GetValue(null)!);

    /// <summary><c>payload_size</c> as a C# member is called: <c>PayloadSize</c>.</summary>
    private static string Pascal(string name) =>
        string.Concat(name.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary><c>helper-protocol-layout.txt</c>, in the format of the capture protocol's file.</summary>
    private sealed class Layout
    {
        public Dictionary<string, ulong> Constants { get; } = [];

        public Dictionary<string, string> Texts { get; } = [];

        public Dictionary<string, Structure> Structures { get; } = [];

        public static Layout Load()
        {
            var layout = new Layout();
            var path = Path.Combine(AppContext.BaseDirectory, "Protocol", "helper-protocol-layout.txt");

            foreach (var line in File.ReadLines(path))
            {
                switch (line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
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
                            new HelperField(int.Parse(offset, CultureInfo.InvariantCulture), int.Parse(size, CultureInfo.InvariantCulture)));
                        break;

                    default:
                        throw new InvalidDataException($"helper-protocol-layout.txt has a line this test cannot read: '{line}'.");
                }
            }

            return layout;
        }
    }

    private sealed record Structure(int Size)
    {
        public Dictionary<string, HelperField> Fields { get; } = [];
    }
}
