using System.Threading.Channels;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>
/// A frame source that presents what a test tells it to, on the test's clock.
/// </summary>
internal sealed class FakeFrameSource(FakeTimeProvider time, FrameMetrics metrics = FrameMetrics.GpuBusy | FrameMetrics.PresentMode | FrameMetrics.FrameType)
    : IFrameSource
{
    private readonly Lock _gate = new();
    private readonly List<FakeSubscription> _subscriptions = [];

    public FrameSourceInfo Info { get; } = new("FakeMon", "1.0", metrics);

    public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

    /// <summary>What the source reports as presenting.</summary>
    public List<PresentingProcess> Processes { get; } = [];

    /// <summary>Watches started and not yet disposed.</summary>
    public int ActiveWatches;

    /// <summary>Watches ever started.</summary>
    public int WatchesStarted;

    public ValueTask<IAsyncDisposable> WatchAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref ActiveWatches);
        Interlocked.Increment(ref WatchesStarted);

        return ValueTask.FromResult<IAsyncDisposable>(new Disposer(() => Interlocked.Decrement(ref ActiveWatches)));
    }

    public ValueTask<IReadOnlyList<PresentingProcess>> GetPresentingProcessesAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return ValueTask.FromResult<IReadOnlyList<PresentingProcess>>([.. Processes]);
        }
    }

    public ValueTask<IFrameSubscription> SubscribeAsync(int processId, CancellationToken cancellationToken = default)
    {
        var subscription = new FakeSubscription(processId);

        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        return ValueTask.FromResult<IFrameSubscription>(subscription);
    }

    /// <summary>The source is gone, as when PresentMon was ended: it says why, lists nothing and ends every stream.</summary>
    public void Lose(string reason)
    {
        Availability = PlatformAvailability.Unavailable(reason);

        lock (_gate)
        {
            Processes.Clear();
            _subscriptions.ForEach(subscription => subscription.End());
        }
    }

    /// <summary>A process exits: it is no longer listed, and its stream ends.</summary>
    public void Exit(int processId)
    {
        lock (_gate)
        {
            Processes.RemoveAll(process => process.ProcessId == processId);
            _subscriptions.Where(subscription => subscription.ProcessId == processId).ToList().ForEach(subscription => subscription.End());
        }
    }

    /// <summary>The live subscriptions of a process.</summary>
    public IReadOnlyList<FakeSubscription> SubscriptionsOf(int processId)
    {
        lock (_gate)
        {
            return [.. _subscriptions.Where(s => s.ProcessId == processId && !s.Disposed && !s.Ended)];
        }
    }

    /// <summary>The clock's now, in the frames' seconds.</summary>
    public double Now => time.GetTimestamp() / (double)time.TimestampFrequency;

    /// <summary>
    /// Presents frames of a process at a steady interval until the clock has moved on by
    /// <paramref name="duration"/>, advancing it frame by frame.
    /// </summary>
    public void Present(int processId, double frameMs, TimeSpan duration, ulong swapChain = 1, string frameType = "Application")
    {
        var frames = (int)Math.Round(duration.TotalMilliseconds / frameMs);

        for (var i = 0; i < frames; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(frameMs));
            Emit(processId, new FrameSample
            {
                ProcessId = processId,
                TimeInSeconds = Now,
                MsBetweenPresents = frameMs,
                MsGpuBusy = frameMs * 0.8,
                PresentMode = "Hardware: Independent Flip",
                FrameType = frameType,
                SwapChainId = swapChain,
            });
        }
    }

    /// <summary>Hands one frame to the subscriptions of its process.</summary>
    public void Emit(int processId, FrameSample frame)
    {
        foreach (var subscription in SubscriptionsOf(processId))
        {
            subscription.Write(frame);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    internal sealed class FakeSubscription(int processId) : IFrameSubscription
    {
        private readonly Channel<FrameSample> _channel = Channel.CreateUnbounded<FrameSample>(new UnboundedChannelOptions { SingleReader = true });

        public int ProcessId { get; } = processId;

        public bool Disposed { get; private set; }

        public bool Ended { get; private set; }

        public void End()
        {
            Ended = true;
            _channel.Writer.TryComplete();
        }

        public IAsyncEnumerable<FrameSample> Frames => _channel.Reader.ReadAllAsync();

        public void Write(FrameSample frame) => _channel.Writer.TryWrite(frame);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            _channel.Writer.TryComplete();

            return ValueTask.CompletedTask;
        }
    }

    private sealed class Disposer(Action action) : IAsyncDisposable
    {
        private Action? _action = action;

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>The capture settings in memory, validated as the store validates them.</summary>
internal sealed class FakeCaptureSettings : ICaptureSettings
{
    private PersistedCaptureSettings _settings = new();

    public CaptureSettingsDto Current => CaptureSettingsValidator.Describe(_settings);

    public event Action<CaptureSettingsDto>? Changed;

    /// <summary>What a settings file has, which nobody checks.</summary>
    public void Load(PersistedCaptureSettings settings)
    {
        _settings = settings;
        Changed?.Invoke(Current);
    }

    public Task<(IReadOnlyList<string> Errors, CaptureSettingsDto Settings)> ApplyAsync(
        CaptureSettingsPatch patch,
        CancellationToken cancellationToken = default)
    {
        var copy = _settings.Copy();
        var errors = new List<string>();
        CaptureSettingsValidator.Apply(patch, copy, errors);

        if (errors.Count == 0)
        {
            _settings = copy;
            Changed?.Invoke(Current);
        }

        return Task.FromResult<(IReadOnlyList<string>, CaptureSettingsDto)>((errors, Current));
    }

    public void Set(CaptureSettingsPatch patch)
    {
        var (errors, _) = ApplyAsync(patch).GetAwaiter().GetResult();
        Assert.Empty(errors);
    }
}

/// <summary>Keeps what was published.</summary>
internal sealed class RecordingEvents : IBridgeEventPublisher
{
    private readonly Lock _gate = new();
    private readonly List<(string Type, object Payload)> _events = [];

    public void Publish(string type, object payload, int version = 1)
    {
        lock (_gate)
        {
            _events.Add((type, payload));
        }
    }

    public IReadOnlyList<(string Type, object Payload)> Events
    {
        get
        {
            lock (_gate)
            {
                return [.. _events];
            }
        }
    }
}

/// <summary>Keeps what it was asked to write.</summary>
internal sealed class RecordingWriter : ICaptureRecordWriter
{
    private readonly Lock _gate = new();
    private readonly List<CaptureRecordRequest> _requests = [];

    /// <summary>Why the database takes nothing; then every capture is a file.</summary>
    public string? Problem { get; set; }

    public Task<StoredCapture?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _requests.Add(request);

            return Task.FromResult<StoredCapture?>(Problem is null
                ? new StoredCapture(Guid.NewGuid())
                : new StoredCapture(null, $"C:/Captures/record-{_requests.Count}.json", Problem));
        }
    }

    public IReadOnlyList<CaptureRecordRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }
}

