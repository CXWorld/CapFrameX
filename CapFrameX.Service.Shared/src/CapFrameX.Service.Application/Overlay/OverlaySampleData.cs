using System.Text.RegularExpressions;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>What a design shows without a game: frames, and a value for every key that has a meaning.</summary>
/// <param name="Values">The values by key, a number or a text each.</param>
/// <param name="Frames">The frames for its charts.</param>
public sealed record OverlaySample(IReadOnlyDictionary<string, object> Values, IReadOnlyList<OverlayPreviewFrame> Frames);

/// <summary>
/// Made-up readings for the preview of a design, of a PC that runs a game well or, under stress, of one
/// that overheats and stutters.
/// </summary>
/// <remarks>
/// The same for the same moment, so two pictures of one design can be compared. The frames repeat every
/// 20 seconds, and the numbers about them - frame rates, lows, times - are counted from them by what
/// counts those of a game (<see cref="OverlayFrameMetrics"/>). The readings do not say what this
/// machine has a source for; <see cref="OverlayBinding"/> does.
/// </remarks>
public static partial class OverlaySampleData
{
    /// <summary>After how many seconds the frames repeat.</summary>
    public const double CycleSeconds = 20;

    // The charts show five seconds, the counted frame rate and the stutter threshold look back further.
    private const double ChartSeconds = 10;

    /// <summary>A reading: well, under stress, and how far it moves around that.</summary>
    private readonly record struct Sample(double Normal, double Stress, double Amplitude = 0);

    private static readonly Dictionary<string, Sample> Numbers = new(StringComparer.Ordinal)
    {
        ["gpuLoad"] = new(96, 99, 1),
        ["gpuTemp"] = new(63, 86, 0.6),
        ["gpuPower"] = new(284, 357, 6),
        ["gpuClock"] = new(2745, 2190, 15),
        ["gpuHotSpot"] = new(75, 102, 0.8),
        ["gpuMemoryClock"] = new(2518, 2518),
        ["gpuFan"] = new(1480, 3120, 20),
        ["gpuFanPercent"] = new(42, 100),
        ["vramUsed"] = new(9.8, 15.7, 0.1),
        ["vramTotal"] = new(16, 16),
        ["vramLoad"] = new(61, 98),
        ["vramTemp"] = new(72, 99, 0.2),
        ["vramTempSpread"] = new(4, 14),
        ["cpuLoad"] = new(38, 97, 3),
        ["cpuTemp"] = new(66, 95, 0.8),
        ["cpuPower"] = new(88, 201, 4),
        ["cpuClock"] = new(5350, 4275, 25),
        ["cpuPCoreClock"] = new(5350, 4275, 25),
        ["cpuECoreClock"] = new(4600, 3625, 25),
        ["ramUsed"] = new(18.4, 30.6, 0.1),
        ["ramTotal"] = new(32, 32),
        ["ramLoad"] = new(58, 96),
        ["pmdGpuPower"] = new(291, 366, 8),
        ["pmdCpuPower"] = new(94, 212, 5),
        ["pmdSystemPower"] = new(436, 648, 12),
        ["appCpuLoad"] = new(1.1, 1.4, 0.1),
        ["captureTimer"] = new(0, 12),
        ["batteryLevel"] = new(78, 9),
        ["ping"] = new(18, 143, 2),
    };

