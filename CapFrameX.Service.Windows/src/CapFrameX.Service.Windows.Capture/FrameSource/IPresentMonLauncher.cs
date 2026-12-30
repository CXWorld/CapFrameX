using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Capture.FrameSource;

/// <summary>Starts and stops PresentMon and hands over what it writes, line by line.</summary>
/// <remarks>
/// Its own seam so the frame source can be tested on recorded output: starting the real PresentMon
/// needs administrator rights and a game.
/// </remarks>
public interface IPresentMonLauncher
{
    /// <summary>Whether PresentMon can run here, and why not.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>The version of the PresentMon build that is started.</summary>
    string Version { get; }

    /// <summary>Starts PresentMon.</summary>
    /// <param name="onLine">Receives each line of its standard output, on its output thread.</param>
    /// <param name="onEnded">
    /// Called once when it ends without <see cref="Stop"/> - its session was ended by another program, or it was killed - with
    /// what is known about it: its exit code and its last error. It can be started again from then on.
    /// </param>
    /// <returns>Whether it started.</returns>
    bool Start(Action<string> onLine, Action<string> onEnded);

    /// <summary>Stops it and ends its ETW session.</summary>
    void Stop();

    /// <summary>The events Windows has dropped for PresentMon since its start; <c>null</c> where that is not known.</summary>
    uint? LostEvents => null;

    /// <summary>Whether the trace session of a crashed Intel service is there, which can block PresentMon (<see cref="IntelTraceSession"/>).</summary>
    bool IsIntelSessionOrphaned => false;
}

/// <summary>What the frame source needs to know about a process beyond its frames.</summary>
public interface IProcessInspector
{
    /// <summary>Whether the process is still running; a process that denies the question is.</summary>
    /// <param name="processId">The process.</param>
    bool IsAlive(int processId);

    /// <summary>The full path of its executable, or <c>null</c> where it cannot be read.</summary>
    /// <param name="processId">The process.</param>
    string? ExecutablePath(int processId);
}
