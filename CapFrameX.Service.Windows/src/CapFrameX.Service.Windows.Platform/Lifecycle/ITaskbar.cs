using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>The notification area and the menu, which a test must not show anybody.</summary>
internal interface ITaskbar
{
    /// <summary>Adds the icon, in the size the main display asks for now.</summary>
    /// <returns>Whether it is there.</returns>
    bool Add(nint window, uint callback, string tip);

    /// <summary>Changes the tip.</summary>
    void Tell(nint window, string tip);

    /// <summary>Takes the icon away; without one nothing happens.</summary>
    void Delete(nint window);

    /// <summary>
    /// Takes the click for the service, so that what it has started may come to the front. Windows lets nobody do that but whom the last click was
    /// for, or whom that one lets.
    /// </summary>
    /// <returns>Whether Windows takes the service's word for others.</returns>
    bool TakeClick(nint window);

    /// <summary>Opens the menu and waits for the user.</summary>
    /// <returns>The place of the chosen line in <paramref name="items"/>, or -1.</returns>
    int Open(nint window, IReadOnlyList<TrayMenuItem> items, int x, int y);
}
