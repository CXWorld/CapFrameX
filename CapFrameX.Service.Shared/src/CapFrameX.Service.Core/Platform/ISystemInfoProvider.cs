namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// The PC as a capture records it, in the words CapFrameX 1.x writes. A member is <c>null</c> where nobody could say, and the
/// record leaves it out.
/// </summary>
public sealed record SystemDescription
{
    /// <summary>What the PC is called on its network.</summary>
    public string? DeviceName { get; init; }

    /// <summary>The processor, for example <c>Intel Core Ultra X7 358H</c>.</summary>
    public string? Processor { get; init; }

    /// <summary>The graphics card the game ran on, else the one a game would mostly run on.</summary>
    public string? GraphicsCard { get; init; }

    /// <summary>The version of its driver.</summary>
    public string? GraphicsDriver { get; init; }

    /// <summary>Size, modules and speed where they are known: <c>32GB (2x16GB) 6000MT/s</c>.</summary>
    public string? Memory { get; init; }

    /// <summary>The brand and the board, for example <c>ASUS ROG STRIX X870E-E GAMING WIFI</c>.</summary>
    public string? Mainboard { get; init; }

    /// <summary>The operating system with its build.</summary>
    public string? OperatingSystem { get; init; }

    /// <summary>Whether the processor reaches all of the graphics memory: <c>Enabled</c>, <c>Partial</c>, <c>Disabled</c>.</summary>
    public string? ResizableBar { get; init; }

    /// <summary>Windows' game mode: <c>Enabled</c> or <c>Disabled</c>.</summary>
    public string? GameMode { get; init; }

    /// <summary>Whether the graphics card schedules its own work: <c>Enabled</c> or <c>Disabled</c>.</summary>
    public string? HardwareScheduling { get; init; }

    /// <summary>This one with what another knows besides, which counts where both do.</summary>
    /// <param name="other">The other one.</param>
    public SystemDescription With(SystemDescription other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return new SystemDescription
        {
            DeviceName = other.DeviceName ?? DeviceName,
            Processor = other.Processor ?? Processor,
            GraphicsCard = other.GraphicsCard ?? GraphicsCard,
            GraphicsDriver = other.GraphicsDriver ?? GraphicsDriver,
            Memory = other.Memory ?? Memory,
            Mainboard = other.Mainboard ?? Mainboard,
            OperatingSystem = other.OperatingSystem ?? OperatingSystem,
            ResizableBar = other.ResizableBar ?? ResizableBar,
            GameMode = other.GameMode ?? GameMode,
            HardwareScheduling = other.HardwareScheduling ?? HardwareScheduling,
        };
    }
}

/// <summary>
/// Platform port for what a PC is: WMI, the registry and the setup API on Windows, the kernel's files on Linux.
/// </summary>
/// <remarks>
/// The processor and the graphics card come from the sensors' catalogue where there is one, which names them as CapFrameX 1.x
/// does; what a provider says about them stands in where there is none.
/// </remarks>
public interface ISystemInfoProvider
{
    /// <summary>
    /// Reads what stays as it is while the PC runs. In parts, each as soon as it is known: one question that takes long, or never
    /// ends, keeps none of the others back. Called in the background, and again only where something was left open.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reading.</param>
    IAsyncEnumerable<SystemDescription> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>What the user can change while the PC runs. Asked for every capture, so it must be quick.</summary>
    SystemDescription ReadChanging();
}
