using System;

namespace CapFrameX.Contracts.Configuration;

/// <summary>
/// What the linked files read of 1.9's settings: three members of 214. The service gives them (<c>HookSwitches</c>); nothing
/// here is stored. Public, because 1.9's public types name it.
/// </summary>
public interface IAppConfiguration
{
    /// <summary>Raised with the name of a setting and its new value.</summary>
    IObservable<(string key, object value)> OnValueChanged { get; }

    /// <summary>Whether the overlay in the game is the renderer that was chosen.</summary>
    bool EnableHookOverlay { get; }

    /// <summary>Whether the overlay is switched on.</summary>
    bool IsOverlayActive { get; }
}
