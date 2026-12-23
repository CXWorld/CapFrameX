namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Exit codes the frontend interprets when the service fails to come up, the same on every platform.
/// </summary>
/// <remarks>
/// The frontend cannot ask a process that already exited what went wrong, so the code is the whole
/// message: each one maps to a repair action it can offer instead of "the service did not start".
/// </remarks>
public static class ServiceExitCode
{
    /// <summary>The service stopped normally, or a switch did what it says.</summary>
    public const int Ok = 0;

    /// <summary>It ended with an error nobody handled; the log says which.</summary>
    public const int Failed = 1;

    /// <summary>
    /// The process is not elevated. PresentMon and PawnIO cannot work, so it stops instead of
    /// serving half an API; the frontend offers to repair the scheduled task. Windows only.
    /// </summary>
    public const int NotElevated = 2;

    /// <summary>The loopback port is taken by something else than the service of this runtime directory.</summary>
    public const int PortInUse = 3;

    /// <summary>
    /// A service with the same runtime directory already runs. Nothing was written; its port and token
    /// are in that directory, so a frontend attaches to it.
    /// </summary>
    public const int AlreadyRunning = 4;

    /// <summary>The start with the system was not set up, for a reason that lies in the installation; the output says which.</summary>
    public const int AutostartRefused = 5;
}
