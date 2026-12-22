using System.Text.Json.Nodes;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>An overlay that keeps what it was told.</summary>
internal sealed class FakeOverlayBackend : IOverlayBackend
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private JsonObject _values = [];
    private PlatformAvailability _availability = PlatformAvailability.Available;
    private int _availabilityAsked;
    private int _frames;

    public event Action? StateChanged;

    public PlatformAvailability Availability
    {
        get
        {
            Interlocked.Increment(ref _availabilityAsked);

            return Volatile.Read(ref _availability);
        }

        set => Volatile.Write(ref _availability, value);
    }

    public int AvailabilityAsked => Volatile.Read(ref _availabilityAsked);

    public OverlayBackendState State { get; private set; } = OverlayBackendState.Off;

    /// <summary>Makes the next scenes fail with this reason.</summary>
    public string? Refusal { get; set; }

    public string? Template { get; private set; }

    public int? Target { get; private set; }

    /// <summary>Every target it was given, in order.</summary>
    public List<int?> Targets { get; } = [];

    public bool Visible { get; private set; }

    public OverlayOptions? Options { get; private set; }

    public int ValuesPublished { get; private set; }

    /// <summary>All values it got, in order.</summary>
    public List<JsonObject> AllValues { get; } = [];

    /// <summary>The values published last.</summary>
    public JsonObject Values
    {
        get
        {
            lock (_gate)
            {
                return _values;
            }
        }
    }

    /// <summary>What it reads in the game; a key without a value is one it knows no reading of now.</summary>
    public Dictionary<string, string?> Game { get; } = [];

    public IReadOnlyCollection<string> GameReadings => Game.Keys;

    public string? ReadGame(string key) => Target is null ? null : Game[key];

    /// <summary>What it was told, in order: <c>options</c>, <c>scene</c>, <c>values</c>, <c>target</c>, <c>visible</c>.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The overlay reports what became of it.</summary>
    public void Report(OverlayBackendState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public ValueTask ApplyAsync(string? templateJson, CancellationToken cancellationToken = default) =>
        Refusal is { } refusal && templateJson is not null
            ? throw new OverlaySceneException(refusal)
            : Note("scene", () => Template = templateJson);

    public ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default) =>
        Note("target", () => Targets.Add(Target = processId));

    public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) =>
        Note("visible", () => Visible = visible);

    public ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default) =>
        Note("options", () => Options = options);

    public ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default) => Note("values", () =>
    {
        _values = JsonNode.Parse(valuesJson)!.AsObject();
        AllValues.Add(_values);
        ValuesPublished++;
    });

    /// <summary>How many frames it heard of.</summary>
    public int Frames => Volatile.Read(ref _frames);

    public void OnFrame(FrameSample frame) => Interlocked.Increment(ref _frames);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private ValueTask Note(string call, Action change)
    {
        lock (_gate)
        {
            _calls.Add(call);
            change();
        }

        return ValueTask.CompletedTask;
    }
}
