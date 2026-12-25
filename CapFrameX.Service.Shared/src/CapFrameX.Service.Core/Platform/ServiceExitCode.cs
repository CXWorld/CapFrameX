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

    /// <summary>The database cannot be opened, or is damaged. It was left as it is; the log says which file it is.</summary>
    public const int DatabaseUnusable = 6;

    /// <summary>The database is from a later version, which this one must not write into. It was left as it is.</summary>
    public const int DatabaseNewer = 7;

    /// <summary>An update changes the form of the database and could not make the copy it makes before. Nothing was changed; the log says why.</summary>
    public const int DatabaseNotCopied = 8;

    /// <summary>An update could not change the form of the database. The log says where the copy from before is, and how to go back to it.</summary>
    public const int DatabaseNotChanged = 9;

    /// <summary>As <see cref="DatabaseNewer"/>, and beside it lies a copy that this version can work with. The log says which and how.</summary>
    public const int DatabaseNewerWithCopy = 10;

    /// <summary>
    /// The starter of the scheduled task found no service beside it. This and the two below are not the service's: the task ends with
    /// them where the service never ran, and with the service's own code everywhere else. Windows only.
    /// </summary>
    public const int StarterFoundNoService = 100;

    /// <summary>The starter could not start the service, for a reason that lies in Windows or in the file.</summary>
    public const int StarterCouldNotStart = 101;

    /// <summary>The task ran without administrator rights, which the service's program demands.</summary>
    public const int StarterNotElevated = 102;
}
