namespace CapFrameX.Service.Contracts.Frames;

/// <summary>
/// What a frame source saw a process present during the last seconds: the statistics the process
/// list shows and the automatic target selection weighs when several processes present.
/// </summary>
/// <param name="IdleSeconds">Whole seconds since the process presented last; 0 within the current second.</param>
/// <param name="PresentsPerSecond">Presents per second over the measured seconds; 0 before the first second is complete.</param>
/// <param name="GpuBusyShare">
/// Share (0..1) of the measured seconds the GPU was busy with the process' frames. <c>null</c> before
/// the first second is complete and where the source cannot measure GPU time.
/// </param>
/// <param name="PresentMode">Present mode of the latest present.</param>
/// <param name="DominantPresentMode">
/// Present mode of most presents during the current and the previous second; a tie goes to the
/// latest present's. One differing present - a single composed frame - does not decide it.
/// </param>
/// <param name="HasGeneratedFrames">Whether a generated frame (frame generation) was seen during the measured seconds.</param>
/// <param name="RecentFrameTimes">
/// The latest frame times in milliseconds, oldest first, few enough for a sparkline in the list.
/// </param>
public sealed record ProcessActivity(
    int IdleSeconds,
    double PresentsPerSecond,
    double? GpuBusyShare,
    string? PresentMode,
    string? DominantPresentMode,
    bool HasGeneratedFrames,
    IReadOnlyList<double> RecentFrameTimes);
