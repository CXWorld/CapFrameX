using System.Runtime.InteropServices;

namespace CapFrameX.Service.Capture.FrameSource;

/// <summary>Asks Windows about a process, with the least access that answers.</summary>
/// <remarks>
/// <c>PROCESS_QUERY_LIMITED_INFORMATION</c> only, which protected processes and kernel anti-cheats
/// grant where they refuse more; 1.x's process list reads liveness and paths the same way. Only a
/// conclusive answer counts as exited - a PID Windows no longer knows, or an exit code - so a
/// process that denies the question stays listed (1.x, <c>ProcessHelper.IsProcessAlive</c>).
/// </remarks>
public sealed partial class Win32ProcessInspector : IProcessInspector
{
    private const uint QueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;
    private const int ErrorInvalidParameter = 87;

    /// <inheritdoc />
    public bool IsAlive(int processId)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, processId);

        if (handle == IntPtr.Zero)
        {
            // 87: Windows does not know the PID - it exited. Anything else, access denied above all,
            // says nothing about whether it runs.
            return Marshal.GetLastPInvokeError() != ErrorInvalidParameter;
        }

        try
        {
            return !GetExitCodeProcess(handle, out var exitCode) || exitCode == StillActive;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <inheritdoc />
    public string? ExecutablePath(int processId)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, processId);

        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return ReadImageName(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    private static unsafe string? ReadImageName(IntPtr handle)
    {
        var buffer = stackalloc char[1024];
        var size = 1024;

        return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(IntPtr process, uint flags, char* name, ref int size);
}
