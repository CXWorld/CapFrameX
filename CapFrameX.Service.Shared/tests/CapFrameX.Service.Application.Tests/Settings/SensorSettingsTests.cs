using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Tests.Settings;

/// <summary>The sensor section of the settings: what a patch may change, and what it cannot.</summary>
public sealed class SensorSettingsTests
{
    private static SettingsValidation Validate(PersistedSettings current, SensorSettingsPatch patch) =>
        SettingsValidator.Validate(current, new AppSettingsPatch(Sensors: patch));

    [Fact]
    public void The_defaults_are_the_polling_interval_of_1x_and_no_changes_to_the_selection()
    {
        var settings = new PersistedSettings();

        Assert.Equal(250, settings.SensorPollingIntervalMs);
        Assert.Empty(settings.SensorLogging);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(10_001)]
    public void A_polling_interval_out_of_range_changes_nothing(int interval)
    {
        var current = new PersistedSettings();
        var validation = Validate(current, new SensorSettingsPatch(PollingIntervalMs: interval, Logged: new Dictionary<string, bool> { ["a"] = true }));

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, error => error.Contains("pollingIntervalMs"));
        Assert.Empty(current.SensorLogging);
    }

    [Fact]
    public void The_selection_is_merged_and_the_rest_left_alone()
    {
        var current = new PersistedSettings { SensorLogging = new() { ["a"] = true, ["b"] = false } };

        var result = Validate(current, new SensorSettingsPatch(PollingIntervalMs: 500, Logged: new Dictionary<string, bool> { ["b"] = true, ["c"] = false })).Result!;

        Assert.Equal(500, result.SensorPollingIntervalMs);
        Assert.Equal(new Dictionary<string, bool> { ["a"] = true, ["b"] = true, ["c"] = false }, result.SensorLogging);

        // A copy: a rejected patch must leave the live settings as they were.
        Assert.Equal(2, current.SensorLogging.Count);
    }

    [Fact]
    public void A_reset_forgets_every_change_before_the_new_ones_apply()
    {
        var current = new PersistedSettings { SensorLogging = new() { ["a"] = true, ["b"] = false } };

        var result = Validate(current, new SensorSettingsPatch(Logged: new Dictionary<string, bool> { ["c"] = true }, ResetLogged: true)).Result!;

        Assert.Equal(new Dictionary<string, bool> { ["c"] = true }, result.SensorLogging);
    }

    [Fact]
    public void A_sensor_without_an_id_is_refused()
    {
        var validation = Validate(new PersistedSettings(), new SensorSettingsPatch(Logged: new Dictionary<string, bool> { [" "] = true }));

        Assert.False(validation.IsValid);
    }
}
