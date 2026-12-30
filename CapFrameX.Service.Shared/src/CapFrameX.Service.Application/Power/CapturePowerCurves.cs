using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Power;

namespace CapFrameX.Service.Application.Power;

/// <summary>The power over the time of a capture, as 1.x's PMD view draws it: what the device measured beside what the sensors said.</summary>
/// <remarks>The runs stand one after another, each beginning where the one before ended.</remarks>
public static class CapturePowerCurves
{
    /// <summary>The most points of a curve.</summary>
    public const int MostPoints = 1500;

    /// <summary>The curves of a capture. None where no device measured: the sensors alone are in the statistics.</summary>
    /// <param name="session">The capture.</param>
    public static IReadOnlyList<PowerCurveDto> Of(ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var runs = (session.Runs ?? []).ToArray();
        var starts = new double[runs.Length];

        for (var at = 1; at < runs.Length; at++)
        {
            starts[at] = starts[at - 1] + Length(runs[at - 1]);
        }

        List<PowerCurveDto?> curves =
        [
            Measured("gpu", run => run.PmdGpuPower),
            Measured("cpu", run => run.PmdCpuPower),
            Measured("system", run => run.PmdSystemPower),
        ];

        if (curves.TrueForAll(curve => curve is null))
        {
            return [];
        }

        // The sensors 1.x takes for the power of the whole part.
        curves.Add(Sensor("gpu", name => name.Contains("GPU Power", StringComparison.Ordinal) || name.Contains("GPU Total", StringComparison.Ordinal) || name.Contains("GPU TBP", StringComparison.Ordinal)));
        curves.Add(Sensor("cpu", name => name.Contains("CPU Package", StringComparison.Ordinal)));

        return [.. curves.OfType<PowerCurveDto>()];

        PowerCurveDto? Measured(string key, Func<ISessionRun, float[]?> valuesOf)
        {
            var points = new List<(double Time, double Watts)>();

            for (var at = 0; at < runs.Length; at++)
            {
                var values = valuesOf(runs[at]) ?? [];

                for (var index = 0; index < values.Length && runs[at].SampleTime > 0; index++)
                {
                    points.Add((starts[at] + (index * runs[at].SampleTime / 1000d), values[index]));
                }
            }

            return Curve(key, measured: true, points);
        }

        PowerCurveDto? Sensor(string key, Func<string, bool> isIt)
        {
            var points = new List<(double Time, double Watts)>();

            for (var at = 0; at < runs.Length; at++)
            {
                if (runs[at].SensorData2 is not { MeasureTime.Values: { } times } data
                    || data.Values.FirstOrDefault(entry => entry.Type == "Power" && isIt(entry.Name)) is not { Values: { } values })
                {
                    continue;
                }

                points.AddRange(times.Zip(values, (time, watts) => (starts[at] + time, watts)));
            }

            return Curve(key, measured: false, points);
        }
    }

    private static double Length(ISessionRun run) =>
        run.CaptureData?.TimeInSeconds is { Length: > 0 } times ? times[^1] : (run.PmdGpuPower?.Length ?? 0) * run.SampleTime / 1000d;

    private static PowerCurveDto? Curve(string key, bool measured, List<(double Time, double Watts)> all)
    {
        var points = all.Where(point => double.IsFinite(point.Watts) && double.IsFinite(point.Time)).ToArray();

        if (points.Length == 0)
        {
            return null;
        }

        var together = (points.Length + MostPoints - 1) / MostPoints;
        var chunks = points.Chunk(together).ToArray();

        return new PowerCurveDto(
            key,
            measured,
            [.. chunks.Select(chunk => Math.Round(chunk.Average(point => point.Time), 3))],
            [.. chunks.Select(chunk => Math.Round(chunk.Average(point => point.Watts), 1))]);
    }
}
