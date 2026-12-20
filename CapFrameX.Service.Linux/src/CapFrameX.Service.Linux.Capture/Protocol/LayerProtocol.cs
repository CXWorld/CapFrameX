namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Version 2 of the CapFrameX capture protocol as a client of the daemon needs it: its constants,
/// and where every field of the structures this service reads or writes lies.
/// </summary>
/// <remarks>
/// <para>
/// The one definition is <c>native/protocol/capframex_protocol.h</c>. Nothing here is derived from
/// it at build time - the service has no C compiler - so every number is written down a second
/// time, and <c>LayerProtocolLayoutTests</c> compares all of them with
/// <c>native/tests/protocol-layout.txt</c>, the layout as the C compiler prints it. That test finds
/// the members by their names: a nested class names its structure in <c>Struct</c>, and each of its
/// <see cref="LayerField"/> members is called like the C field, in Pascal case. A field of the file
/// that has no member here fails the test, and so does a member the file does not know.
/// </para>
/// <para>
/// All integers are in the byte order of the machine, because both ends always run on the same
/// one; text is UTF-8, zero-terminated and zero-padded. Fields the header calls <c>reserved</c>
/// have no member: they are written as zero and never read.
/// </para>
/// </remarks>
public static class LayerProtocol
{
    /// <summary><c>CFX_PROTOCOL_VERSION</c>: what the hello says and the daemon's welcome answers.</summary>
    public const uint Version = 2;

    /// <summary>
    /// <c>CFX_MAX_CLIENT_PAYLOAD</c>: the largest payload the daemon sends a client, in bytes. A
    /// header that announces more cannot be believed, and nothing can be read behind it.
    /// </summary>
    public const int MaxClientPayload = 65536;

    /// <summary><c>CFX_MAX_FRAMES_PER_MESSAGE</c>: the most frames one frame message carries.</summary>
    public const int MaxFramesPerMessage = 63;

    /// <summary>
    /// <c>CFX_PROCESS_WINE</c>, a bit of <c>cfx_process_info.flags</c>: the executable is Wine's
    /// loader, and the name is the one of the Windows program it runs.
    /// </summary>
    public const uint ProcessWine = 1;

    /// <summary><c>CFX_PROCESS_HOTKEYS_READ</c>, another bit of it: the layer reads the hotkeys it was given.</summary>
    public const uint ProcessHotkeysRead = 2;

    /// <summary><c>CFX_PROCESS_HOTKEYS_FAILED</c>: the layer cannot read the keys of the process' window.</summary>
    public const uint ProcessHotkeysFailed = 4;

    /// <summary><c>CFX_PROCESS_X11</c>, with either of the two: the window is an X11 window.</summary>
    public const uint ProcessX11 = 8;

    /// <summary><c>CFX_PROCESS_WAYLAND</c>, with either of the two: the window is a Wayland window.</summary>
    public const uint ProcessWayland = 16;

    /// <summary><c>CFX_FEATURE_HOTKEYS</c>, a bit of <c>cfx_welcome.features</c>: the daemon passes hotkeys on.</summary>
    public const uint FeatureHotkeys = 1;

    /// <summary><c>CFX_MAX_HOTKEYS</c>: the most hotkeys a client may name.</summary>
    public const int MaxHotkeys = 8;

    /// <summary><c>CFX_MODIFIER_CTRL</c>, a bit of <c>cfx_hotkey.modifiers</c>.</summary>
    public const uint ModifierCtrl = 1;

    /// <summary><c>CFX_MODIFIER_ALT</c>, a bit of <c>cfx_hotkey.modifiers</c>.</summary>
    public const uint ModifierAlt = 2;

    /// <summary><c>CFX_MODIFIER_SHIFT</c>, a bit of <c>cfx_hotkey.modifiers</c>.</summary>
    public const uint ModifierShift = 4;

    /// <summary><c>CFX_MODIFIER_SUPER</c>, a bit of <c>cfx_hotkey.modifiers</c>.</summary>
    public const uint ModifierSuper = 8;

    /// <summary>
    /// <c>CFX_SOCKET_DIRECTORY_ENV</c>: the environment variable that names another directory for
    /// the sockets, when it holds an absolute path.
    /// </summary>
    public const string SocketDirectoryVariable = "CAPFRAMEX_SOCKET_DIR";

    /// <summary><c>CFX_SOCKET_DIRECTORY</c>: the directory of the sockets, below the home directory.</summary>
    public const string SocketDirectory = ".config/capframex";

    /// <summary><c>CFX_CLIENT_SOCKET_NAME</c>: the stream socket the daemon's clients connect to.</summary>
    public const string ClientSocketName = "capframex-client.sock";