    private static readonly Dictionary<string, (string Normal, string Stress)> Texts = new(StringComparer.Ordinal)
    {
        ["gpuName"] = ("NVIDIA GeForce RTX 5080", "NVIDIA GeForce RTX 5080"),
        ["gpuNameShort"] = ("RTX 5080", "RTX 5080"),
        ["cpuName"] = ("AMD Ryzen 7 9800X3D", "AMD Ryzen 7 9800X3D"),
        ["cpuNameShort"] = ("Ryzen 7 9800X3D", "Ryzen 7 9800X3D"),
        ["ramDescription"] = ("32 GB DDR5-6000", "32 GB DDR5-6000"),
        ["mainboardName"] = ("X870E", "X870E"),
        ["osVersion"] = ("Windows 11", "Windows 11"),
        ["gpuDriver"] = ("595.71", "595.71"),
        ["resolution"] = ("2560x1440", "2560x1440"),
        ["processName"] = ("SampleGame", "SampleGame"),
        ["graphicsApi"] = ("Vulkan", "Vulkan"),
        ["presentMode"] = ("MPO: Independent Flip", "Composed: Flip"),
        ["frameWarp"] = ("Detected", "Not detected"),
        ["captureStatus"] = ("Ready", "Capturing"),
        ["hookStatus"] = ("Active", "Active"),
        ["systemTime"] = ("20:15", "20:15"),
        ["batteryRemaining"] = ("3:42", "0:11"),
        ["upscalerVersion"] = ("DLSS 310.7.1", "DLSS 310.7.1"),
        ["frameGenerationTechnology"] = ("DLSS", "DLSS"),
        ["frameGenerationVersion"] = ("DLSS 310.7.1", "DLSS 310.7.1"),
        ["frameGenerationStatus"] = ("Off", "On"),
        ["frameGenerationFactor"] = ("1x", "2x"),
    };

    /// <summary>A session of three runs: aggregated, or under stress with an outlier that has to be repeated.</summary>
    private static readonly (CaptureHistoryDto Normal, CaptureHistoryDto Stress) Sessions = (
        Session(new CaptureResultDto(142.6, 117.7, 98.7, 3), (142.1, 117.3, 98.4, 0, false), (143.2, 118.9, 99.7, 1.36, false), (142.5, 116.8, 97.9, -0.43, false)),
        Session(null, (72.4, 38.6, 21.9, 0, false), (71.3, 39.1, 22.4, 1.3, false), (64.8, 27.2, 15.3, -29.53, true)));

    private static CaptureHistoryDto Session(CaptureResultDto? result, params (double Average, double Second, double Third, double Deviation, bool Outlier)[] runs) =>
        new(
            Enabled: true,
            Slots: 3,
            SecondMetric: "p1",
            ThirdMetric: "p0dot2",
            RelatedMetric: "second",
            OutlierPercentage: 3,
            Aggregate: true,
            [.. runs.Select((run, index) => new CaptureRunDto(
                index + 1, DateTimeOffset.UnixEpoch, "SampleGame", 20, 2850, run.Average, run.Second, run.Third, run.Deviation, run.Outlier, null))],
            ResultSoFar: null,
            result,
            AggregatedFileName: null);

