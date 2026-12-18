using System.Globalization;
using System.Reflection;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Protocol;
using CapFrameX.Service.Linux.Overlay.Protocol;
using CapFrameX.Service.Rendering;

namespace CapFrameX.Service.Linux.Tests.Protocol;

/// <summary>
/// The service's copy of the overlay protocol against the protocol itself, as
/// <see cref="LayerProtocolLayoutTests"/> does it for the capture protocol: the file
/// <c>native/tests/overlay-protocol-layout.txt</c> is what the C compiler makes of
/// <c>capframex_overlay_protocol.h</c>, and whatever it lists has to be accounted for here.
/// </summary>
public sealed class OverlayProtocolLayoutTests
{
    /// <summary>What only a layer and the daemon say to each other, or read in the block they share.</summary>
    private static readonly string[] LayerStructures =
        ["cfx_overlay_state", "cfx_overlay_slot", "cfx_overlay_layer_hello", "cfx_overlay_layer_welcome"];

    private static readonly string[] LayerConstants =
    [
        "CFX_OVERLAY_MAX_LAYERS", "CFX_OVERLAY_BLOCK_MAGIC", "CFX_OVERLAY_IDLE", "CFX_OVERLAY_SHOWN", "CFX_OVERLAY_HIDDEN",
        "CFX_OVERLAY_OWNER_DIED", "CFX_OVERLAY_VALUES_OFFSET", "CFX_OVERLAY_SLOTS_OFFSET", "CFX_OVERLAY_BLOCK_SIZE",
        "CFX_MSG_OVERLAY_LAYER_HELLO", "CFX_MSG_OVERLAY_SCENE_REQUEST", "CFX_MSG_OVERLAY_REPORT",
        "CFX_MSG_OVERLAY_LAYER_WELCOME", "CFX_MSG_OVERLAY_SCENE",
    ];

    private static readonly Dictionary<string, ulong> Numbers = new()
    {
        ["CFX_OVERLAY_PROTOCOL_VERSION"] = OverlayProtocol.Version,
        ["CFX_OVERLAY_MAX_REQUEST"] = OverlayProtocol.MaxRequest,
        ["CFX_OVERLAY_MAX_VALUES"] = OverlayProtocol.MaxValues,
        ["CFX_OVERLAY_MAX_TEMPLATE"] = OverlayProtocol.MaxTemplate,
        ["CFX_OVERLAY_MAX_IMAGES"] = OverlayProtocol.MaxImages,
        ["CFX_OVERLAY_MAX_IMAGE_SIDE"] = OverlayProtocol.MaxImageSide,
        ["CFX_OVERLAY_MAX_SCENE"] = OverlayProtocol.MaxScene,
        ["CFX_OVERLAY_MAX_MARGIN"] = OverlayProtocol.MaxMargin,
        ["CFX_OVERLAY_MIN_ZOOM"] = OverlayProtocol.MinZoom,
        ["CFX_OVERLAY_MAX_ZOOM"] = OverlayProtocol.MaxZoom,
        ["CFX_OVERLAY_SCENE_MAGIC"] = OverlayProtocol.SceneMagic,
        ["CFX_OVERLAY_OPTION_RESOLUTION_SCALE"] = OverlayProtocol.OptionResolutionScale,
        ["CFX_OVERLAY_ANCHOR_TOP_LEFT"] = OverlayProtocol.AnchorTopLeft,
        ["CFX_OVERLAY_ANCHOR_TOP_RIGHT"] = OverlayProtocol.AnchorTopRight,
        ["CFX_OVERLAY_ANCHOR_BOTTOM_LEFT"] = OverlayProtocol.AnchorBottomLeft,
        ["CFX_OVERLAY_ANCHOR_BOTTOM_RIGHT"] = OverlayProtocol.AnchorBottomRight,
        ["CFX_OVERLAY_ANCHOR_TOP_CENTER"] = OverlayProtocol.AnchorTopCenter,
        ["CFX_OVERLAY_REPORT_DRAWING"] = (ulong)OverlayReportState.Drawing,
        ["CFX_OVERLAY_REPORT_HIDDEN"] = (ulong)OverlayReportState.Hidden,
        ["CFX_OVERLAY_REPORT_REJECTED"] = (ulong)OverlayReportState.Rejected,
        ["CFX_OVERLAY_REPORT_FAILED"] = (ulong)OverlayReportState.Failed,
        ["CFX_MSG_OVERLAY_CLIENT_HELLO"] = (ulong)OverlayMessageType.ClientHello,
        ["CFX_MSG_OVERLAY_TARGET"] = (ulong)OverlayMessageType.Target,
        ["CFX_MSG_OVERLAY_OPTIONS"] = (ulong)OverlayMessageType.Options,
        ["CFX_MSG_OVERLAY_VALUES"] = (ulong)OverlayMessageType.Values,
        ["CFX_MSG_OVERLAY_SCENE_BEGIN"] = (ulong)OverlayMessageType.SceneBegin,
        ["CFX_MSG_OVERLAY_SCENE_DATA"] = (ulong)OverlayMessageType.SceneData,
        ["CFX_MSG_OVERLAY_SCENE_END"] = (ulong)OverlayMessageType.SceneEnd,
        ["CFX_MSG_OVERLAY_CLIENT_WELCOME"] = (ulong)OverlayMessageType.ClientWelcome,
        ["CFX_MSG_OVERLAY_PROCESS"] = (ulong)OverlayMessageType.Process,
        ["CFX_MSG_OVERLAY_PROCESS_GONE"] = (ulong)OverlayMessageType.ProcessGone,
    };

