#nullable enable

using System.ComponentModel;
using System.Diagnostics;
using CapFrameX.Mcp.Attributes;
using CapFrameX.Mcp.Tools;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;

namespace CapFrameX.Service.Mcp.Tools;

/// <summary>Captures of the running game.</summary>
/// <param name="capture">Captures.</param>
/// <param name="processes">The programs that draw, and which of them is captured.</param>
[McpServerToolType]
internal sealed class CaptureTools(CaptureOrchestrator capture, CaptureProcessList processes)
{
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(30);

    [McpServerTool(Name = "cfx_list_processes", ReadOnly = true,
        Description = "Lists the programs that draw frames now: process name, PID, game name, frame rate, and whether the user ignores the program. "
            + "Use this to pick a target for cfx_start_capture. 'isTarget' marks the one CapFrameX would capture by itself.")]
    public async Task<string> ListProcesses(
        [Description("If true (default), leave out ignored programs. Set false to see every candidate.")] bool excludeBlacklisted = true)
    {
        await SeeAsync();

        var all = processes.Current.Processes.Where(process => !excludeBlacklisted || !process.Ignored).ToArray();

        return Answer.Of(new
        {
            count = all.Length,
            processes = all.Select(process => new
            {
                processName = process.Name,
                pid = process.ProcessId,
                displayName = process.GameName,
                graphicsApi = process.GraphicsApi,
                framesPerSecond = Math.Round(process.FramesPerSecond, 1),
                isBlacklisted = process.Ignored,
                isTarget = process.IsTarget,
            }),
        });
    }

    [McpServerTool(Name = "cfx_start_capture",
        Description = "Starts a capture of the given program. It writes a record when it ends. "
            + "If captureSeconds is 0 (default), the capture runs until cfx_stop_capture is called. "
            + "With delaySeconds the answer comes at once with countdownRunning = true and started = false, and the capture starts after the countdown; "
            + "cfx_stop_capture cancels it, cfx_get_capture_status tells whether the capture runs. "
            + "Fails if a capture is already running or still being saved, or if the program draws nothing (call cfx_list_processes first).")]
    public async Task<StartCaptureResult> StartCapture(
        [Description("Process name as returned by cfx_list_processes")] string processName,
        [Description("Capture duration in seconds. 0 (default) = open-ended; stop with cfx_stop_capture.")] double captureSeconds = 0,
        [Description("Optional comment annotated on the resulting record.")] string? comment = null,
        [Description("Optional capture-start delay in seconds (countdown before capture starts).")] double delaySeconds = 0)
    {
        if (captureSeconds is < 0 or > 86_400 || delaySeconds is < 0 or > 3_600)
        {
            throw new ArgumentException("captureSeconds has to be between 0 and 86400, and delaySeconds between 0 and 3600.");
        }

        await SeeAsync();

        var wanted = ProcessCatalog.Normalize(processName ?? string.Empty);
        var process = processes.Current.Processes.FirstOrDefault(candidate => string.Equals(ProcessCatalog.Normalize(candidate.Name), wanted, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"'{processName}' draws no frames now. cfx_list_processes lists what does.");

        if (!process.IsTarget && !await processes.PinAsync(process.ProcessId))
        {
            throw new InvalidOperationException($"'{processName}' cannot be captured.");
        }

        var started = await capture.StartAsync(new CaptureOnce(captureSeconds, delaySeconds, comment));

        return !started.Accepted ? throw new InvalidOperationException(started.Problem) : new StartCaptureResult
        {
            ProcessName = process.Name,
            Pid = process.ProcessId,
            CaptureSeconds = captureSeconds,
            DelaySeconds = delaySeconds,
            Comment = comment,
            Started = started.Status.State == CaptureStates.Capturing,
            CountdownRunning = started.Status.State == CaptureStates.Delay,
        };
    }

    [McpServerTool(Name = "cfx_stop_capture",
        Description = "Stops the running capture, or cancels one that waits for its start. Returns at once; the record is written afterwards. "
            + "Use cfx_wait_for_capture_completion to wait until it is stored.")]
    public async Task<StopCaptureResult> StopCapture()
    {
        var state = capture.Status.State;
        var stopped = await capture.StopAsync();

        return stopped.Accepted
            ? new StopCaptureResult { WasCapturing = state == CaptureStates.Capturing, CancelledDelayCountdown = state == CaptureStates.Delay }
            : throw new InvalidOperationException(stopped.Problem ?? "No capture is running.");
    }

    [McpServerTool(Name = "cfx_get_capture_status", ReadOnly = true,
        Description = "Returns what the capture does now: idle, armed (a game is there to capture), delay (a countdown runs), capturing or processing (the record is being stored), "
            + "with the target, the elapsed time and the id of the last record. Use this to answer 'is CapFrameX recording right now?'.")]
    public string GetCaptureStatus() => Answer.Of(new { status = capture.Status, lastRecordId = capture.LastRecord });

    [McpServerTool(Name = "cfx_wait_for_capture_completion", ReadOnly = true,
        Description = "Waits until the running capture is stored, or until the timeout elapses, and answers with the id of its record. "
            + "Use after cfx_start_capture(captureSeconds=N) before analyzing the record. A cancelled countdown and a capture without frames end without a record.")]
    public async Task<string> WaitForCaptureCompletion([Description("Timeout in seconds. Default 120.")] int timeoutSec = 120)
    {
        var longest = TimeSpan.FromSeconds(Math.Clamp(timeoutSec <= 0 ? 120 : timeoutSec, 1, (int)LongestWait.TotalSeconds));
        var before = capture.LastRecord;
        var begun = Stopwatch.GetTimestamp();

        while (capture.Status.State is CaptureStates.Delay or CaptureStates.Capturing or CaptureStates.Processing)
        {
            if (Stopwatch.GetElapsedTime(begun) > longest)
            {
                return Done(timedOut: true);
            }

            await Task.Delay(Look);
        }

        return Done(timedOut: false);

        string Done(bool timedOut) => Answer.Of(new
        {
            timedOut,
            finalState = capture.Status.State,
            waitedSec = Math.Round(Stopwatch.GetElapsedTime(begun).TotalSeconds, 1),
            recordId = timedOut || capture.LastRecord == before ? null : capture.LastRecord,
            message = capture.Status.Message,
        });
    }

    [McpServerTool(Name = "cfx_get_capture_timeline", ReadOnly = true,
        Description = "Returns what the capture did since the service runs, in order: targets found, captures started, stopped and stored, and what went wrong. "
            + "Useful when a capture did not behave as expected.")]
    public string GetCaptureTimeline([Description("Look back N minutes (default 30).")] int sinceMinutes = 30)
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-Math.Max(1, sinceMinutes));
        var events = capture.Log.Where(entry => entry.At >= since).OrderBy(entry => entry.At).ToArray();

        return Answer.Of(new { count = events.Length, events });
    }

    /// <summary>Has the list of programs filled. It is only kept while somebody looks at it.</summary>
    private async Task SeeAsync()
    {
        processes.Touch();
        await processes.RefreshAsync();

        // A program is known by its frames, which take a moment to arrive.
        for (var tries = 0; processes.Current.Processes.Count == 0 && tries < 15; tries++)
        {
            await Task.Delay(Look);
            await processes.RefreshAsync();
        }
    }
}
