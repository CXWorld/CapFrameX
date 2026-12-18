using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Overlay.Protocol;

/// <summary>
/// Version 1 of the CapFrameX overlay protocol as its publisher needs it: the constants, and where
/// every field of the structures this service reads or writes lies.
/// </summary>
/// <remarks>
/// The one definition is <c>native/protocol/capframex_overlay_protocol.h</c>. As with
/// <see cref="LayerProtocol"/> every number is written down a second time here, and
/// <c>OverlayProtocolLayoutTests</c> compares all of them with
/// <c>native/tests/overlay-protocol-layout.txt</c>, the layout as the C compiler prints it. The test
/// finds the members by their names: a nested class names its structure in <c>Struct</c>, and its
/// <see cref="LayerField"/> members are called like the C fields, in Pascal case.
/// </remarks>
public static class OverlayProtocol
{
    /// <summary><c>CFX_OVERLAY_PROTOCOL_VERSION</c>: what the hello says and the welcome answers.</summary>
    public const uint Version = 1;

    /// <summary><c>CFX_OVERLAY_MAX_REQUEST</c>: the largest payload the service may send.</summary>
    public const int MaxRequest = 65536;

    /// <summary><c>CFX_OVERLAY_MAX_VALUES</c>: the most bytes the values of a refresh may have.</summary>
    public const int MaxValues = 61440;

    /// <summary><c>CFX_OVERLAY_MAX_TEMPLATE</c>: the most bytes a template may have.</summary>
    public const int MaxTemplate = 1048576;

    /// <summary><c>CFX_OVERLAY_MAX_IMAGES</c>: the most pictures a scene may have.</summary>
    public const int MaxImages = 64;

    /// <summary><c>CFX_OVERLAY_MAX_IMAGE_SIDE</c>: the largest width and height of a picture.</summary>
    public const int MaxImageSide = 2048;

    /// <summary><c>CFX_OVERLAY_MAX_SCENE</c>: the most bytes a scene file may have.</summary>
    public const int MaxScene = 68157440;

    /// <summary><c>CFX_OVERLAY_MAX_MARGIN</c>: the largest margin.</summary>
    public const int MaxMargin = 8192;

    /// <summary><c>CFX_OVERLAY_MIN_ZOOM</c>: the smallest size, in percent.</summary>
    public const int MinZoom = 50;

    /// <summary><c>CFX_OVERLAY_MAX_ZOOM</c>: the largest size, in percent.</summary>
    public const int MaxZoom = 250;

    /// <summary><c>CFX_OVERLAY_SCENE_MAGIC</c>: the first bytes of a scene file.</summary>
    public const uint SceneMagic = 827545667;

    /// <summary><c>CFX_OVERLAY_OPTION_RESOLUTION_SCALE</c>: size and margins follow the picture's height.</summary>
    public const uint OptionResolutionScale = 1;

    /// <summary><c>CFX_OVERLAY_ANCHOR_TOP_LEFT</c>: top left.</summary>
    public const uint AnchorTopLeft = 0;

    /// <summary><c>CFX_OVERLAY_ANCHOR_TOP_RIGHT</c>: top right.</summary>
    public const uint AnchorTopRight = 1;

    /// <summary><c>CFX_OVERLAY_ANCHOR_BOTTOM_LEFT</c>: bottom left.</summary>
    public const uint AnchorBottomLeft = 2;

    /// <summary><c>CFX_OVERLAY_ANCHOR_BOTTOM_RIGHT</c>: bottom right.</summary>
    public const uint AnchorBottomRight = 3;

    /// <summary><c>CFX_OVERLAY_ANCHOR_TOP_CENTER</c>: the middle of the top edge.</summary>
    public const uint AnchorTopCenter = 4;

    /// <summary><c>cfx_overlay_client_hello</c>, the first message of the publisher.</summary>
    public static class ClientHello
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_client_hello";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 8;

