using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>The made-up readings of a preview.</summary>
public sealed class OverlaySampleDataTests
{
    private static OverlaySample Make(string[] keys, bool stress = false, double seconds = 0) =>
        OverlaySampleData.Create(keys, stress, seconds, new AnalysisSettings());

    private static double Number(OverlaySample sample, string key) => Assert.IsType<double>(sample.Values[key]);

    [Fact]
    public void Every_key_of_every_shipped_design_has_a_value()
    {
        var presets = new OverlayPresets(Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName));
        Assert.NotEmpty(presets.All);

        foreach (var preset in presets.All)
        {
            var keys = presets.Find(preset.Id)!.Keys;

            Assert.Equal([], keys.Except(Make([.. keys]).Values.Keys));
            Assert.Equal([], keys.Except(Make([.. keys], stress: true).Values.Keys));
        }
    }

    [Fact]
    public void Every_meaning_a_design_of_1x_can_be_saved_with_has_a_value()
    {
        string[] saved =
        [
            "metric/Framerate", "metric/OnlineAverage", "metric/Online1PercentLow", "metric/OnlineP0dot2", "metric/DisplayTime",
            "metric/OnlineGpuActiveTimeAverage", "metric/OnlineStutteringPercentage", "metric/PmdGpuPowerCurrent", "metric/RunHistoryTable",
            "metric/FrameGenerationStatus", "metric/CustomGPUShort", "metric/BatteryLifeRemaining", "metric/Ping", "metric/SystemTime",
            "derived/ram-total/x", "avg:10:role:cpu-loads/3", "role:cpu-temperatures|P/2", "vramChipTemp7",
            "sensor:RTX%205090%2Ftemperature%2FGPU%20Hot%20Spot", "sensor-id:%2Fgpu-nvidia%2F0%2Fload%2F0",
        ];

        Assert.Equal([], saved.Except(Make(saved).Values.Keys));
        Assert.Empty(Make(["somethingElse", "metric/Unknown", "sensor:A%2Fsurprise%2FB"]).Values);
    }

    [Fact]
    public void The_numbers_about_the_frames_are_counted_from_the_frames()
    {
        foreach (var stress in new[] { false, true })
        {
            var sample = Make(["fps", "fps1pctLow", "fpsP1", "frametime", "frametimeCurrent", "cpuActiveTime", "gpuActiveTime"], stress, 12);
            var average = 1000 * sample.Frames.Count / sample.Frames.Sum(frame => frame.FrameTimeMs);

            // The charts have ten of the twenty seconds the average is over.
            Assert.InRange(Number(sample, "fps") / average, 0.9, 1.1);
            Assert.InRange(Number(sample, "fps1pctLow"), 1, Number(sample, "fpsP1"));
            Assert.InRange(Number(sample, "fpsP1"), 1, Number(sample, "fps"));

            // Ten seconds up to the moment, in order.
            Assert.InRange(sample.Frames[^1].TimeMs - sample.Frames[0].TimeMs, 9_900, 10_000);
            Assert.True(sample.Frames.Zip(sample.Frames.Skip(1)).All(pair => pair.Second.TimeMs > pair.First.TimeMs));

            // Well, the GPU sets the pace; under stress the processor does.
            Assert.Equal(stress, Number(sample, "cpuActiveTime") > Number(sample, "gpuActiveTime"));
        }

        Assert.True(Number(Make(["fps"]), "fps") > 1.5 * Number(Make(["fps"], stress: true), "fps"));
    }

    [Fact]
    public void A_moment_always_looks_the_same_and_another_one_different()
    {
        string[] keys = ["gpuTemp", "gpuPower", "fpsCurrent", "role:cpu-loads/1", "role:cpu-loads/2"];

        Assert.Equal(Make(keys, seconds: 3).Values, Make(keys, seconds: 3).Values);
        Assert.Equal(Make(keys, seconds: 3).Frames, Make(keys, seconds: 3).Frames);
        Assert.NotEqual(Make(keys, seconds: 3).Values["gpuPower"], Make(keys, seconds: 4).Values["gpuPower"]);
        Assert.NotEqual(Make(keys, seconds: 3).Frames, Make(keys, seconds: 4).Frames);

        // The frames run on over the end of their cycle: a frame further is the same stream, shifted.
        var before = Make(keys, seconds: OverlaySampleData.CycleSeconds - 0.01).Frames;
        var after = Make(keys, seconds: OverlaySampleData.CycleSeconds + 0.01).Frames;
        Assert.Equal(before.Skip(100).Take(500).Select(frame => frame.FrameTimeMs), after.Skip(97).Take(500).Select(frame => frame.FrameTimeMs));

        // A core is not its neighbour.
        Assert.NotEqual(Make(keys).Values["role:cpu-loads/1"], Make(keys).Values["role:cpu-loads/2"]);
    }
}
