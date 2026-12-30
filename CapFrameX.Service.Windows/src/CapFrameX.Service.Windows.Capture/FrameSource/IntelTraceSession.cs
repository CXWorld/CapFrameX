using System.ComponentModel;
using System.ServiceProcess;
using Microsoft.Win32;

namespace CapFrameX.Service.Capture.FrameSource;

/// <summary>
/// The trace session of Intel's "Energy Server Service queencreek", a part of the Intel System Usage Report. When the
/// service crashes, the session stays without a consumer, and once its buffers are full Windows drops the events of every
/// PresentMon (CapFrameX 1.9.4, <c>.claude/rules/capture/blocked-frames.md</c>). While the service runs it is harmless.
/// </summary>
internal static class IntelTraceSession
{
    /// <summary>What the user is told.</summary>
    public const string Reason =
        "Windows delivers no frames: Intel's \"Energy Server Service queencreek\" crashed and left its trace session DCA_PMON behind. "
        + "Start that service again, restart the PC, or end the session as administrator with: logman stop DCA_PMON -ets";

    private const string SessionName = "DCA_PMON";
    private const string ServiceName = "ESRV_SVC_QUEENCREEK";

    /// <summary>Whether the session is there although the service does not run.</summary>
    public static bool IsOrphaned() => IsServiceStopped(ServiceName) && TraceSession.Exists(SessionName);

    private static bool IsServiceStopped(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        // ServiceController throws for a service that is not installed, as Intel's on most PCs.
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
        {
            if (key is null)
            {
                return false;
            }
        }

        try
        {
            using var service = new ServiceController(name);

            return service.Status == ServiceControllerStatus.Stopped;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }
}