    /// <summary>Readings of one sensor a design names, by the sensor's type.</summary>
    private static readonly Dictionary<string, Sample> ByType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["load"] = new(46, 93, 3),
        ["temperature"] = new(62, 93, 0.6),
        ["clock"] = new(4850, 3900, 25),
        ["power"] = new(88, 176, 4),
        ["voltage"] = new(1.12, 1.31),
        ["current"] = new(22, 48, 1),
        ["fan"] = new(1480, 3120, 20),
        ["control"] = new(42, 100),
        ["data"] = new(9.8, 15.7, 0.1),
        ["smalldata"] = new(640, 980, 5),
        ["throughput"] = new(12, 35, 1),
        ["factor"] = new(0, 1),
        ["level"] = new(78, 9),
    };

    private static readonly Lazy<FrameSample[]> Smooth = new(() => MakeCycle(stress: false));
    private static readonly Lazy<FrameSample[]> Stuttering = new(() => MakeCycle(stress: true));

    /// <summary>Makes the sample of a moment.</summary>
    /// <param name="keys">The keys of the design.</param>
    /// <param name="stress">Whether the PC overheats and stutters.</param>
    /// <param name="seconds">The moment; a preview that passes growing ones moves.</param>
    /// <param name="settings">The analysis options, which set the rounding.</param>
    public static OverlaySample Create(IEnumerable<string> keys, bool stress, double seconds, AnalysisSettings settings)
    {
        var (frames, numbers) = Frames(stress, seconds, settings);
        var session = stress ? Sessions.Stress : Sessions.Normal;
        var digits = settings.FpsValuesRoundingDigits;
        var values = new Dictionary<string, object>(StringComparer.Ordinal);

        foreach (var key in keys)
        {
            if (Value(key, stress, seconds, numbers) is { } value)
            {
                values[key] = value;
            }
        }

        return new OverlaySample(values, frames);

        object? Value(string key, bool stress, double seconds, IReadOnlyDictionary<string, double> numbers) =>
            (SavedOverlayKeys.Meaning(key) ?? key) switch
            {
                "runHistoryTable" => OverlayRunHistory.Table(session, digits),
                "runHistory" => OverlayRunHistory.Runs(session, digits),
                "runAggregation" => OverlayRunHistory.Result(session, digits),
                "runCount" => (double)session.Runs.Count,
                "runOutlierCount" => (double)session.Runs.Count(run => run.Outlier),
                _ => Reading(key, stress, seconds, numbers),
            };
    }

    private static object? Reading(string key, bool stress, double seconds, IReadOnlyDictionary<string, double> frames)
    {
        if (SavedOverlayKeys.Meaning(key) is { } meaning)
        {
            return Reading(meaning, stress, seconds, frames);
        }

        if (frames.TryGetValue(key, out var counted))
        {
            return counted;
        }

        if (Numbers.TryGetValue(key, out var number))
        {
            return At(number, key, stress, seconds);
        }

        if (Texts.TryGetValue(key, out var text))
        {
            return stress ? text.Stress : text.Normal;
        }

        if (MemberKey().Match(key) is { Success: true } member)
        {
            return Member(key, member.Groups["what"].Value, stress, seconds);
        }

        if (AverageKey().Match(key) is { Success: true } average)
        {
            return Reading(average.Groups["key"].Value, stress, seconds, frames);
        }

        // A sensor by its names or its id: the type is a part of both.
        if (SavedOverlayKeys.TryReadSensor(key, out var names, out var id))
        {
            var type = (names ?? id)!.Split('/').LastOrDefault(ByType.ContainsKey);

            return type is null ? null : Spread(At(ByType[type], key, stress, seconds), key, 0.25);
        }

        return null;
    }

    /// <summary>The reading of one core or memory module: each is a little different from the next.</summary>
    private static object? Member(string key, string what, bool stress, double seconds) => what switch
    {
        "role:cpu-loads" => Math.Clamp(Spread(At(new Sample(42, 92, 5), key, stress, seconds), key, stress ? 0.08 : 0.8), 1, 100),
        "role:cpu-clocks" => Spread(At(new Sample(5150, 4275, 25), key, stress, seconds), key, 0.04),
        "role:cpu-effective-clocks" => Spread(At(new Sample(3100, 4050, 40), key, stress, seconds), key, 0.3),
        "role:cpu-temperatures" => Spread(At(new Sample(62, 93, 0.8), key, stress, seconds), key, 0.06),
        "role:cpu-thermal-headroom" => Spread(At(new Sample(33, 2, 0.8), key, stress, seconds), key, 0.1),
        "role:cpu-core-power" => Spread(At(new Sample(7.4, 16.8, 0.4), key, stress, seconds), key, 0.3),
        "role:cpu-core-vid" => Spread(At(new Sample(1.18, 1.31), key, stress, seconds), key, 0.03),
        "vramChipTemp" => Spread(At(new Sample(70, 92, 0.2), key, stress, seconds), key, stress ? 0.15 : 0.06),
        _ => null,
    };

    private static double At(Sample reading, string key, bool stress, double seconds) =>
        (stress ? reading.Stress : reading.Normal) + (reading.Amplitude * Math.Sin((seconds / 3.1) + (Fraction(key) * Math.Tau)));

    private static double Spread(double value, string key, double share) => value * (1 + (share * (Fraction(key) - 0.5)));

    /// <summary>A number from 0 to 1 that belongs to a key; a string's own hash is another one in every process.</summary>
    private static double Fraction(string key)
    {
        var hash = 2166136261u;

        foreach (var character in key)
        {
            hash = (hash ^ character) * 16777619u;
        }

        // The last character changes the low bits most; a member's number is there.
        hash ^= hash >> 15;
        hash *= 0x85EBCA6B;
        hash ^= hash >> 13;

        return hash / (double)uint.MaxValue;
    }

    /// <summary>The frames up to a moment, and what is counted from the 20 seconds before it.</summary>
    private static (OverlayPreviewFrame[] Frames, Dictionary<string, double> Numbers) Frames(bool stress, double seconds, AnalysisSettings settings)
    {
        var cycle = (stress ? Stuttering : Smooth).Value;
        var moment = seconds % CycleSeconds;
        var next = Array.FindIndex(cycle, frame => frame.TimeInSeconds > moment);

        next = next < 0 ? cycle.Length : next;

        var metrics = new OverlayFrameMetrics(settings);
        var chart = new List<OverlayPreviewFrame>(cycle.Length / 2);

        for (var index = 0; index < cycle.Length; index++)
        {
            // The rest of the cycle before this one, then this one up to the moment.
            var at = next + index;
            var earlier = at < cycle.Length;
            var frame = cycle[earlier ? at : at - cycle.Length];
            var time = frame.TimeInSeconds + (earlier ? 0 : CycleSeconds);

            metrics.Add(frame with { TimeInSeconds = time });

            if (moment + CycleSeconds - time <= ChartSeconds)
            {
                chart.Add(new OverlayPreviewFrame(time * 1000, frame.MsBetweenPresents, frame.MsBetweenDisplayChange ?? 0));
            }
        }

        return ([.. chart], metrics.Snapshot());
    }

    private static FrameSample[] MakeCycle(bool stress)
    {
        var random = new Random(stress ? 7 : 3); // seeded: the same numbers on every machine
        var frames = new List<FrameSample>();

        for (var time = 0.0; time < CycleSeconds; time += frames[^1].MsBetweenPresents / 1000)
        {
            var index = frames.Count;
            var wave = Math.Sin(time / CycleSeconds * Math.Tau * 3);

            var frameTime = stress
                ? 12.9 + (1.6 * wave) + (2.2 * (random.NextDouble() - 0.5)) + (index % 83 == 41 ? 24 + (18 * random.NextDouble()) : 0)
                : 6.9 + (0.45 * wave) + (0.5 * (random.NextDouble() - 0.5))
                    + (index % 53 == 20 ? 1.4 * random.NextDouble() : 0) + (index % 389 == 200 ? 4.5 : 0);

            frames.Add(new FrameSample
            {
                ProcessId = 1,
                TimeInSeconds = time,
                MsBetweenPresents = frameTime,
                MsBetweenDisplayChange = frameTime + (0.3 * (random.NextDouble() - 0.5)),
                MsGpuBusy = frameTime * (stress ? 0.77 : 0.96),
                MsCpuBusy = frameTime * (stress ? 0.94 : 0.58),
                MsPcLatency = frameTime * (stress ? 3.4 : 2.6),
                MsAnimationError = frameTime * (random.NextDouble() - 0.5) * (stress ? 0.5 : 0.1),
            });
        }

        return [.. frames];
    }

    [GeneratedRegex(@"^(?:(?<what>role:[a-z-]+)(?:\|[A-Z]+)?/|(?<what>vramChipTemp))\d{1,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex MemberKey();

    [GeneratedRegex(@"^avg:\d{1,3}:(?<key>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AverageKey();
}
