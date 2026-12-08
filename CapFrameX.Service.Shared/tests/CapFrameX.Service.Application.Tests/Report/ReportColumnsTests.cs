using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Contracts.Report;

namespace CapFrameX.Service.Application.Tests.Report;

/// <summary>The columns of a report: 1.x's, in its order, with its headings.</summary>
public sealed class ReportColumnsTests
{
    [Fact]
    public void A_report_has_the_forty_columns_of_the_desktop_report_the_game_first()
    {
        var columns = ReportColumns.Describe(1);

        Assert.Equal(40, columns.Count);
        Assert.Equal(ReportColumns.Game, columns[0].Key);
        Assert.Equal(columns.Count, columns.Select(column => column.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(columns.Skip(1).Select(column => column.Key), ReportColumns.Keys);
    }

    [Fact]
    public void The_headings_a_copy_writes_are_the_desktop_report_headings_in_its_order()
    {
        // ReportInfo's display names, which 1.x's "Copy table" writes, in the order of its columns.
        string[] desktop =
        [
            "Game Name", "Creation date", "Creation time", "# samples", "Record time (s)", "CPU Name", "GPU Name", "RAM",
            "Comment", "Max FPS", "P99 FPS", "P95 FPS", "Average FPS", "Median FPS", "P5 FPS", "P1 FPS",
            "1% low average FPS", "1% low integral FPS", "P0.2 FPS", "P0.1 FPS", "0.1% low average FPS",
            "0.1% low integral FPS", "Min FPS", "P99 |Animation Error| (ms)", "Average |Animation Error| (ms)",
            "Adaptive STDEV", "CPU FPS / 10W", "GPU FPS / 10W", "App latency (ms)", "GPU Active Time Avg.",
            "GPU-Busy Time Dev. (%)", "CPU Max Thread Usage (%)", "CPU Power (W)", "CPU Clock (MHz)", "CPU Temp (°C)",
            "GPU Usage (%)", "GPU Power (W)", "GPU TBP Sim(W)", "GPU Clock (MHz)", "GPU Temp (°C)",
        ];

        Assert.Equal(desktop, ReportColumns.Describe(1).Select(column => column.Label));
    }

    [Fact]
    public void A_new_installation_shows_the_columns_the_desktop_report_shows_by_default()
    {
        string[] expected =
        [
            "date", "time", "comment", "max", "p99", "p95", "average", "median", "p5", "p1",
            "onePercentLowAverage", "onePercentLowIntegral", "p0dot2", "p0dot1", "zerodotOnePercentLowAverage",
            "zerodotOnePercentLowIntegral", "min", "animationErrorP99", "adaptiveStd", "cpuFpsPerTenWatts", "gpuFpsPerTenWatts",
        ];

        Assert.Equal(expected, ReportColumns.Default);
        Assert.All(ReportColumns.Default, key => Assert.True(ReportColumns.IsKnown(key)));
    }

    [Fact]
    public void The_picker_groups_them_as_the_mockup_draws_it()
    {
        var groups = ReportColumns.Describe(1)
            .Skip(1)
            .GroupBy(column => column.Group)
            .ToDictionary(group => group.Key, group => group.Count());

        Assert.Equal(8, groups[ReportColumnGroups.Capture]);
        Assert.Equal(15, groups[ReportColumnGroups.FrameRate]);
        Assert.Equal(5, groups[ReportColumnGroups.FrameTiming]);
        Assert.Equal(5, groups[ReportColumnGroups.Power]);
        Assert.Equal(6, groups[ReportColumnGroups.Sensors]);
    }

    [Fact]
    public void The_frame_rate_columns_follow_the_configured_rounding()
    {
        var columns = ReportColumns.Describe(3);

        Assert.Equal(3, columns.Single(column => column.Key == "average").Digits);
        Assert.Equal(3, columns.Single(column => column.Key == ReportColumns.AnimationErrorP99).Digits);
        Assert.Equal(2, columns.Single(column => column.Key == ReportColumns.CpuFpsPerTenWatts).Digits);
    }

    [Fact]
    public void The_game_is_no_column_the_settings_choose()
    {
        Assert.False(ReportColumns.IsKnown(ReportColumns.Game));
    }
}