internal static class Eventually
{
    /// <summary>Waits, in real time, until the condition holds; the capture reads frames on another thread.</summary>
    public static async Task True(Func<bool> condition, string because = "the condition never held")
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail(because);
            }

            await Task.Delay(5);
        }
    }
}

internal static class Activities
{
    public static ProcessActivity Of(
        double presentsPerSecond = 60,
        double? gpuBusy = 0.5,
        int idleSeconds = 0,
        string? presentMode = "Composed: Flip",
        bool generated = false) =>
        new(idleSeconds, presentsPerSecond, gpuBusy, presentMode, presentMode, generated, []);
}

internal static class RecordFiles
{
    /// <summary>A capture as the file of 1.x: what an export gives out, and what is written where the database takes nothing.</summary>
    public static Task<string> SaveAsync(this LegacyCaptureRecordWriter writer, CaptureRecordRequest request) =>
        writer.WriteAsync(request.ProcessName, LegacyCaptureRecordWriter.Text(writer.Build(request)));
}

/// <summary>Has every capture written as a file, which a test can read.</summary>
internal sealed class FilesOnly(LegacyCaptureRecordWriter files) : ICaptureRecordWriter
{
    public async Task<StoredCapture?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default) =>
        new(null, await files.SaveAsync(request));
}