    /// <summary><c>cfx_message_header</c>, which precedes every message.</summary>
    public static class Header
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_message_header";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 16;

        /// <summary>The message type, a <see cref="LayerMessageType"/>.</summary>
        public static readonly LayerField Type = new(0, 4);

        /// <summary>Bytes that follow the header.</summary>
        public static readonly LayerField PayloadSize = new(4, 4);

        /// <summary>When the message was sent, in nanoseconds of <c>CLOCK_MONOTONIC</c>.</summary>
        public static readonly LayerField TimestampNs = new(8, 8);
    }

    /// <summary><c>cfx_welcome</c>, the daemon's answer to a hello.</summary>
    public static class Welcome
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_welcome";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 16;

        /// <summary>The protocol version the daemon speaks.</summary>
        public static readonly LayerField ProtocolVersion = new(0, 4);

        /// <summary>Zero when the versions do not fit; the daemon then closes the connection.</summary>
        public static readonly LayerField Accepted = new(4, 4);

        /// <summary>The version number of the daemon's build.</summary>
        public static readonly LayerField DaemonVersion = new(8, 4);

        /// <summary>What the daemon understands beyond the first build of its protocol version.</summary>
        public static readonly LayerField Features = new(12, 4);
    }

    /// <summary><c>cfx_hotkey</c>, one combination.</summary>
    public static class Hotkey
    {
        /// <summary>The structure's name in the protocol header.</summary>
        public const string Struct = "cfx_hotkey";

        /// <summary>Size of the structure in bytes.</summary>
        public const int Size = 16;

        /// <summary>The client's own number of it.</summary>
        public static readonly LayerField Id = new(0, 4);

        /// <summary>The modifiers, <c>CFX_MODIFIER_*</c>.</summary>
        public static readonly LayerField Modifiers = new(4, 4);

        /// <summary>The key as the X11 keysym it has without shift.</summary>
        public static readonly LayerField Keysym = new(8, 4);

        /// <summary>The key's Linux input code on a US keyboard.</summary>
        public static readonly LayerField KeyCode = new(12, 4);
    }

    /// <summary><c>cfx_hotkeys</c>, all hotkeys of a client.</summary>
    public static class HotkeyList
    {
        /// <summary>The structure's name in the protocol header.</summary>
        public const string Struct = "cfx_hotkeys";

        /// <summary>Size of the structure in bytes.</summary>
        public const int Size = 136;

        /// <summary>How many of the entries count.</summary>
        public static readonly LayerField Count = new(0, 4);

        /// <summary>The entries, <see cref="MaxHotkeys"/> of <see cref="Hotkey"/>.</summary>
        public static readonly LayerField Hotkeys = new(8, 128);
    }

    /// <summary><c>cfx_client_hotkey_press</c>, a hotkey that was pressed.</summary>
    public static class ClientHotkeyPress
    {
        /// <summary>The structure's name in the protocol header.</summary>
        public const string Struct = "cfx_client_hotkey_press";

        /// <summary>Size of the structure in bytes.</summary>
        public const int Size = 16;

        /// <summary>The process whose window had the focus.</summary>
        public static readonly LayerField Pid = new(0, 4);

        /// <summary>The client's number of the hotkey.</summary>
        public static readonly LayerField Id = new(4, 4);

        /// <summary>When the layer read it, in nanoseconds on the monotonic clock.</summary>
        public static readonly LayerField PressedNs = new(8, 8);
    }

    /// <summary><c>cfx_client_hello</c>, the first message of a client.</summary>
    public static class ClientHello
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_client_hello";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 8;

        /// <summary>The protocol version the client speaks.</summary>
        public static readonly LayerField ProtocolVersion = new(0, 4);
    }

    /// <summary><c>cfx_process_ref</c>, which names a process: subscribe, unsubscribe, gone.</summary>
    public static class ProcessRef
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_process_ref";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 8;

        /// <summary>The process id.</summary>
        public static readonly LayerField Pid = new(0, 4);
    }

    /// <summary><c>cfx_client_frames_header</c>, which precedes the frames of a frame message.</summary>
    public static class FramesHeader
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_client_frames_header";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 16;

        /// <summary>The process the frames belong to.</summary>
        public static readonly LayerField Pid = new(0, 4);

        /// <summary>Frames that follow.</summary>
        public static readonly LayerField Count = new(4, 4);

        /// <summary>Frames the layer threw away since its last message that got through.</summary>
        public static readonly LayerField Dropped = new(8, 4);
    }

    /// <summary><c>cfx_frame</c>, one present of one swap chain.</summary>
    public static class Frame
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_frame";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 64;

        /// <summary>Presents of the swap chain so far.</summary>
        public static readonly LayerField FrameNumber = new(0, 8);

        /// <summary>When the present call was entered.</summary>
        public static readonly LayerField PresentStartNs = new(8, 8);

        /// <summary>When the present call returned.</summary>
        public static readonly LayerField PresentEndNs = new(16, 8);

        /// <summary>When the swap chain's previous present call was entered.</summary>
        public static readonly LayerField PreviousStartNs = new(24, 8);

        /// <summary>When the swap chain's previous present call returned.</summary>
        public static readonly LayerField PreviousEndNs = new(32, 8);

        /// <summary>When the frame reached the screen; zero when not measured.</summary>
        public static readonly LayerField DisplayedNs = new(40, 8);

        /// <summary>When the GPU finished the frame; zero when not measured.</summary>
        public static readonly LayerField RenderCompleteNs = new(48, 8);

        /// <summary>The layer's number of the swap chain.</summary>
        public static readonly LayerField SwapchainId = new(56, 4);

        /// <summary>Reserved by the protocol, zero.</summary>
        public static readonly LayerField Flags = new(60, 4);
    }

    /// <summary><c>cfx_process_info</c>, a process that has the layer loaded and connected.</summary>
    public static class ProcessInfo
    {
        /// <summary>The structure's name in the header file.</summary>
        public const string Struct = "cfx_process_info";

        /// <summary>Size of the structure, in bytes.</summary>
        public const int Size = 9224;

        /// <summary>The process id as the kernel names the layer's peer to the daemon.</summary>
        public static readonly LayerField Pid = new(0, 4);

        /// <summary>The process id as the layer named itself.</summary>
        public static readonly LayerField LayerPid = new(4, 4);

        /// <summary>Bits such as <see cref="ProcessWine"/>.</summary>
        public static readonly LayerField Flags = new(8, 4);

        /// <summary>The version number of the layer's build.</summary>
        public static readonly LayerField LayerVersion = new(12, 4);

        /// <summary>32 or 64.</summary>
        public static readonly LayerField PointerBits = new(16, 4);

        /// <summary>Live swap chains; the swap chain fields describe the newest one.</summary>
        public static readonly LayerField SwapchainCount = new(20, 4);

        /// <summary>Width of the newest swap chain.</summary>
        public static readonly LayerField Width = new(24, 4);

        /// <summary>Height of the newest swap chain.</summary>
        public static readonly LayerField Height = new(28, 4);

        /// <summary><c>VkFormat</c> of the newest swap chain.</summary>
        public static readonly LayerField Format = new(32, 4);

        /// <summary><c>VkColorSpaceKHR</c> of the newest swap chain.</summary>
        public static readonly LayerField ColorSpace = new(36, 4);

        /// <summary><c>VkPresentModeKHR</c> the application asked for.</summary>
        public static readonly LayerField PresentMode = new(40, 4);

        /// <summary>The least number of images the application asked for.</summary>
        public static readonly LayerField MinImageCount = new(44, 4);

        /// <summary>PCI vendor of the device the swap chain belongs to.</summary>
        public static readonly LayerField VendorId = new(48, 4);

        /// <summary>PCI device id.</summary>
        public static readonly LayerField DeviceId = new(52, 4);

        /// <summary>Driver version as Vulkan reports it.</summary>
        public static readonly LayerField DriverVersion = new(56, 4);

        /// <summary>Vulkan version of the application's instance.</summary>
        public static readonly LayerField ApiVersion = new(60, 4);

        /// <summary>Engine version of the application's instance.</summary>
        public static readonly LayerField EngineVersion = new(64, 4);

        /// <summary>Application version of the application's instance.</summary>
        public static readonly LayerField ApplicationVersion = new(68, 4);

        /// <summary>File name of the program; under Wine of the Windows program.</summary>
        public static readonly LayerField Name = new(72, 256);

        /// <summary><c>/proc/&lt;pid&gt;/exe</c>; under Wine that is Wine's loader.</summary>
        public static readonly LayerField ExecutablePath = new(328, 4096);

        /// <summary>Under Wine: the Windows program as a path of this system, or empty.</summary>
        public static readonly LayerField ProgramPath = new(4424, 4096);

        /// <summary>The application name of the application's instance.</summary>
        public static readonly LayerField ApplicationName = new(8520, 128);

        /// <summary>The engine name of the application's instance.</summary>
        public static readonly LayerField EngineName = new(8648, 64);

        /// <summary>The device the newest swap chain belongs to.</summary>
        public static readonly LayerField GpuName = new(8712, 256);

        /// <summary>What started the process, outermost first.</summary>
        public static readonly LayerField Launcher = new(8968, 256);
    }
}
