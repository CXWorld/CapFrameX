using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>The capture settings section and the hotkey gestures it stores.</summary>
public sealed class CaptureSettingsTests
{
    [Fact]
    public void The_defaults_are_the_ones_of_1x_with_the_run_history_on()
    {
        var settings = CaptureSettingsValidator.Describe(null);

        Assert.Equal("F11", settings.Hotkey);
        Assert.Equal("Alt+R", settings.ResetHistoryHotkey);
        Assert.Equal(20, settings.CaptureTimeSeconds);
        Assert.Equal(0, settings.StartDelaySeconds);
        Assert.Equal("voice", settings.HotkeySound);
        Assert.Equal(25, settings.HotkeySoundVolume);
        Assert.Equal(3, settings.HistoryRuns);
        Assert.Equal("p1", settings.SecondMetric);
        Assert.Equal("p0dot2", settings.ThirdMetric);
        Assert.Equal(3, settings.OutlierPercentage);
        Assert.Equal("second", settings.RelatedMetric);
        Assert.Equal("replace", settings.OutlierHandling);
        Assert.True(settings.UseRunHistory);
        Assert.False(settings.Aggregate);
        Assert.True(settings.SaveAggregationOnly);
    }

    [Fact]
    public void A_patch_with_one_bad_value_reports_every_fault()
    {
        var settings = new PersistedCaptureSettings();
        var errors = new List<string>();

        CaptureSettingsValidator.Apply(
            new CaptureSettingsPatch(Hotkey: "Ctrl+Banana", CaptureTimeSeconds: -1, HistoryRuns: 0, SecondMetric: "gpuActiveP1"),
            settings,
            errors);

        Assert.Equal(4, errors.Count);
    }

    [Fact]
    public void Values_are_written_in_their_canonical_spelling()
    {
        var settings = new PersistedCaptureSettings();
        var errors = new List<string>();

        CaptureSettingsValidator.Apply(
            new CaptureSettingsPatch(Hotkey: "control + shift + f9", SecondMetric: "OnePercentLowAverage", HotkeySound: "Sound", ThirdMetric: "None"),
            settings,
            errors);

        Assert.Empty(errors);
        Assert.Equal("Ctrl+Shift+F9", settings.Hotkey);
        Assert.Equal("onePercentLowAverage", settings.SecondMetric);
        Assert.Equal("sound", settings.HotkeySound);
        Assert.Equal("none", settings.ThirdMetric);
    }

    [Theory]
    [InlineData("F11", "F11")]
    [InlineData("alt+r", "Alt+R")]
    [InlineData("Shift+Ctrl+F12", "Ctrl+Shift+F12")]
    [InlineData("Control+Alt+X", "Ctrl+Alt+X")]
    [InlineData("Win+NumPad5", "Win+Num5")]
    [InlineData("Ctrl+PgUp", "Ctrl+PageUp")]
    [InlineData("F24", "F24")]
    public void Gestures_are_normalised(string text, string expected)
    {
        Assert.True(HotkeyGesture.TryNormalize(text, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+F1")]
    [InlineData("F25")]
    [InlineData("F0")]
    [InlineData("Hyper+F1")]
    [InlineData("Ctrl+Banana")]
    public void Nonsense_is_no_gesture(string text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }
}