    private static readonly Dictionary<string, ulong> Constants = [];
    private static readonly Dictionary<string, int> Structures = [];
    private static readonly Dictionary<string, Dictionary<string, LayerField>> Fields = [];

    static OverlayProtocolLayoutTests()
    {
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Protocol", "overlay-protocol-layout.txt")))
        {
            switch (line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                case []:
                    break;

                case ["const", var name, var value]:
                    Constants.Add(name, ulong.Parse(value, CultureInfo.InvariantCulture));
                    break;

                case ["struct", var name, var size]:
                    Structures.Add(name, int.Parse(size, CultureInfo.InvariantCulture));
                    Fields.Add(name, []);
                    break;

                case ["field", var name, var offset, var size] when name.Split('.') is [var structure, var field]:
                    Fields[structure].Add(field, new LayerField(int.Parse(offset, CultureInfo.InvariantCulture), int.Parse(size, CultureInfo.InvariantCulture)));
                    break;

                default:
                    throw new InvalidDataException($"The layout file has a line this test cannot read: '{line}'.");
            }
        }
    }

    [Fact]
    public void Every_structure_the_service_meets_lies_as_the_C_compiler_laid_it()
    {
        var mirrors = typeof(OverlayProtocol).GetNestedTypes().ToDictionary(type => (string)type.GetField("Struct")!.GetRawConstantValue()!);

        Assert.Equal(Structures.Keys.Except(LayerStructures).Order(), mirrors.Keys.Order());

        foreach (var (name, mirror) in mirrors)
        {
            Assert.Equal((name, Structures[name]), (name, (int)mirror.GetField("Size")!.GetRawConstantValue()!));

            var known = mirror
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.FieldType == typeof(LayerField))
                .Select(field => (LayerField)field.GetValue(null)!)
                .OrderBy(field => field.Offset);

            Assert.Equal(Fields[name].Values.OrderBy(field => field.Offset), known);

            // By name, so two fields of one size cannot have changed places. "size" is a structure's
            // own in the mirror, and the number of a revision is its "revision".
            foreach (var (field, expected) in Fields[name])
            {
                var member = string.Concat(field.Split('_').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
                member = member == "Size" ? "SceneSize" : member == mirror.Name ? "Number" : member;

                Assert.True(mirror.GetField(member)?.GetValue(null) is LayerField actual && actual == expected, $"{name}.{field}");
            }
        }
    }

    [Fact]
    public void Every_constant_is_the_services_or_one_only_layers_need()
    {
        Assert.Equal(Constants.Keys.Order(), Numbers.Keys.Concat(LayerConstants).Order());
        Assert.All(Numbers, number => Assert.Equal((number.Key, Constants[number.Key]), (number.Key, number.Value)));

        // The shared template knows the same bounds, so what it lets through fits a scene.
        Assert.Equal(
            (OverlayProtocol.MaxImageSide, OverlayProtocol.MaxImages, OverlayProtocol.MaxTemplate),
            (PngDecoder.MaximumSide, OverlayTemplate.MaximumPictures, OverlayTemplate.MaximumSize));

        // What the daemon answers fits the buffer the service reads it with.
        Assert.All(Structures.Values, size => Assert.InRange(size, 1, LayerProtocol.MaxClientPayload));
    }

    [Fact]
    public void Every_anchor_has_its_number_and_options_stay_inside_the_protocols_bounds()
    {
        var anchors = Enum.GetValues<OverlayAnchor>().ToDictionary(anchor => anchor, anchor => Options(new OverlayOptions(Anchor: anchor)).Anchor);

        Assert.Equal(anchors.Count, anchors.Values.Distinct().Count());
        Assert.Equal(OverlayProtocol.AnchorTopCenter, anchors[OverlayAnchor.TopCenter]);
        Assert.Equal((100u, 0u, 30u, 30u, 0u), Options(new OverlayOptions()));
        Assert.Equal((250u, 3u, 8192u, 0u, 1u), Options(new OverlayOptions(9999, OverlayAnchor.BottomRight, 99999, -5, true)));

        static (uint Zoom, uint Anchor, uint MarginX, uint MarginY, uint Flags) Options(OverlayOptions options)
        {
            var payload = OverlayMessageWriter.Options(options).AsSpan(LayerMessageHeader.Size);

            return (
                OverlayProtocol.Options.ZoomPercent.ReadUInt32(payload),
                OverlayProtocol.Options.Anchor.ReadUInt32(payload),
                OverlayProtocol.Options.MarginX.ReadUInt32(payload),
                OverlayProtocol.Options.MarginY.ReadUInt32(payload),
                OverlayProtocol.Options.Flags.ReadUInt32(payload));
        }
    }
}
