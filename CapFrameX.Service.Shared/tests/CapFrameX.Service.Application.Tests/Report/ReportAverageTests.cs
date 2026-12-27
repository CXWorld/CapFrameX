using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Contracts.Report;

namespace CapFrameX.Service.Application.Tests.Report;

/// <summary>The row of averages, as 1.x's report adds it.</summary>
public sealed class ReportAverageTests
{
    private static readonly IReadOnlyList<ReportColumnDto> Columns = ReportColumns.Describe(1);

    [Fact]
    public void Every_number_column_is_averaged_and_rounded_to_one_place_as_the_desktop_rounds()
    {
        var average = ReportAverage.Of(Columns, [Row(("average", 100.0), ("p1", 61.25)), Row(("average", 103.0), ("p1", 61.25))])!;

        // Math.Round(x, 1) rounds a half to the even place: 61.25 becomes 61.2, as in 1.x.
        Assert.Equal(101.5, average["average"]);
        Assert.Equal(61.2, average["p1"]);
    }

    [Fact]
    public void Text_and_times_are_not_averaged_and_the_frames_to_a_whole_number()
    {
        var average = ReportAverage.Of(Columns, [Row(("frames", 6000), ("comment", "a")), Row(("frames", 4001), ("comment", "b"))])!;

        Assert.Equal(5001, average[ReportColumns.Frames]);
        Assert.False(average.ContainsKey(ReportColumns.Comment));
        Assert.False(average.ContainsKey(ReportColumns.Date));
        Assert.False(average.ContainsKey(ReportColumns.Game));
    }

    [Fact]
    public void A_column_one_row_cannot_fill_has_no_average()
    {
        var average = ReportAverage.Of(Columns, [Row(("cpuPower", 118.4)), Row(("cpuPower", null)), Row(("cpuPower", 120.0))])!;

        Assert.Null(average[ReportColumns.CpuPower]);
    }

    [Fact]
    public void Rows_that_could_not_be_read_are_left_out()
    {
        var rows = new[]
        {
            Row(("average", 90.0)),
            new ReportRowDto(Guid.NewGuid(), new Dictionary<string, object?>(), "The capture could not be read."),
            Row(("average", 110.0)),
        };

        Assert.Equal(100.0, ReportAverage.Of(Columns, rows)!["average"]);
    }

    [Fact]
    public void Fewer_than_two_rows_have_no_row_of_averages()
    {
        Assert.Null(ReportAverage.Of(Columns, []));
        Assert.Null(ReportAverage.Of(Columns, [Row(("average", 90.0))]));
        Assert.Null(ReportAverage.Of(Columns, [
            Row(("average", 90.0)),
            new ReportRowDto(Guid.NewGuid(), new Dictionary<string, object?>(), "No frames."),
        ]));
    }

    private static ReportRowDto Row(params (string Key, object? Value)[] values) =>
        new(Guid.NewGuid(), values.ToDictionary(value => value.Key, value => value.Value));
}
