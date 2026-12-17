using System.Diagnostics.CodeAnalysis;

namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// A process that has the Vulkan layer loaded and connected, as the daemon knows it: the payload
/// of <see cref="LayerMessageType.Process"/>.
/// </summary>
/// <remarks>
/// <para>
/// Mirrors <c>cfx_process_info</c>. The daemon sends it when a layer said hello and again whenever
/// something changed, a swap chain above all, so the latest one counts. Who the process is, the
/// daemon asks the kernel: the process id is the one of the socket's peer, and name, executable
/// and launcher come from <c>/proc</c>. What the application said about itself
/// (<see cref="ApplicationName"/>, <see cref="EngineName"/>, the versions) is passed on as the
/// layer read it from the Vulkan instance.
/// </para>
/// <para>
/// The swap chain fields describe the newest live swap chain and are zero while
/// <see cref="SwapchainCount"/> is - which is why zero in <see cref="PresentMode"/> means
/// "immediate" only with a swap chain. The device fields keep what the last swap chain said.
/// </para>
/// </remarks>
public sealed record LayerProcessInfo
{
    /// <summary>Size of the payload on the wire, in bytes.</summary>
    public const int Size = LayerProtocol.ProcessInfo.Size;

    /// <summary>The process id as the kernel names the layer's peer to the daemon.</summary>
    public int ProcessId { get; init; }

    /// <summary>
    /// The process id as the layer named itself; differs inside a PID namespace such as a
    /// container's.
    /// </summary>
    public int LayerProcessId { get; init; }

    /// <summary>Bits such as <see cref="LayerProtocol.ProcessWine"/>.</summary>
    public uint Flags { get; init; }

    /// <summary>The version number of the layer's build.</summary>
    public uint LayerVersion { get; init; }

    /// <summary>Whether the process is a 32-bit or a 64-bit one.</summary>
    public uint PointerBits { get; init; }

    /// <summary>How many swap chains the process has right now.</summary>
    public uint SwapchainCount { get; init; }

    /// <summary>Width of the newest swap chain, in pixels.</summary>
    public uint Width { get; init; }

    /// <summary>Height of the newest swap chain, in pixels.</summary>
    public uint Height { get; init; }

    /// <summary><c>VkFormat</c> of the newest swap chain.</summary>
    public uint Format { get; init; }

    /// <summary><c>VkColorSpaceKHR</c> of the newest swap chain.</summary>
    public uint ColorSpace { get; init; }

    /// <summary><c>VkPresentModeKHR</c> the application asked for with the newest swap chain.</summary>
    public uint PresentMode { get; init; }

    /// <summary>The least number of images the application asked for.</summary>
    public uint MinImageCount { get; init; }

    /// <summary>PCI vendor id of the device the newest swap chain belongs to.</summary>
    public uint VendorId { get; init; }

    /// <summary>PCI device id of that device.</summary>
    public uint DeviceId { get; init; }

    /// <summary>Driver version of that device, as Vulkan reports it.</summary>
    public uint DriverVersion { get; init; }

    /// <summary>Vulkan version the application asked for; zero when it named none.</summary>
    public uint ApiVersion { get; init; }

    /// <summary>Engine version the application named.</summary>
    public uint EngineVersion { get; init; }

    /// <summary>Application version the application named.</summary>
    public uint ApplicationVersion { get; init; }

    /// <summary>
    /// File name of the program: of the executable, or under Wine of the Windows program it runs.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary><c>/proc/&lt;pid&gt;/exe</c>; under Wine that is Wine's loader.</summary>
    public string ExecutablePath { get; init; } = string.Empty;

    /// <summary>
    /// Under Wine: the Windows program as a path of this system, when the daemon could follow its
    /// drive to a file. Empty otherwise.
    /// </summary>
    public string ProgramPath { get; init; } = string.Empty;

