namespace CapFrameX.Service.Linux.Capture.FrameSource;

/// <summary>What the frame source needs to know about a process beyond its frames.</summary>
/// <remarks>
/// Its own seam, as on Windows, so the frame source can be tested without the processes it lists.
/// </remarks>
public interface IProcessInspector
{
    /// <summary>
    /// Whether the process is still running. Only a conclusive answer counts as exited; a process
    /// the system does not let the service ask about is running.
    /// </summary>
    /// <param name="processId">The process.</param>
    bool IsAlive(int processId);

    /// <summary>The full path of its executable, or <c>null</c> where it cannot be read.</summary>
    /// <param name="processId">The process.</param>
    string? ExecutablePath(int processId);
}
