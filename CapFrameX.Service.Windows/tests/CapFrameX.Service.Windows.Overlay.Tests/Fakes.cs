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

    public bool NeverDraws { get; set; }

    public HookOverlayStatus Status { get; set; } = new(EHookOverlayStatus.Active, runtime: "Vulkan", renderResolution: "2560x1440");

    public void SetTarget(int processId) => Target = processId;

    public void SetVisible(bool visible) => Switches.Add((visible, published.Design?.Target, published.Metrics?.Target));

    public void Refresh() => Looks++;

    public void OnFrame(in FrameSample frame) => Frames.Add(frame);

    public void Dispose() => Disposed = true;
}

/// <summary>A window that notes what it is told.</summary>
internal sealed class FakeWindow : IOsdWindow
{
    public List<string> Told { get; } = [];

    public List<(double Time, double Frame, double Displayed)> Frames { get; } = [];

    public bool IsRunning { get; set; }

    /// <summary>Whether it takes what it is given.</summary>
    public bool Takes { get; set; } = true;

    public bool Verbose { get; set; }

    public bool Disposed { get; private set; }

    /// <summary>What it was told since the last time.</summary>
    public string[] News()
    {
        var news = Told.ToArray();
        Told.Clear();

        return news;
    }

    public void Start() => Told.Add("start");

    public bool Apply(string? scene, string values)
    {
        Told.Add(scene is null ? $"values {values}" : $"scene {scene.Length} {values}");

        return Takes;
    }

    public void Place(int display, int anchor, int marginX, int marginY) => Told.Add($"place {display} {anchor} {marginX} {marginY}");

    public void Size(double zoom, bool withResolution) => Told.Add(FormattableString.Invariant($"size {zoom} {withResolution}"));

    public void Show() => Told.Add("show");

    public void Hide(CapFrameX.OSD.Integration.HookFreeHideMethod method) => Told.Add($"hide {method}");

    public void Add(double timeMs, double frameMs, double displayedMs) => Frames.Add((Math.Round(timeMs, 6), frameMs, displayedMs));

    public void Dispose()
    {
        Told.Add("gone");
        Disposed = true;
    }
}

/// <summary>Displays as a test wants them: game 4711 on the second of two.</summary>
internal sealed class FakeDisplays
{
    public string? OfGame { get; set; } = @"\.\DISPLAY2";

    public uint Planes { get; set; } = 3;

    public int? OverlayTestMode { get; set; }

    public int PlanesAsked { get; private set; }

    public bool Verbose { get; set; }

    /// <summary>What is connected.</summary>
    public HashSet<string> Connected { get; } = [@"\\.\DISPLAY1", @"\\.\DISPLAY2"];

    public HookFreeRenderer.Displays Displays => new(
        _ => OfGame,
        Connected.Contains,
        name => name?[^1] == '2' ? 1 : 0,
        name =>
        {
            PlanesAsked++;

            return new CapFrameX.Overlay.MpoSupportInfo(name, capsKnown: Planes > 0, Planes, Planes, 0, OverlayTestMode);
        },
        () => Verbose);
}

internal sealed class FakePolicy : IOverlayTargetPolicy
{
    public Dictionary<int, TargetVerdict> Verdicts { get; } = [];

    public List<int> Forgotten { get; } = [];

    public event Action? Changed;

    /// <summary>How often it was asked.</summary>
    public int Asked { get; private set; }

    public TargetVerdict Check(int processId)
    {
        Asked++;

        return Verdicts.GetValueOrDefault(processId, new TargetVerdict(true));
    }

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
    private readonly string _mode;
    private readonly Timer _timer;
    private double _next = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private int _count;

    public PresentedFrames(Func<int> process, string runtime, string mode, params Action<FrameSample>[] listeners)
    {
        (_process, _runtime, _mode, _listeners) = (process, runtime, mode, listeners);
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
                    ProcessId = _process(), Runtime = _runtime, TimeInSeconds = _next, MsBetweenPresents = FrameMs, MsBetweenDisplayChange = late, PresentMode = _mode,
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
