using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>The overlay section of the settings file.</summary>
/// <remarks>Flat, mutable and with a default on every property, like the rest of the file.</remarks>
public sealed class PersistedOverlaySettings
{
    /// <summary>The overlay's size in percent.</summary>
    public int ZoomPercent { get; set; } = 100;

    /// <summary>Whether size and margins follow the height of the game's picture.</summary>
    public bool ScaleWithResolution { get; set; }

    /// <summary>Where the overlay sits.</summary>
    public string Anchor { get; set; } = OverlaySettingValues.TopLeft;

    /// <summary>Pixels from that corner, horizontally.</summary>
    public int MarginX { get; set; } = 30;

    /// <summary>Pixels from that corner, vertically.</summary>
    public int MarginY { get; set; } = 30;

    /// <summary>A copy, so a rejected patch leaves the live section untouched.</summary>
    public PersistedOverlaySettings Copy() => (PersistedOverlaySettings)MemberwiseClone();

    /// <summary>The section as the API shows it.</summary>
    public OverlaySettingsDto Describe() => new(
        Math.Clamp(ZoomPercent, OverlaySettingValues.MinimumZoomPercent, OverlaySettingValues.MaximumZoomPercent),
        ScaleWithResolution,
        Known(Anchor) ?? OverlaySettingValues.TopLeft,
        Math.Clamp(MarginX, 0, OverlaySettingValues.MaximumMargin),
        Math.Clamp(MarginY, 0, OverlaySettingValues.MaximumMargin));

    /// <summary>Checks a patch of the section and applies it to <paramref name="result"/>.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy the whole patch is applied to.</param>
    /// <param name="errors">Where everything wrong with the patch is collected.</param>
    public static void Apply(OverlaySettingsPatch patch, PersistedOverlaySettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        if (patch.ZoomPercent is { } zoom
            && Within(zoom, OverlaySettingValues.MinimumZoomPercent, OverlaySettingValues.MaximumZoomPercent, "zoomPercent", errors))
        {
            result.ZoomPercent = zoom;
        }

        result.ScaleWithResolution = patch.ScaleWithResolution ?? result.ScaleWithResolution;

        if (patch.Anchor is { } anchor)
        {
            if (Known(anchor) is { } known)
            {
                result.Anchor = known;
            }
            else
            {
                errors.Add($"'{anchor}' is not a value of anchor. Known values: {string.Join(", ", OverlaySettingValues.Anchors)}.");
            }
        }

        if (patch.MarginX is { } x && Within(x, 0, OverlaySettingValues.MaximumMargin, "marginX", errors))
        {
            result.MarginX = x;
        }

        if (patch.MarginY is { } y && Within(y, 0, OverlaySettingValues.MaximumMargin, "marginY", errors))
        {
            result.MarginY = y;
        }
    }

    private static string? Known(string? anchor) =>
        OverlaySettingValues.Anchors.FirstOrDefault(known => string.Equals(known, anchor?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool Within(int value, int minimum, int maximum, string field, List<string> errors)
    {
        if (value >= minimum && value <= maximum)
        {
            return true;
        }

        errors.Add($"{field} has to be between {minimum} and {maximum}.");

        return false;
    }
}

/// <summary>Size and place of the overlay as the coordinator reads them: current, and announced when they change.</summary>
public interface IOverlaySettings
{
    /// <summary>The options as they are.</summary>
    OverlayOptions Options { get; }

    /// <summary>Raised when they may have changed; keep it short.</summary>
    event Action? Changed;
}

/// <summary>The overlay section of the shared settings store.</summary>
public sealed class StoredOverlaySettings : IOverlaySettings
{
    private readonly SettingsStore _store;

    /// <summary>Follows the store.</summary>
    /// <param name="store">The settings store, which persists the section with every other.</param>
    public StoredOverlaySettings(SettingsStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _store.Changed += OnStoreChanged;
    }

    /// <inheritdoc />
    public event Action? Changed;

    /// <inheritdoc />
    public OverlayOptions Options => Read(_store.Current.Overlay);

    /// <summary>The section as the backend takes it.</summary>
    /// <param name="settings">The section.</param>
    public static OverlayOptions Read(OverlaySettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new OverlayOptions(
            settings.ZoomPercent,
            settings.Anchor switch
            {
                OverlaySettingValues.TopRight => OverlayAnchor.TopRight,
                OverlaySettingValues.BottomLeft => OverlayAnchor.BottomLeft,
                OverlaySettingValues.BottomRight => OverlayAnchor.BottomRight,
                OverlaySettingValues.TopCenter => OverlayAnchor.TopCenter,
                _ => OverlayAnchor.TopLeft,
            },
            settings.MarginX,
            settings.MarginY,
            settings.ScaleWithResolution);
    }

    private void OnStoreChanged(AppSettingsDto settings) => Changed?.Invoke();
}
