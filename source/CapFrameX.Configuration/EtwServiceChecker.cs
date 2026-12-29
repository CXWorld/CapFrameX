using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.ServiceProcess;

namespace CapFrameX.Configuration
{
    /// <summary>
    /// Checks for conflicting ETW trace sessions that may interfere with PresentMon.
    /// </summary>
    public static class EtwServiceChecker
    {
        private const string FrameViewServiceName = "FrameViewService";
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

        /// <summary>
        /// The trace session of Intel's "Energy Server Service queencreek", a part of the Intel System Usage Report.
        /// When the service crashes, the session stays without a consumer, and once its buffers are full, no
        /// PresentMon gets a frame any more.
        /// </summary>
        public const string IntelSessionName = "DCA_PMON";

        /// <summary>
        /// The service that owns <see cref="IntelSessionName"/>, as Windows lists it.
        /// </summary>
        public const string IntelServiceDisplayName = "Energy Server Service queencreek";

        private const string IntelServiceName = "ESRV_SVC_QUEENCREEK";

        // PresentMon's default; CapFrameX passes no --session_name.
        private const string PresentMonSessionName = "PresentMon";

        /// <summary>
        /// Checks if FrameViewService ETW session is running.
        /// </summary>
        /// <returns>True if FrameViewService is detected, false otherwise.</returns>
        public static bool IsFrameViewServiceRunning()
            => IsFrameViewServiceRunning(DefaultTimeout);

        /// <summary>
        /// Checks if FrameViewService ETW session is running.
        /// </summary>
        /// <returns>True if FrameViewService is detected, false otherwise.</returns>
        public static bool IsFrameViewServiceRunning(TimeSpan timeout)
        {
            try
            {
                var processStartInfo = new ProcessStartInfo
                {
                    FileName = "logman",
                    Arguments = "query -ets",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(processStartInfo))
                {
                    if (process == null)
                        return false;

                    // Read while it runs: with many sessions the list is longer than the pipe takes, and logman
                    // would wait for a reader until the timeout.
                    var output = process.StandardOutput.ReadToEndAsync();
                    var timeoutMilliseconds = (int)Math.Min(
                        Math.Max(timeout.TotalMilliseconds, 1),
                        int.MaxValue);

                    if (!process.WaitForExit(timeoutMilliseconds))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch { }

                        return false;
                    }

                    return output.GetAwaiter().GetResult().IndexOf(FrameViewServiceName, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (Exception)
            {
                // If we can't check, assume it's not running
                return false;
            }
        }

        /// <summary>
        /// Whether the session of Intel's service is still there although the service does not run. While it runs, the
        /// session is harmless.
        /// </summary>
        public static bool IsIntelSessionOrphaned()
            => IsServiceStopped(IntelServiceName) && EtwSession.Exists(IntelSessionName);

        /// <summary>
        /// Ends the orphaned session of Intel's service. The service itself stays as it is, and so does the session if
        /// the service runs again.
        /// </summary>
        /// <returns>True if no orphaned session is left.</returns>
        public static bool EndOrphanedIntelSession()
            => !IsIntelSessionOrphaned() || EtwSession.End(IntelSessionName);

        /// <summary>
        /// The events Windows has dropped for the PresentMon of CapFrameX since its start, null while it does not run.
        /// </summary>
        public static uint? GetLostPresentMonEvents()
            => EtwSession.GetLostEvents(PresentMonSessionName);

        /// <summary>
        /// Whether a service is installed and stopped.
        /// </summary>
        internal static bool IsServiceStopped(string serviceName)
        {
            // ServiceController throws for a service that is not installed, as Intel's on most PCs.
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName))
            {
                if (key == null)
                    return false;
            }

            try
            {
                using (var service = new ServiceController(serviceName))
                    return service.Status == ServiceControllerStatus.Stopped;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
            {
                return false;
            }
        }
    }
}
