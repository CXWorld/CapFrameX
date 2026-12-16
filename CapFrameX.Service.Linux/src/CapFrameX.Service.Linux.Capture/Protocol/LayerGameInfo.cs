using System.Buffers.Binary;
using System.Text;

namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// A process as the daemon describes it to its clients: the payload of
/// <see cref="LayerMessageType.GameStarted"/>, <see cref="LayerMessageType.GameUpdated"/> and
/// <see cref="LayerMessageType.GameStopped"/>.
/// </summary>
/// <remarks>
/// Mirrors <c>GameDetectedPayload</c> in the native <c>common.h</c>. The struct is not packed, but
/// its members need no padding: a 32-bit process id, four character arrays whose lengths are
/// multiples of four, two 32-bit values and a byte with three bytes of explicit padding. The daemon
/// fills only what the origin of the message knows: a process its monitor found has an executable
/// path and nothing of the layer, a process a layer announced has no path.
/// </remarks>
/// <param name="ProcessId">Process the message is about.</param>
/// <param name="Name">Process name as the daemon reports it.</param>
/// <param name="ExecutablePath">Path of the executable, or empty when the daemon did not read one.</param>
/// <param name="Launcher">Launcher chain the daemon detected, or empty.</param>
/// <param name="GpuName">GPU the layer runs on, or empty before the layer knows its device.</param>
/// <param name="ResolutionWidth">Swap chain width, or zero without a swap chain.</param>
/// <param name="ResolutionHeight">Swap chain height, or zero without a swap chain.</param>
/// <param name="PresentTimingSupported">Whether the layer found a present timing extension on its device.</param>
public readonly record struct LayerGameInfo(
    int ProcessId,
    string Name,
    string ExecutablePath,
    string Launcher,
    string GpuName,
    uint ResolutionWidth,
    uint ResolutionHeight,
    bool PresentTimingSupported)
{
    /// <summary>Length of the name fields (<c>MAX_GAME_NAME_LENGTH</c>), in bytes.</summary>
    public const int NameLength = 256;

    /// <summary>Length of the path field (<c>MAX_PATH_LENGTH</c>, Linux' <c>PATH_MAX</c>), in bytes.</summary>
    public const int PathLength = 4096;

    /// <summary>Size of the payload on the wire, in bytes.</summary>
    public const int Size = 4880;

    private const int NameOffset = 4;
    private const int PathOffset = NameOffset + NameLength;
    private const int LauncherOffset = PathOffset + PathLength;
    private const int GpuNameOffset = LauncherOffset + NameLength;
    private const int WidthOffset = GpuNameOffset + NameLength;
    private const int HeightOffset = WidthOffset + 4;
    private const int PresentTimingOffset = HeightOffset + 4;

    /// <summary>
    /// Reads the payload. Returns <c>false</c> when the buffer is shorter than <see cref="Size"/>.
    /// </summary>
    /// <param name="source">Payload of a game message.</param>
    /// <param name="info">The process when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> source, out LayerGameInfo info)
    {
        if (source.Length < Size)
        {
            info = default;
            return false;
        }

        info = new LayerGameInfo(
            BinaryPrimitives.ReadInt32LittleEndian(source),
            ReadText(source.Slice(NameOffset, NameLength)),
            ReadText(source.Slice(PathOffset, PathLength)),
            ReadText(source.Slice(LauncherOffset, NameLength)),
            ReadText(source.Slice(GpuNameOffset, NameLength)),
            BinaryPrimitives.ReadUInt32LittleEndian(source[WidthOffset..]),
            BinaryPrimitives.ReadUInt32LittleEndian(source[HeightOffset..]),
            source[PresentTimingOffset] != 0);

        return true;
    }

    /// <summary>
    /// Reads only the process id, the one field every client of the daemon takes from
    /// <see cref="LayerMessageType.GameStopped"/>. Returns <c>false</c> when the buffer is too short.
    /// </summary>
    /// <param name="source">Payload of a game message.</param>
    /// <param name="processId">The process id when this returns <c>true</c>.</param>
    public static bool TryReadProcessId(ReadOnlySpan<byte> source, out int processId)
    {
        if (source.Length < sizeof(int))
        {
            processId = 0;
            return false;
        }

        processId = BinaryPrimitives.ReadInt32LittleEndian(source);
        return true;
    }

    /// <summary>A C string in a fixed field: up to the first NUL, or the whole field without one.</summary>
    private static string ReadText(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);

        return Encoding.UTF8.GetString(end < 0 ? field : field[..end]);
    }
}