        /// <summary>The protocol version the service speaks.</summary>
        public static readonly LayerField OverlayVersion = new(0, 4);
    }

    /// <summary><c>cfx_overlay_client_welcome</c>, the daemon's answer to it.</summary>
    public static class ClientWelcome
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_client_welcome";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 16;

        /// <summary>The protocol version the daemon speaks.</summary>
        public static readonly LayerField OverlayVersion = new(0, 4);

        /// <summary>Zero when the versions do not fit; the daemon then closes the connection.</summary>
        public static readonly LayerField Accepted = new(4, 4);

        /// <summary>The version number of the daemon's build.</summary>
        public static readonly LayerField DaemonVersion = new(8, 4);
    }

    /// <summary><c>cfx_overlay_target</c>, which process shows the overlay.</summary>
    public static class Target
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_target";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 8;

        /// <summary>The process; 0 for none.</summary>
        public static readonly LayerField Pid = new(0, 4);

        /// <summary>Whether the overlay is visible there.</summary>
        public static readonly LayerField Visible = new(4, 4);
    }

    /// <summary><c>cfx_overlay_options</c>, size and place.</summary>
    public static class Options
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_options";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 24;

        /// <summary>Size in percent.</summary>
        public static readonly LayerField ZoomPercent = new(0, 4);

        /// <summary>The corner, one of the anchors above.</summary>
        public static readonly LayerField Anchor = new(4, 4);

        /// <summary>Pixels from that corner, horizontally.</summary>
        public static readonly LayerField MarginX = new(8, 4);

        /// <summary>Pixels from that corner, vertically.</summary>
        public static readonly LayerField MarginY = new(12, 4);

        /// <summary>Bits, <see cref="OptionResolutionScale"/>.</summary>
        public static readonly LayerField Flags = new(16, 4);
    }

    /// <summary><c>cfx_overlay_revision</c>, the number of values or of a scene.</summary>
    public static class Revision
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_revision";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 8;

        /// <summary>Its number, counted by the service.</summary>
        public static readonly LayerField Number = new(0, 8);
    }

    /// <summary><c>cfx_overlay_scene_ref</c>, which announces a scene.</summary>
    public static class SceneRef
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_scene_ref";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 16;

        /// <summary>Its number, counted by the service.</summary>
        public static readonly LayerField Revision = new(0, 8);

        /// <summary>Bytes of the scene file.</summary>
        public static readonly LayerField SceneSize = new(8, 4);
    }

    /// <summary><c>cfx_overlay_scene</c>, the header of a scene file.</summary>
    public static class Scene
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_scene";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 32;

        /// <summary><see cref="SceneMagic"/>.</summary>
        public static readonly LayerField Magic = new(0, 4);

        /// <summary>The protocol version of the file.</summary>
        public static readonly LayerField OverlayVersion = new(4, 4);

        /// <summary>Its number, counted by the service.</summary>
        public static readonly LayerField Revision = new(8, 8);

        /// <summary>Where the template lies in the file.</summary>
        public static readonly LayerField TemplateOffset = new(16, 4);

        /// <summary>Its length in bytes.</summary>
        public static readonly LayerField TemplateSize = new(20, 4);

        /// <summary>How many pictures follow the header.</summary>
        public static readonly LayerField ImageCount = new(24, 4);
    }

    /// <summary><c>cfx_overlay_image</c>, a picture of a scene file.</summary>
    public static class Image
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_image";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 16;

        /// <summary>Width in pixels.</summary>
        public static readonly LayerField Width = new(0, 4);

        /// <summary>Height in pixels.</summary>
        public static readonly LayerField Height = new(4, 4);

        /// <summary>Where its pixels lie in the file.</summary>
        public static readonly LayerField Offset = new(8, 4);
    }

    /// <summary><c>cfx_overlay_report</c>, what a layer does with the overlay.</summary>
    public static class Report
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_report";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 128;

        /// <summary>An <see cref="OverlayReportState"/>.</summary>
        public static readonly LayerField State = new(0, 4);

        /// <summary>Width of the swap chain the overlay is composited into.</summary>
        public static readonly LayerField Width = new(4, 4);

        /// <summary>Its height.</summary>
        public static readonly LayerField Height = new(8, 4);

        /// <summary>The scene the state is about.</summary>
        public static readonly LayerField SceneRevision = new(16, 8);

        /// <summary>Why, for a person.</summary>
        public static readonly LayerField Detail = new(24, 104);
    }

    /// <summary><c>cfx_overlay_process</c>, a process with the overlay layer.</summary>
    public static class Process
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_process";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 144;

        /// <summary>The process, as the kernel names it to the daemon.</summary>
        public static readonly LayerField Pid = new(0, 4);

        /// <summary>The process as its layer names itself.</summary>
        public static readonly LayerField LayerPid = new(4, 4);

        /// <summary>The version number of the layer's build.</summary>
        public static readonly LayerField LayerVersion = new(8, 4);

        /// <summary>32 or 64.</summary>
        public static readonly LayerField PointerBits = new(12, 4);

        /// <summary>What its layer said last, a <see cref="Report"/>.</summary>
        public static readonly LayerField Report = new(16, 128);
    }

    /// <summary><c>cfx_overlay_process_ref</c>, which names a process that is gone.</summary>
    public static class ProcessRef
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_overlay_process_ref";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 8;

        /// <summary>The process.</summary>
        public static readonly LayerField Pid = new(0, 4);
    }
}
