using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

public sealed class SensorHistoryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static void Tick(SensorHistory history, int milliseconds, params (string Id, double? Value)[] values) =>
        history.Append(
            Start.AddMilliseconds(milliseconds),
            [.. values.Select(value => new SensorSample(value.Id, value.Value, Start.AddMilliseconds(milliseconds)))]);

    [Fact]
    public void The_statistics_cover_the_window_back_from_the_latest_reading()
    {
        var history = new SensorHistory(TimeSpan.FromMinutes(10));

        for (var index = 0; index < 10; index++)
        {
            Tick(history, index * 1000, ("a", index));
        }

        var all = history.Statistics("a", TimeSpan.FromMinutes(1));
        var lastThree = history.Statistics("a", TimeSpan.FromSeconds(2));

        Assert.Equal(new SensorStatistics(9, 0, 4.5, 9, 10), all);
        Assert.Equal(new SensorStatistics(9, 7, 8, 9, 3), lastThree);
    }

    [Fact]
    public void A_tick_without_a_value_counts_for_nothing()
    {
        var history = new SensorHistory(TimeSpan.FromMinutes(10));

        Tick(history, 0, ("a", 10));
        Tick(history, 250, ("a", null));
        Tick(history, 500, ("a", double.NaN));
        Tick(history, 750, ("a", 20));

        Assert.Equal(new SensorStatistics(20, 10, 15, 20, 2), history.Statistics("a", TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void A_sensor_that_gave_nothing_last_has_no_value_now_but_keeps_its_statistics()
    {
        var history = new SensorHistory(TimeSpan.FromMinutes(10));

        Tick(history, 0, ("a", 10));
        Tick(history, 250, ("a", null));

        var statistics = history.Statistics("a", TimeSpan.FromMinutes(1));

        Assert.Null(statistics.Now);
        Assert.Equal(10, statistics.Average);
    }

    [Fact]
    public void Readings_older_than_the_longest_window_are_forgotten()
    {
        var history = new SensorHistory(TimeSpan.FromSeconds(10));

        for (var second = 0; second <= 30; second++)
        {
            Tick(history, second * 1000, ("a", second));
        }

        Assert.Equal(11, history.Count);
        Assert.Equal(20, history.Statistics("a", TimeSpan.FromHours(1)).Minimum);
    }

    [Fact]
    public void Growing_keeps_every_reading_in_its_order()
    {
        var history = new SensorHistory(TimeSpan.FromHours(1));

        // Past the initial capacity, and wrapped around before growing: the oldest are evicted
        // first so the ring's start is not at index zero when it grows.
        var shortLived = new SensorHistory(TimeSpan.FromSeconds(30));

        for (var index = 0; index < 1000; index++)
        {
            Tick(history, index * 100, ("a", index));
            Tick(shortLived, index * 100, ("a", index));
        }

        var (times, series) = history.Slice(["a"], TimeSpan.FromHours(1));
        var (shortTimes, shortSeries) = shortLived.Slice(["a"], TimeSpan.FromHours(1));

        Assert.Equal(1000, times.Length);
        Assert.Equal(Enumerable.Range(0, 1000).Select(index => (double?)index), series[0].Values);
        Assert.Equal(301, shortTimes.Length);
        Assert.Equal(Enumerable.Range(699, 301).Select(index => (double?)index), shortSeries[0].Values);
    }

    [Fact]
    public void A_sensor_that_joins_late_has_nothing_before_it_joined()
    {
        var history = new SensorHistory(TimeSpan.FromMinutes(10));

        Tick(history, 0, ("a", 1));
        Tick(history, 250, ("a", 2), ("b", 20));

        var (times, series) = history.Slice(["a", "b", "unknown"], TimeSpan.FromMinutes(1));

        Assert.Equal(2, times.Length);
        Assert.Equal(new double?[] { 1, 2 }, series[0].Values);
        Assert.Equal(new double?[] { null, 20 }, series[1].Values);
        Assert.Equal(new double?[] { null, null }, series[2].Values);
    }

    [Fact]
    public void Retain_drops_the_sensors_no_longer_read()
    {
        var history = new SensorHistory(TimeSpan.FromMinutes(10));

        Tick(history, 0, ("a", 1), ("b", 2));
        history.Retain(new HashSet<string> { "b" });

        Assert.Equal(new[] { "b" }, history.SensorIds);
        Assert.Equal(SensorStatistics.Empty, history.Statistics("a", TimeSpan.FromMinutes(1)));
    }
}
