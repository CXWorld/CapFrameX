using System.Threading.Channels;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>A renderer that notes what it is told, and what was published at that moment.</summary>
internal sealed class FakeRenderer(PublishedOverlay published) : IInGameRenderer
{
    public List<(bool Visible, int? DesignTarget, int? MetricsTarget)> Switches { get; } = [];

    public int Target { get; private set; }

    public int Looks { get; private set; }

    public bool Disposed { get; private set; }

    public bool Arriving { get; set; }

    public HookOverlayStatus Status { get; set; } = new(EHookOverlayStatus.Active, runtime: "Vulkan", renderResolution: "2560x1440");

    public void SetTarget(int processId) => Target = processId;

    public void SetVisible(bool visible) => Switches.Add((visible, published.Design?.Target, published.Metrics?.Target));

    public void Refresh() => Looks++;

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

/// <summary>Frames of whatever runtime a test wants, and who reads them.</summary>
internal sealed class FakeFrames : IFrameSource
{
    private readonly Lock _gate = new();
    private readonly List<Subscription> _read = [];

    public FrameSourceInfo Info { get; } = new("Test", "1", FrameMetrics.None);

    public PlatformAvailability Availability => PlatformAvailability.Available;

    /// <summary>The processes whose frames are read now, one entry per reader.</summary>
    public IReadOnlyList<int> Read
    {
        get
        {
            lock (_gate)
            {
                return [.. _read.Select(subscription => subscription.ProcessId)];
            }
        }
    }

    public int Subscriptions { get; private set; }

    public void Present(int processId, string runtime, int frames = 1)
    {
        lock (_gate)
        {
            foreach (var subscription in _read.Where(subscription => subscription.ProcessId == processId))
            {
                for (var i = 0; i < frames; i++)
                {
                    // Another string every time, as a parser makes them.
                    subscription.Channel.Writer.TryWrite(new FrameSample { ProcessId = processId, Runtime = new string(runtime.AsSpan()) });
                }
            }
        }
    }

    /// <summary>The source stops, as PresentMon does when it is ended.</summary>
    public void End()
    {
        lock (_gate)
        {
            _read.ForEach(subscription => subscription.Channel.Writer.TryComplete());
        }
    }

    public ValueTask<IFrameSubscription> SubscribeAsync(int processId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            Subscriptions++;
            var subscription = new Subscription(this, processId);
            _read.Add(subscription);

            return ValueTask.FromResult<IFrameSubscription>(subscription);
        }
    }

    public ValueTask<IAsyncDisposable> WatchAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public ValueTask<IReadOnlyList<PresentingProcess>> GetPresentingProcessesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class Subscription(FakeFrames source, int processId) : IFrameSubscription
    {
        public Channel<FrameSample> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<FrameSample>();

        public int ProcessId => processId;

        public IAsyncEnumerable<FrameSample> Frames => Channel.Reader.ReadAllAsync();

        public ValueTask DisposeAsync()
        {
            lock (source._gate)
            {
                source._read.Remove(this);
            }

            return ValueTask.CompletedTask;
        }
    }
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
