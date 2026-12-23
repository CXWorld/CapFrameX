#nullable enable

using System;
using CapFrameX.OSD.Integration;
using CapFrameX.OSD.Interop;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>The window of the hook-free overlay as <see cref="HookFreeRenderer"/> needs it: <see cref="OsdHost"/>, or a test's.</summary>
internal interface IOsdWindow : IDisposable
{
    /// <summary>Whether it is there and takes a scene. It comes up on a thread of its own, a moment after its start.</summary>
    bool IsRunning { get; }

    /// <summary>Whether the core and the drawing thread tell what they do.</summary>
    bool Verbose { set; }

    /// <summary>Makes the window, hidden.</summary>
    void Start();

    /// <summary>Hands over a scene with its values, or the values alone; <c>false</c> where it is not taken.</summary>
    bool Apply(string? scene, string values);

    /// <summary>Puts it to a corner of a display, by the number of the display in Windows' list.</summary>
    void Place(int display, int anchor, int marginX, int marginY);

    /// <summary>Sizes it: a factor, and whether the height of the display counts as well.</summary>
    void Size(double zoom, bool withResolution);

    void Show();

    void Hide(HookFreeHideMethod method);

    /// <summary>Takes a frame for the charts; 0 for a time that is not drawn or not known.</summary>
    void Add(double timeMs, double frameMs, double displayedMs);
}

/// <inheritdoc cref="IOsdWindow" />
internal sealed class OsdWindow : IOsdWindow
{
    /// <summary>1.9's defaults, for which the service has no settings.</summary>
    private const int ReplayBufferMs = OverlayChannels.ReplayBufferMs;
    private const int RefreshRateHz = 10;

    private readonly OsdHost _host = new();

    /// <param name="said">Receives what the drawing thread tells while it is asked to.</param>
    public OsdWindow(Action<string> said)
    {
        _host.Diagnostic += said;
        _host.SetReplayBuffer(ReplayBufferMs);
        _host.SetHookFreeRefreshRate(RefreshRateHz);
        _host.SetValueSmoothing(true);
    }

    public bool IsRunning => _host.IsRunning;

    public bool Verbose
    {
        set => _host.VerboseDiagnostics = value;
    }

    public void Start()
    {
        // Kept until the window is there: nothing is to be seen before it has a scene.
        _host.SetHidden(true);
        _host.Start();
    }

    public bool Apply(string? scene, string values) => _host.ApplyDesignJson(scene, values);

    public void Place(int display, int anchor, int marginX, int marginY) => _host.SetPosition((OsdAnchor)anchor, display, marginX, marginY);

    public void Size(double zoom, bool withResolution)
    {
        _host.SetReferenceHeight(withResolution ? OsdHost.DesignReferenceHeight : 0);
        _host.SetZoom(zoom);
    }

    public void Show() => _host.SetHidden(false);

    public void Hide(HookFreeHideMethod method)
    {
        HookFreeHideMethods.Apply(method);
        _host.SetHidden(true);
    }

    public void Add(double timeMs, double frameMs, double displayedMs) => _host.PushSample(timeMs, frameMs, displayedMs);

    public void Dispose() => _host.Dispose();
}
