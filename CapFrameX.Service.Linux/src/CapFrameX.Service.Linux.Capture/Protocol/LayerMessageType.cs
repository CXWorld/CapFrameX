namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// The messages a client and the capture daemon exchange (<c>cfx_message_type</c>).
/// </summary>
/// <remarks>
/// Only the client side of the protocol: what a layer and the daemon say to each other
/// (<c>CFX_MSG_LAYER_*</c>) never reaches a client. A type that is not listed here belongs to a
/// later protocol and is skipped, which its header's payload size makes possible.
/// </remarks>
public enum LayerMessageType : uint
{
    /// <summary>
    /// <c>CFX_MSG_CLIENT_HELLO</c>, client to daemon: the first message of a client, with the
    /// protocol version it speaks.
    /// </summary>
    ClientHello = 0x201,

    /// <summary><c>CFX_MSG_CLIENT_SUBSCRIBE</c>, client to daemon: the frames of this process, please.</summary>
    ClientSubscribe = 0x202,

    /// <summary><c>CFX_MSG_CLIENT_UNSUBSCRIBE</c>, client to daemon: no more frames of this process.</summary>
    ClientUnsubscribe = 0x203,

    /// <summary>
    /// <c>CFX_MSG_CLIENT_HOTKEYS</c>, client to daemon: the hotkeys to report presses of, in the
    /// processes the client subscribed to. Replaces the ones before.
    /// </summary>
    ClientHotkeys = 0x204,

    /// <summary><c>CFX_MSG_CLIENT_WELCOME</c>, daemon to client: the answer to the hello.</summary>
    ClientWelcome = 0x281,

    /// <summary>
    /// <c>CFX_MSG_PROCESS</c>, daemon to client: a process with the layer, new or changed.
    /// </summary>
    Process = 0x282,

    /// <summary><c>CFX_MSG_PROCESS_GONE</c>, daemon to client: the layer of a process disconnected.</summary>
    ProcessGone = 0x283,

    /// <summary>
    /// <c>CFX_MSG_FRAMES</c>, daemon to client: frames of a process the client subscribed to.
    /// </summary>
    Frames = 0x284,

    /// <summary><c>CFX_MSG_HOTKEY_PRESSED</c>, daemon to client: one of its hotkeys was pressed.</summary>
    HotkeyPressed = 0x285,
}
