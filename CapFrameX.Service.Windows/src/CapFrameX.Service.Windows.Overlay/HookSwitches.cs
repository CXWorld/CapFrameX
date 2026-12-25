#nullable enable

using System;
using System.Reactive.Subjects;
using CapFrameX.Contracts.Configuration;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The two switches 1.9's manager follows. The first is on for as long as the manager lives, since the service has one only
/// while a design is active; the second is the overlay's.
/// </summary>
/// <param name="injects">Whether the hook may go into games at all; without it the first switch is off for good.</param>
internal sealed class HookSwitches(bool injects = true) : IAppConfiguration, IDisposable
{
    private readonly Subject<(string Key, object Value)> _changes = new();

    /// <inheritdoc />
    public IObservable<(string key, object value)> OnValueChanged => _changes;

    /// <inheritdoc />
    public bool EnableHookOverlay => injects;

    /// <inheritdoc />
    public bool IsOverlayActive { get; private set; }

    /// <summary>
    /// Switches the overlay. Said again it is done again: the manager then sets the event the hook reads, which the whole PC
    /// shares.
    /// </summary>
    public void Show(bool visible)
    {
        IsOverlayActive = visible;
        _changes.OnNext((nameof(IsOverlayActive), visible));
    }

    /// <inheritdoc />
    public void Dispose() => _changes.Dispose();
}
