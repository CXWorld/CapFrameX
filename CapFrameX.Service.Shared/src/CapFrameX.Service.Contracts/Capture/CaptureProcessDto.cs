namespace CapFrameX.Service.Contracts.Capture;

/// <summary>One presenting process, as the capture's process list shows it.</summary>
/// <param name="ProcessId">Its process id.</param>
/// <param name="Name">Its executable name, without extension.</param>
/// <param name="GameName">The game's name, when CapFrameX knows the executable as one.</param>
/// <param name="GraphicsApi">The graphics runtime the source saw, when it named one.</param>
/// <param name="PresentMode">Present mode of most of its recent presents.</param>
/// <param name="FramesPerSecond">Presents per second over the last seconds.</param>
/// <param name="GpuBusyShare">Share of the time the GPU was busy with its frames; <c>null</c> where unmeasured.</param>
/// <param name="IdleSeconds">Seconds since it presented last.</param>
/// <param name="HasGeneratedFrames">Whether it showed generated frames lately.</param>
/// <param name="RecentFrameTimes">Its latest frame times in milliseconds, for a sparkline.</param>
/// <param name="Ignored">Whether its name is on the ignore list.</param>
/// <param name="IsTarget">Whether it is what a capture would record.</param>
public sealed record CaptureProcessDto(
    int ProcessId,
    string Name,
    string? GameName,
    string? GraphicsApi,
    string? PresentMode,
    double FramesPerSecond,
    double? GpuBusyShare,
    int IdleSeconds,
    bool HasGeneratedFrames,
    IReadOnlyList<double> RecentFrameTimes,
    bool Ignored,
    bool IsTarget)
{
    /// <summary>The GPU it presents on, as the driver names it, when the frame source knows it.</summary>
    public string? GpuName { get; init; }

    /// <summary>The version of that GPU's driver, when the frame source knows it: <c>595.71.05</c>, <c>Mesa 25.1.5</c>.</summary>
    public string? GpuDriver { get; init; }
}

/// <summary>The process list: every presenting process, the target, and the ignore list.</summary>
/// <param name="Processes">Every process the source sees presenting, the ignored ones included and marked.</param>
/// <param name="Target">The target; <c>null</c> without one.</param>
/// <param name="IgnoredNames">The names on the ignore list, sorted.</param>
/// <param name="Watching">Whether the frame source is running; the list is empty while it is not.</param>
public sealed record CaptureProcessesDto(
    IReadOnlyList<CaptureProcessDto> Processes,
    CaptureTargetDto? Target,
    IReadOnlyList<string> IgnoredNames,
    bool Watching);

/// <summary>Puts a process name on the ignore list.</summary>
/// <param name="Name">The executable name, with or without extension.</param>
public sealed record CaptureIgnoreRequest(string Name);
