using CapFrameX.Contracts.Overlay;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>A renderer that notes what it is told, and what was published at that moment.</summary>
internal sealed class FakeRenderer(PublishedOverlay published) : IInGameRenderer
{
    public List<(bool Visible, int? DesignTarget, int? MetricsTarget)> Switches { get; } = [];

    public int Target { get; private set; }

    public int Looks { get; private set; }

    public bool Disposed { get; private set; }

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