    /// <summary>
    /// The application name of the Vulkan instance. DXVK and vkd3d-proton put the game's
    /// executable there.
    /// </summary>
    public string ApplicationName { get; init; } = string.Empty;

    /// <summary>The engine name of the Vulkan instance: <c>DXVK</c>, <c>vkd3d</c>, an engine's name, or empty.</summary>
    public string EngineName { get; init; } = string.Empty;

    /// <summary>The device the newest swap chain belongs to; empty before the first swap chain.</summary>
    public string GpuName { get; init; } = string.Empty;

    /// <summary>What started the process, outermost first: <c>Steam &gt; Proton</c>.</summary>
    public string Launcher { get; init; } = string.Empty;

    /// <summary>Whether the executable is Wine's loader, so that <see cref="Name"/> is a Windows program.</summary>
    public bool IsWine => (Flags & LayerProtocol.ProcessWine) != 0;

    /// <summary>
    /// Reads the payload. Returns <c>false</c> unless it is exactly <see cref="Size"/> bytes long:
    /// a payload of another length is not this structure.
    /// </summary>
    /// <param name="payload">Payload of a process message.</param>
    /// <param name="info">The process when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> payload, [NotNullWhen(true)] out LayerProcessInfo? info)
    {
        if (payload.Length != Size)
        {
            info = null;
            return false;
        }

        info = new LayerProcessInfo
        {
            ProcessId = LayerProtocol.ProcessInfo.Pid.ReadInt32(payload),
            LayerProcessId = LayerProtocol.ProcessInfo.LayerPid.ReadInt32(payload),
            Flags = LayerProtocol.ProcessInfo.Flags.ReadUInt32(payload),
            LayerVersion = LayerProtocol.ProcessInfo.LayerVersion.ReadUInt32(payload),
            PointerBits = LayerProtocol.ProcessInfo.PointerBits.ReadUInt32(payload),
            SwapchainCount = LayerProtocol.ProcessInfo.SwapchainCount.ReadUInt32(payload),
            Width = LayerProtocol.ProcessInfo.Width.ReadUInt32(payload),
            Height = LayerProtocol.ProcessInfo.Height.ReadUInt32(payload),
            Format = LayerProtocol.ProcessInfo.Format.ReadUInt32(payload),
            ColorSpace = LayerProtocol.ProcessInfo.ColorSpace.ReadUInt32(payload),
            PresentMode = LayerProtocol.ProcessInfo.PresentMode.ReadUInt32(payload),
            MinImageCount = LayerProtocol.ProcessInfo.MinImageCount.ReadUInt32(payload),
            VendorId = LayerProtocol.ProcessInfo.VendorId.ReadUInt32(payload),
            DeviceId = LayerProtocol.ProcessInfo.DeviceId.ReadUInt32(payload),
            DriverVersion = LayerProtocol.ProcessInfo.DriverVersion.ReadUInt32(payload),
            ApiVersion = LayerProtocol.ProcessInfo.ApiVersion.ReadUInt32(payload),
            EngineVersion = LayerProtocol.ProcessInfo.EngineVersion.ReadUInt32(payload),
            ApplicationVersion = LayerProtocol.ProcessInfo.ApplicationVersion.ReadUInt32(payload),
            Name = LayerProtocol.ProcessInfo.Name.ReadText(payload),
            ExecutablePath = LayerProtocol.ProcessInfo.ExecutablePath.ReadText(payload),
            ProgramPath = LayerProtocol.ProcessInfo.ProgramPath.ReadText(payload),
            ApplicationName = LayerProtocol.ProcessInfo.ApplicationName.ReadText(payload),
            EngineName = LayerProtocol.ProcessInfo.EngineName.ReadText(payload),
            GpuName = LayerProtocol.ProcessInfo.GpuName.ReadText(payload),
            Launcher = LayerProtocol.ProcessInfo.Launcher.ReadText(payload),
        };

        return true;
    }
}
