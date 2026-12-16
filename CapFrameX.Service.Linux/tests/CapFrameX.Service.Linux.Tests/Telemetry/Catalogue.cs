using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>What the telemetry tests ask of a source and its sensors over and over.</summary>
internal static class Catalogue
{
    /// <summary>
    /// One sensor as a line: id, name, type, unit, metric key, whether captures log it by default.
    /// A machine's catalogue is asserted as a list of these, so a change of a name, an id or a
    /// default shows as one changed line.
    /// </summary>
    public static string Line(SensorDescriptor sensor) =>
        $"{sensor.Id} | {sensor.Name} | {sensor.Type} | {sensor.Unit} | {sensor.MetricKey ?? "-"} | {(sensor.LoggedByDefault ? "logged" : "-")}";

    /// <summary>
    /// The lines of everything but the readings of single cores and threads, which come by the
    /// dozen and have tests of their own.
    /// </summary>
    public static string[] Summary(IEnumerable<SensorDescriptor> sensors) =>
        [.. sensors.Where(sensor => !sensor.Name.StartsWith("Core #", StringComparison.Ordinal)).Select(Line)];

    /// <summary>The sensor with an id.</summary>
    public static SensorDescriptor WithId(this IReadOnlyList<SensorDescriptor> sensors, string id) =>
        sensors.Single(sensor => sensor.Id == id);

    /// <summary>One sensor's value now.</summary>
    public static async Task<double?> ReadOneAsync(this LinuxTelemetrySource source, string id) =>
        (await source.ReadAsync([id]))[0].Value;

    /// <summary>The values of several sensors now, by id.</summary>
    public static async Task<Dictionary<string, double?>> ReadByIdAsync(this LinuxTelemetrySource source, IEnumerable<string> ids) =>
        (await source.ReadAsync([.. ids])).ToDictionary(sample => sample.SensorId, sample => sample.Value);
}
