using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Application.Report;

/// <summary>
/// Which sensor of a capture a report's sensor column reads, by CapFrameX 1.x's rules.
/// </summary>
/// <remarks>
/// <para>
/// 1.x picks each column's sensor by name and type from the capture's sensor data
/// (<c>SessionSensorData2</c>: "CPU Max" loads, the "CPU Package" power, the first "GPU Core" clock,
/// ...), the first that matches in the order the capture stores them. The rules are the same here.
/// </para>
/// <para>
/// The value is the sensor's average as the sensor statistics give it
/// (<see cref="Telemetry.CaptureSensorStatistics"/>, which the Sensors view shows for the same
/// capture), so the two views agree. It is not 1.x's number to the last place: 1.x's report turned
/// every reading into a whole number before it averaged them and showed whole watts; this averages
/// the readings and rounds where the sensor statistics round, power to one place. A capture without
/// the sensor has no value, where 1.x wrote 0.
/// </para>
/// </remarks>
public static class ReportSensors
{
    private sealed record Rule(string Column, string Type, Func<string, bool> Name);

    private static readonly IReadOnlyList<Rule> Rules =
    [
        new(ReportColumns.CpuMaxThreadLoad, "load", name => name.Contains("CPU Max", StringComparison.Ordinal)),
        new(ReportColumns.CpuClock, "clock", name => name.Equals("CPU Max", StringComparison.Ordinal)),
        new(ReportColumns.CpuPower, "power", name => name.Contains("CPU Package", StringComparison.Ordinal)),
        new(ReportColumns.CpuTemperature, "temperature", name => name.Contains("CPU Package", StringComparison.Ordinal)),
        new(ReportColumns.GpuLoad, "load", name => name.Contains("GPU Core", StringComparison.Ordinal)),
        new(ReportColumns.GpuClock, "clock", name => name.Contains("GPU Core", StringComparison.Ordinal)),
        new(ReportColumns.GpuTbpSim, "power", name => name.Contains("GPU TBP Sim", StringComparison.Ordinal)),
        new(ReportColumns.GpuTemperature, "temperature", name => name.Contains("GPU Core", StringComparison.Ordinal)),
    ];

    /// <summary>The sensor columns a report can fill, by key.</summary>
    public static IReadOnlyList<string> Columns { get; } = [.. Rules.Select(rule => rule.Column), ReportColumns.GpuPower];

    /// <summary>The value of every sensor column the capture logged a sensor for.</summary>
    /// <param name="statistics">The capture's sensor statistics, or <c>null</c> without any.</param>
    public static IReadOnlyDictionary<string, double> Read(RecordSensorsResponse? statistics)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);

        if (statistics is null)
        {
            return values;
        }

        // In the order the capture stores them, as 1.x searches its sensor data; the statistics
        // keep that order within a device and list a CPU's sensors with the CPU, a GPU's with the GPU.
        var sensors = statistics.Devices.SelectMany(device => device.Sensors).ToArray();

        foreach (var rule in Rules)
        {
            if (First(sensors, rule.Type, rule.Name) is { } value)
            {
                values[rule.Column] = value;
            }
        }

        // The board's power before the core's: a total, a GPU power or a TBP reading if there is
        // one, else Intel's "GPU TDP", which covers the core only.
        var gpuPower =
            First(sensors, "power", name =>
                name.Contains("GPU Power", StringComparison.Ordinal) ||
                name.Contains("GPU Total", StringComparison.Ordinal) ||
                name.Contains("GPU TBP", StringComparison.Ordinal))
            ?? First(sensors, "power", name => name.Contains("GPU TDP", StringComparison.Ordinal));

        if (gpuPower is { } watts)
        {
            values[ReportColumns.GpuPower] = watts;
        }

        return values;
    }

    /// <summary>
    /// The average of the first sensor of that type whose name matches. A match without readings
    /// gives nothing rather than the next match, as 1.x's sensor without readings counts as not logged.
    /// </summary>
    private static double? First(IEnumerable<RecordSensorStatisticsDto> sensors, string type, Func<string, bool> name) =>
        sensors.FirstOrDefault(sensor =>
            string.Equals(sensor.Type, type, StringComparison.OrdinalIgnoreCase) &&
            name(sensor.Name))?.Average;
}
