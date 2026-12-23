namespace CapFrameX.Service.Core.Platform;

/// <summary>One line of the tray icon's menu.</summary>
/// <param name="Id">What <see cref="TrayMenu.Choose"/> is told; empty for a line that divides.</param>
/// <param name="Text">What the user reads.</param>
/// <param name="Enabled">Whether it can be chosen.</param>
/// <param name="Checked">Whether it carries a check mark.</param>
/// <param name="IsDefault">Whether it is what a click on the icon itself does.</param>
public sealed record TrayMenuItem(string Id, string Text, bool Enabled = true, bool Checked = false, bool IsDefault = false)
{
    /// <summary>A line between two groups.</summary>
    public static TrayMenuItem Divider { get; } = new(string.Empty, string.Empty, Enabled: false);

    /// <summary>Whether it only divides.</summary>
    public bool IsDivider => Id.Length == 0;
}

/// <summary>
/// The tray icon's menu as the shared core fills it and a platform draws it. The platform asks when the user looks and not
/// before, so an icon nobody touches costs nothing.
/// </summary>
/// <param name="Items">The lines as they are now.</param>
/// <param name="Tip">The line beside the icon while the mouse rests on it.</param>
/// <param name="Choose">Does what a line says. Returns at once.</param>
public sealed record TrayMenu(Func<IReadOnlyList<TrayMenuItem>> Items, Func<string> Tip, Action<string> Choose);
