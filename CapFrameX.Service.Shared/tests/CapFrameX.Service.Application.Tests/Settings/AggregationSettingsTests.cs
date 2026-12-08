using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Aggregation;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Tests.Settings;

/// <summary>The aggregation section of the settings, and the options one request may name.</summary>
public sealed class AggregationSettingsTests
{
    private static SettingsValidation Validate(PersistedSettings current, AggregationSettingsPatch patch) =>
        SettingsValidator.Validate(current, new AppSettingsPatch(Aggregation: patch));

    [Fact]
    public void The_defaults_are_1x_s_P1_and_P0_2_outliers_on_the_second_metric_beyond_three_per_cent()
    {
        Assert.Equal(
            new AggregationSettingsDto("p1", "p0dot2", "second", 3),
            AggregationSettingsValidator.Describe(new PersistedSettings().Aggregation));

        // A file written before the section existed has none.
        Assert.Equal(new AggregationSettingsDto("p1", "p0dot2", "second", 3), AggregationSettingsValidator.Describe(null));
    }

    [Fact]
    public void A_patch_changes_what_it_names_in_a_copy()
    {
        var current = new PersistedSettings();

        var result = Validate(current, new AggregationSettingsPatch(SecondMetric: "P5", RelatedMetric: "Third", OutlierPercentage: 9)).Result!;

        Assert.Equal(new AggregationSettingsDto("p5", "p0dot2", "third", 9), AggregationSettingsValidator.Describe(result.Aggregation));
        Assert.Equal("p1", current.Aggregation.SecondMetric);
    }

    [Fact]
    public void None_leaves_a_column_empty()
    {
        var result = Validate(new PersistedSettings(), new AggregationSettingsPatch(ThirdMetric: "None")).Result!;

        Assert.Equal("none", result.Aggregation.ThirdMetric);
    }

    [Theory]
    [InlineData("average", null, null, null)]
    [InlineData(null, "gpuActiveAverage", null, null)]
    [InlineData(null, null, "median", null)]
    [InlineData(null, null, null, 0)]
    [InlineData(null, null, null, 10)]
    public void A_value_1x_does_not_offer_changes_nothing(string? second, string? third, string? related, int? percentage)
    {
        var current = new PersistedSettings();

        var validation = Validate(current, new AggregationSettingsPatch(second, third, related, percentage));

        Assert.False(validation.IsValid);
        Assert.Single(validation.Errors);
        Assert.Equal(new AggregationSettingsDto("p1", "p0dot2", "second", 3), AggregationSettingsValidator.Describe(current.Aggregation));
    }

    [Fact]
    public void A_request_names_what_it_wants_and_takes_the_settings_for_the_rest()
    {
        var errors = new List<string>();
        var settings = new AggregationSettingsDto("p1", "p0dot2", "second", 3);

        var options = AggregationSettingsValidator.Resolve(new AggregationRequest([], ThirdMetric: "p5", OutlierPercentage: 5), settings, errors);

        Assert.Empty(errors);
        Assert.Equal(new AggregationSettingsDto("p1", "p5", "second", 5), options);
    }

    [Fact]
    public void A_request_with_values_1x_does_not_offer_collects_every_fault()
    {
        var errors = new List<string>();

        AggregationSettingsValidator.Resolve(
            new AggregationRequest([], SecondMetric: "fps", ThirdMetric: "average", RelatedMetric: "fourth", OutlierPercentage: 12),
            new AggregationSettingsDto("p1", "p0dot2", "second", 3),
            errors);

        Assert.Equal(4, errors.Count);
    }
}
