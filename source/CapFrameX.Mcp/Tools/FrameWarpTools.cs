using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Mcp.Attributes;
using CapFrameX.PresentMonInterface;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace CapFrameX.Mcp.Tools
{
    /// <summary>
    /// The live NVIDIA Reflex Frame Warp status. cfx_get_overlay_entries only knows it while the
    /// "Frame Warp" entry is shown and the overlay is on; this tool requests the target's rows itself.
    /// </summary>
    [McpServerToolType]
    public class FrameWarpTools
    {
        // Longer than the one-second window of the metric, so that a "not detected" covers all of it.
        private static readonly TimeSpan SampleTime = TimeSpan.FromSeconds(1.5);
        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

        private readonly IOnlineMetricService _onlineMetricService;
        private readonly ICaptureService _captureService;
        private readonly IAppConfiguration _appConfiguration;

        public FrameWarpTools(IOnlineMetricService onlineMetricService, ICaptureService captureService,
            IAppConfiguration appConfiguration)
        {
            _onlineMetricService = onlineMetricService;
            _captureService = captureService;
            _appConfiguration = appConfiguration;
        }

        [McpServerTool(Name = "cfx_get_frame_warp_status", ReadOnly = true,
            Description = "Reports whether the game CapFrameX currently targets uses NVIDIA Reflex Frame Warp, from the live PresentMon stream. " +
                "Works while the overlay is off or its 'Frame Warp' entry is hidden, and without a capture; takes up to 1.5 seconds. " +
                "Verdicts: 'detected' (warp markers seen), 'not-detected' (latency markers without warp markers, which does not prove " +
                "that the game's setting is off), 'no-markers' (the game's frames carry no latency markers), 'no-target' (no game presents), " +
                "'tracking-off' (PC latency tracking is off, so PresentMon does not report it). " +
                "For a saved capture read frameWarpStatus from cfx_get_record.")]
        public Task<FrameWarpStatusResult> GetFrameWarpStatus() => GetFrameWarpStatus(SampleTime);

        internal async Task<FrameWarpStatusResult> GetFrameWarpStatus(TimeSpan sampleTime)
        {
            var result = new FrameWarpStatusResult
            {
                PcLatencyTracking = _appConfiguration.UsePcLatency && _captureService.FrameWarpDetected_Index >= 0,
            };
            if (!result.PcLatencyTracking)
            {
                result.Verdict = "tracking-off";
                result.Reasoning = _appConfiguration.UsePcLatency
                    ? "PresentMon was started without PC latency tracking. Restart CapFrameX to apply the option."
                    : "PresentMon reports Frame Warp only with PC latency tracking. Enable 'Use PC Latency' in the options and restart CapFrameX.";
                return result;
            }

            // The target's rows are only evaluated while something asks for them.
            using (_onlineMetricService.AcquireTelemetry())
            {
                var elapsed = Stopwatch.StartNew();
                do
                {
                    await Task.Delay(PollInterval).ConfigureAwait(false);
                    result.Detected = _onlineMetricService.GetOnlineFrameWarpDetected();
                }
                while (result.Detected != true && elapsed.Elapsed < sampleTime);
                result.ProcessName = _onlineMetricService.GetFrameTelemetrySnapshot()?.ProcessName;
            }

            if (result.Detected == true)
            {
                result.Verdict = "detected";
                result.Reasoning = "PresentMon sees Reflex Frame Warp markers in the game's frames.";
            }
            else if (result.Detected == false)
            {
                result.Verdict = "not-detected";
                result.Reasoning = "The game's frames carry latency markers but no warp markers. That does not prove that the game's setting is off.";
            }
            else if (result.ProcessName != null)
            {
                result.Verdict = "no-markers";
                result.Reasoning = "PresentMon matched none of the game's frames to latency (PCL) markers, so nothing is known about Frame Warp. " +
                    "Games without NVIDIA Reflex send none.";
            }
            else
            {
                result.Verdict = "no-target";
                result.Reasoning = "CapFrameX has no target that presents frames. Start the game, or select its process if several are listed.";
            }

            return result;
        }
    }
}
