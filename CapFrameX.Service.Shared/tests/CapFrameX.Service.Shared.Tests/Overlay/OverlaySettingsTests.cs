using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>Size and place of the overlay as settings: what they start at, what is accepted, what the backend gets.</summary>
public sealed class OverlaySettingsTests
{
    [Fact]
    public void They_start_where_1x_starts()
    {
        var settings = new PersistedOverlaySettings().Describe();

        Assert.Equal(new OverlaySettingsDto(100, false, OverlaySettingValues.TopLeft, 30, 30), settings);

        // The backend's own start is the same one.
        Assert.Equal(new OverlayOptions(), StoredOverlaySettings.Read(settings));
    }

    [Fact]
    public void A_patch_changes_what_it_names()
    {
        var (settings, errors) = Apply(new OverlaySettingsPatch(ZoomPercent: 150, Anchor: "BOTTOMRIGHT"));

        Assert.Empty(errors);
        Assert.Equal(new OverlaySettingsDto(150, false, OverlaySettingValues.BottomRight, 30, 30), settings);

        (settings, errors) = Apply(new OverlaySettingsPatch(ScaleWithResolution: true, MarginX: 0, MarginY: 2000));

        Assert.Empty(errors);
        Assert.Equal(new OverlaySettingsDto(100, true, OverlaySettingValues.TopLeft, 0, 2000), settings);
    }

    [Fact]
    public void Everything_wrong_with_a_patch_is_said_at_once()
    {
        var (settings, errors) = Apply(new OverlaySettingsPatch(ZoomPercent: 201, Anchor: "middle", MarginX: -1, MarginY: 2001));

        Assert.Equal(4, errors.Count);
        Assert.Contains(errors, error => error.Contains("zoomPercent has to be between 50 and 200", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("topLeft, topRight, bottomLeft, bottomRight, topCenter", StringComparison.Ordinal));
        Assert.Equal(new PersistedOverlaySettings().Describe(), settings);
    }

    [Fact]
    public void What_somebody_wrote_into_the_file_by_hand_is_brought_into_range()
    {
        var settings = new PersistedOverlaySettings { ZoomPercent = 1000, Anchor = "?", MarginX = -5, MarginY = 99999 }.Describe();

        Assert.Equal(new OverlaySettingsDto(200, false, OverlaySettingValues.TopLeft, 0, 2000), settings);
    }

    [Fact]
    public void Every_place_is_one_of_the_backends()
    {
        var places = OverlaySettingValues.Anchors.Select(anchor => StoredOverlaySettings.Read(new OverlaySettingsDto(100, false, anchor, 0, 0)).Anchor);

        Assert.Equal(Enum.GetValues<OverlayAnchor>(), places);
    }

    private static (OverlaySettingsDto Settings, List<string> Errors) Apply(OverlaySettingsPatch patch)
    {
        var settings = new PersistedOverlaySettings();
        var errors = new List<string>();

        PersistedOverlaySettings.Apply(patch, settings, errors);

        return (settings.Describe(), errors);
    }
}
