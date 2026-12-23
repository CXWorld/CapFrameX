using CapFrameX.Service.Capture.Contracts;
using CapFrameX.Service.Capture.FrameSource;
using System.Text;

namespace CapFrameX.Service.Capture;

/// <summary>
/// Configuration for PresentMon capture service.
/// </summary>
public sealed class PresentMonServiceConfiguration : IServiceStartInfo
{
    /// <summary>
    /// The trace session of a service that was given no name. Not PresentMon's own default, "PresentMon": CapFrameX 1.x and
    /// others run under that name, and whoever starts there ends the one before.
    /// </summary>
    public const string DefaultSessionName = "CapFrameXService";

    private static readonly string PresentMonPath = Path.Combine("PresentMon", PresentMonLauncher.ExecutableName);

    public string FileName => PresentMonPath;
    public string Arguments { get; private set; } = string.Empty;

    /// <inheritdoc />
    public string SessionName { get; init; } = DefaultSessionName;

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
        sb.Append(SessionSwitch(SessionName));                   // Ours alone, see DefaultSessionName
        sb.Append(" --stop_existing_session");                   // What a crash of ours left behind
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

    /// <summary>The switches that end a session by its name, whoever runs it.</summary>
    /// <param name="sessionName">The session.</param>
    public static string TerminateArguments(string sessionName) => SessionSwitch(sessionName) + " --terminate_existing_session";

    private static string SessionSwitch(string sessionName)
    {
        if (string.IsNullOrEmpty(sessionName) || !sessionName.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new ArgumentException("A session name has letters, digits, '-' and '_' only.", nameof(sessionName));
        }

        return "--session_name " + sessionName;
    }

    /// <summary>
    /// Creates a default configuration with common exclusions.
    /// </summary>
    /// <param name="sessionName">The trace session to run in.</param>
    public static PresentMonServiceConfiguration CreateDefault(string sessionName = DefaultSessionName)
    {
        var config = new PresentMonServiceConfiguration
        {
            SessionName = sessionName,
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
