namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>A combination the layers are to report presses of (<c>cfx_hotkey</c>).</summary>
/// <param name="Id">This client's number of it, which a press names.</param>
/// <param name="Modifiers">The modifiers that have to be held, and no others: <c>CFX_MODIFIER_*</c> bits.</param>
/// <param name="Keysym">
/// The key as the X11 keysym it has without shift. The layer looks it up in the active keyboard
/// layout, so <c>Alt+Z</c> is the key that says Z, as on Windows.
/// </param>
/// <param name="KeyCode">
/// The Linux input code of the key on a US keyboard, for a layout that has no key with that symbol.
/// </param>
public readonly record struct LayerHotkey(uint Id, uint Modifiers, uint Keysym, uint KeyCode);

/// <summary>A press of one of them: the payload of <see cref="LayerMessageType.HotkeyPressed"/>.</summary>
/// <param name="ProcessId">The process whose window had the focus.</param>
/// <param name="Id">The number of the hotkey.</param>
/// <param name="PressedNs">When the layer read it, in nanoseconds on the monotonic clock.</param>
public readonly record struct LayerHotkeyPress(int ProcessId, uint Id, ulong PressedNs)
{
    /// <summary>Size of the payload on the wire, in bytes.</summary>
    public const int Size = LayerProtocol.ClientHotkeyPress.Size;

    /// <summary>Reads the payload. Returns <c>false</c> unless it is exactly <see cref="Size"/> bytes long.</summary>
    /// <param name="payload">Payload of the message.</param>
    /// <param name="press">The press when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> payload, out LayerHotkeyPress press)
    {
        if (payload.Length != Size)
        {
            press = default;
            return false;
        }

        press = new LayerHotkeyPress(
            LayerProtocol.ClientHotkeyPress.Pid.ReadInt32(payload),
            LayerProtocol.ClientHotkeyPress.Id.ReadUInt32(payload),
            LayerProtocol.ClientHotkeyPress.PressedNs.ReadUInt64(payload));

        return true;
    }
}
