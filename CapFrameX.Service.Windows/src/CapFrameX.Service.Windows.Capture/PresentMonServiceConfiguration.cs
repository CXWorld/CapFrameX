using CapFrameX.Service.Capture.Contracts;
using CapFrameX.Service.Capture.FrameSource;
using System.Text;

namespace CapFrameX.Service.Capture;

/// <summary>
/// Configuration for PresentMon capture service.
/// </summary>
public sealed class PresentMonServiceConfiguration : IServiceStartInfo
{
    private static readonly string PresentMonPath = Path.Combine("PresentMon", PresentMonLauncher.ExecutableName);

    public string FileName => PresentMonPath;
    public string Arguments { get; private set; } = string.Empty;
    public bool CreateNoWindow { get; init; } = true;
    public bool RunWithAdminRights { get; init; } = true;
    public bool RedirectStandardOutput { get; init; } = true;
    public bool UseShellExecute { get; init; } = false;

    /// <summary>
    /// Whether to redirect output to stdout for streaming.
    /// </summary>
    public bool EnableOutputStream { get; init; } = true;

    /// <summary>
    /// Processes to exclude from capture (e.g., system processes).
    /// </summary>
    public List<string>? ExcludeProcesses { get; init; }

    /// <summary>
    /// Whether PresentMon should report input-to-display latency. Off means the MsPCLatency column
    /// is absent, not that its values are zero.
    /// </summary>
    public bool TrackPcLatency { get; init; } = true;

    /// <summary>
    /// Present event circular buffer size handed to <c>--set_circular_buffer_size</c>. Normalized
    /// on use, because PresentMon refuses to start on anything that is not a power of two.
    /// </summary>
    public int CircularBufferSize { get; init; } = PresentMonCircularBuffer.DefaultSize;

    /// <summary>
    /// Builds command-line arguments based on configuration.
    /// OPTIMIZED: Uses StringBuilder to minimize allocations.
    /// </summary>
    public void BuildArguments()
    {
        if (!EnableOutputStream)
        {
            Arguments = string.Empty;
            return;
        }

        var sb = new StringBuilder(256);

        // The switch set CapFrameX 1.9.x ships with. --restart_as_admin is deliberately absent:
        // the service is always elevated, and a PresentMon that re-executes itself takes the
        // redirected stdout with it - and that stream is the capture.
        sb.Append("--stop_existing_session");                    // Clean state
        sb.Append(" --output_stdout");                           // Stream instead of writing a file
        sb.Append(" --no_track_input");                          // Reduce overhead
        sb.Append(" --qpc_time_ms");                             // Millisecond QPC timestamps
        sb.Append(" --set_circular_buffer_size ");               // Present event buffer
        sb.Append(PresentMonCircularBuffer.Normalize(CircularBufferSize));
        sb.Append(" --track_frame_type");                        // FrameType column: generated frames
        sb.Append(" --track_app_timing");                        // App timing columns

        if (TrackPcLatency)
        {
            sb.Append(" --track_pc_latency");                    // PC latency metrics
            sb.Append(" --write_frame_warp");                    // Reflex Frame Warp, seen in the same markers
        }

        // Exclude system processes
        if (ExcludeProcesses != null && ExcludeProcesses.Count > 0)
        {
            foreach (var process in ExcludeProcesses.Where(p => !p.Contains(' ')))
            {
                sb.Append(" --exclude ");
                sb.Append(process);
                if (!process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(".exe");
                }
            }
        }

        Arguments = sb.ToString();
    }

    /// <summary>
    /// Creates a default configuration with common exclusions.
    /// </summary>
    public static PresentMonServiceConfiguration CreateDefault()
    {
        var config = new PresentMonServiceConfiguration
        {
            ExcludeProcesses = new List<string>
            {
                "explorer",
                "dwm",
                "ShellExperienceHost",
                "ApplicationFrameHost",
                "SystemSettings",
                "TextInputHost"
            }
        };

        config.BuildArguments();
        return config;
    }
}
