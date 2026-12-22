using System.Diagnostics;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>A renderer that notes what it is told, and what was published at that moment.</summary>
internal sealed class FakeRenderer(PublishedOverlay published) : IInGameRenderer
{
    public List<(bool Visible, int? DesignTarget, int? MetricsTarget)> Switches { get; } = [];

    public int Target { get; private set; }

    public int Looks { get; private set; }

    public bool Disposed { get; private set; }

    public List<FrameSample> Frames { get; } = [];

    public HookOverlayStatus Status { get; set; } = new(EHookOverlayStatus.Active, runtime: "Vulkan", renderResolution: "2560x1440");

    public void SetTarget(int processId) => Target = processId;

    public void SetVisible(bool visible) => Switches.Add((visible, published.Design?.Target, published.Metrics?.Target));

    public void Refresh() => Looks++;

    public void OnFrame(in FrameSample frame) => Frames.Add(frame);

    public void Dispose() => Disposed = true;
}

internal sealed class FakePolicy : IOverlayTargetPolicy
{
    public Dictionary<int, TargetVerdict> Verdicts { get; } = [];

    public List<int> Forgotten { get; } = [];

    public event Action? Changed;

    public TargetVerdict Check(int processId) => Verdicts.GetValueOrDefault(processId, new TargetVerdict(true));

    public void Forget(int processId) => Forgotten.Add(processId);

    public void Judge(int processId, TargetVerdict verdict)
    {
        Verdicts[processId] = verdict;
        Changed?.Invoke();
    }

    public void Dispose() { }
}

/// <summary>
/// Frames as PresentMon delivers them, which needs administrator rights for the real ones: a hundred milliseconds' worth at a
/// time, some of them behind the moment. Every eighth reaches the display late and the next one early, which nobody but
/// PresentMon knows.
/// </summary>
internal sealed class PresentedFrames : IAsyncDisposable
{
    private const double FrameMs = 1000.0 / 60;

    private readonly Action<FrameSample>[] _listeners;
    private readonly Func<int> _process;
    private readonly string _runtime;
    private readonly Timer _timer;
    private double _next = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private int _count;

    public PresentedFrames(Func<int> process, string runtime, params Action<FrameSample>[] listeners)
    {
        (_process, _runtime, _listeners) = (process, runtime, listeners);
        _timer = new Timer(_ => Deliver(), null, 0, 100);
    }

    public ValueTask DisposeAsync() => _timer.DisposeAsync();

    private void Deliver()
    {
        lock (_timer)
        {
            var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

            for (; _next < now - 0.1; _next += FrameMs / 1000)
            {
                var late = (_count++ % 8) switch { 6 => 2 * FrameMs, 7 => FrameMs / 4, _ => FrameMs };
                var frame = new FrameSample
                {
                    ProcessId = _process(), Runtime = _runtime, TimeInSeconds = _next, MsBetweenPresents = FrameMs, MsBetweenDisplayChange = late,
                };

                foreach (var listener in _listeners)
                {
                    listener(frame);
                }
            }
        }
    }
}

/// <summary>
/// A design with a chart of display times, which none of the shipped ones has: the frame times in green, the times on the
/// display in magenta. The game sees the first by itself; the second is in the picture only if PresentMon's frames get there.
/// </summary>
internal static class DisplayTimeDesign
{
    public const string Json = """
        { "version": 1, "name": "Display times", "root": { "type": "panel", "layout": "canvas", "background": false, "padding": 0, "width": 900, "height": 300, "children": [
            { "type": "chart", "title": "DISPLAY TIMES", "series": "frametimes", "x": 0, "y": 0, "width": 900, "height": 300, "unit": "ms", "color": "#00FF00FF",
              "currentValue": false, "gridLines": false, "backgroundColor": "#101010FF", "lineWidth": 3,
              "lines": [ { "kind": "value", "series": "frametimes", "color": "#00FF00FF" }, { "kind": "value", "series": "displaytimes", "color": "#FF00FFFF" } ] } ] } }
        """;

    /// <summary>How much of the width of a window of 1280 has the display times in it: the chart takes 900 at most.</summary>
    public static double Drawn(WindowPicture picture) => picture.Across(255, 0, 255);
}

/// <summary>Waits for what another thread does.</summary>
internal static class Eventually
{
    public static async Task True(Func<bool> condition, string otherwise, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);

        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, otherwise);
            await Task.Delay(10);
        }
    }
}
