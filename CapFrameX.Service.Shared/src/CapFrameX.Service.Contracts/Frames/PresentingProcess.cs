namespace CapFrameX.Service.Contracts.Frames;

/// <summary>A process the frame source currently sees presenting.</summary>
/// <param name="ProcessId">Operating system process id.</param>
/// <param name="ProcessName">Executable name without extension.</param>
/// <param name="GraphicsApi">Graphics API the source detected, when it knows one.</param>
public sealed record PresentingProcess(int ProcessId, string ProcessName, string? GraphicsApi = null)
{
    /// <summary>
    /// Full path of the executable, when the source could read it. The automatic target selection
    /// recognises a game by the library folder it is installed in.
    /// </summary>
    public string? ExecutablePath { get; init; }

    /// <summary>The GPU it presents on, as the driver names it, when the source knows it.</summary>
    public string? GpuName { get; init; }

    /// <summary>The version of that GPU's driver, when the source knows it: <c>595.71.05</c>, <c>Mesa 25.1.5</c>.</summary>
    public string? GpuDriver { get; init; }

    /// <summary>What the process presented during the last seconds; <c>null</c> before anything was counted.</summary>
    public ProcessActivity? Activity { get; init; }
}
