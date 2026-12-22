using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>What an editor offers a tile to read, and what the overlay makes of the keys.</summary>
public sealed class OverlaySourcesTests
{
    internal static readonly IReadOnlyList<SensorDescriptor> Sensors =
    [
        Sensor("/gpu/0/load/0", "Arc B580", "gpu-0", SensorHardwareKinds.Gpu, "load", "GPU Core", "%"),
        Sensor("/gpu/0/temperature/0", "Arc B580", "gpu-0", SensorHardwareKinds.Gpu, "temperature", "GPU Core", "°C"),
        Sensor("/gpu/0/temperature/1", "Arc B580", "gpu-0", SensorHardwareKinds.Gpu, "temperature", "GPU Memory", "°C"),
        Sensor("/gpu/0/data/0", "Arc B580", "gpu-0", SensorHardwareKinds.Gpu, "data", "GPU Memory Used", "GB"),
        Sensor("/gpu/0/data/1", "Arc B580", "gpu-0", SensorHardwareKinds.Gpu, "data", "GPU Memory Total", "GB"),
        Sensor("/cpu/0/load/0", "Core i5: 12600HX", "cpu-0", SensorHardwareKinds.Cpu, "load", "CPU Total", "%"),
        Sensor("/cpu/0/load/3", "Core i5: 12600HX", "cpu-0", SensorHardwareKinds.Cpu, "load", "Core #2 E", "%"),
        Sensor("/cpu/0/load/2", "Core i5: 12600HX", "cpu-0", SensorHardwareKinds.Cpu, "load", "Core #1 P Thread #2", "%"),
        Sensor("/cpu/0/load/1", "Core i5: 12600HX", "cpu-0", SensorHardwareKinds.Cpu, "load", "Core #1 P Thread #1", "%"),
        Sensor("/cpu/0/clock/1", "Core i5: 12600HX", "cpu-0", SensorHardwareKinds.Cpu, "clock", "Core #1", "MHz"),
        Sensor("/cpu/0/clock/2", "Core i5: 12600HX", "cpu-0", SensorHardwareKinds.Cpu, "clock", "Core #2", "MHz"),
        Sensor("/ssd/0/temperature/0", "SSD 990", "ssd-0", "storage", "temperature", "Temperature", "°C"),
        Sensor("/ssd/1/temperature/0", "SSD 990", "ssd-1", "storage", "temperature", "Temperature", "°C"),
    ];

    private static SensorDescriptor Sensor(string id, string hardware, string hardwareId, string kind, string type, string name, string unit) =>
        new(id, name, hardware, unit) { HardwareId = hardwareId, HardwareKind = kind, Type = type };

    [Fact]
    public void Readings_by_meaning_come_first_and_say_whether_this_PC_has_them()
    {
        var sources = OverlaySources.List(Sensors, FrameMetrics.None);
        var byMeaning = sources.TakeWhile(source => source.Device is null).ToArray();

        Assert.Equal("fpsCurrent", byMeaning[0].Key);
        Assert.All(sources.Skip(byMeaning.Length), source => Assert.NotNull(source.Device));
        Assert.Equal(sources.Count, sources.Select(source => source.Key).Distinct().Count());

        Assert.Equal((true, "%"), Of("gpuLoad"));
        Assert.Equal((true, "GB"), Of("vramUsed"));
        Assert.Equal((false, "RPM"), Of("gpuFan"));
        Assert.Equal((false, "ms"), Of("pcLatency"));
        Assert.Equal((true, ""), Of("processName"));
        Assert.DoesNotContain(sources, source => source.Key.StartsWith("vramChipTemp", StringComparison.Ordinal));

        (bool, string) Of(string key) => byMeaning.Single(source => source.Key == key) is var source ? (source.Available, source.Unit) : default;
    }

    [Fact]
    public void A_sensor_that_a_meaning_reads_here_says_which()
    {
        Assert.Equal(
            [("GPU Core", "gpuLoad"), ("GPU Core", "gpuTemp"), ("GPU Memory", "vramTemp"), ("GPU Memory Used", "vramUsed"), ("GPU Memory Total", "vramTotal"), ("CPU Total", "cpuLoad")],
            Meanings(Sensors));

        // The meaning is of the card the game runs on, so with two of them it is not the same as one of the two.
        SensorDescriptor[] second = [Sensor("/gpu/1/load/0", "UHD 770", "gpu-1", SensorHardwareKinds.Gpu, "load", "GPU Core", "%")];
        Assert.Equal([("CPU Total", "cpuLoad")], Meanings([.. Sensors, .. second]));

        // "VRAM used" is said in GB: a sensor in another unit is not written as it.
        Assert.DoesNotContain(("GPU Memory Used", "vramUsed"), Meanings([.. Sensors.Select(sensor => sensor.Type == "data" ? sensor with { Unit = "MB" } : sensor)]));

        // A reading by its meaning is itself.
        Assert.All(OverlaySources.List(Sensors, FrameMetrics.None).Where(source => source.Device is null), source => Assert.Null(source.Meaning));

        static IEnumerable<(string, string)> Meanings(IReadOnlyList<SensorDescriptor> sensors) =>
            OverlaySources.List(sensors, FrameMetrics.None).Where(source => source.Meaning is not null).Select(source => (source.Name, source.Meaning!));
    }

    /// <summary>Somebody who chooses a sensor gets what a design of another PC gets that reads the same one there.</summary>
    [Fact]
    public void A_chosen_sensor_is_written_as_the_import_writes_it()
    {
        // The names say who made them, which the import goes by.
        SensorDescriptor[] sensors = [.. Sensors.Select(sensor => sensor with { HardwareName = sensor.HardwareName.Replace("Core i5: ", "Intel Core i5-", StringComparison.Ordinal).Replace("Arc", "Intel Arc", StringComparison.Ordinal) })];
        var compared = 0;

        foreach (var sensor in OverlaySources.List(sensors, FrameMetrics.None).Where(source => source.Device is "Intel Arc B580" or "Intel Core i5-12600HX"))
        {
            var there = sensor.Key.Replace("B580", "A770", StringComparison.Ordinal).Replace("i5-12600HX", "i9-14900K", StringComparison.Ordinal);
            Assert.NotEqual(sensor.Key, there);

            Assert.Equal(sensor.Meaning ?? sensor.Key, new OverlayTransfer(sensors, [there], []).Reading(there, out _));
            compared++;
        }

        Assert.Equal(11, compared);
    }

    /// <summary>An E-core has one thread and is named without it, beside P-cores that name theirs.</summary>
    [Fact]
    public void The_cores_of_the_processor_are_groups()
    {
        var groups = OverlaySources.Groups(Sensors);

        // One E-core is no group of its own.
        Assert.Equal(["role:cpu-loads", "role:cpu-loads|P", "role:cpu-clocks"], groups.Select(group => group.Key));
        Assert.Equal(("CPU core / thread loads, P-cores", "%", 2), (groups[1].Name, groups[1].Unit, groups[1].Members.Count));
        Assert.Equal(
            [
                new("role:cpu-loads/1", "Core #1 P Thread #1", "P", 1, 1),
                new("role:cpu-loads/2", "Core #1 P Thread #2", "P", 1, 2),
                new OverlaySourceGroupMemberDto("role:cpu-loads/3", "Core #2 E", "E", 2, null),
            ],
            groups[0].Members);

        // The overlay finds the same sensors behind them.
        var binding = OverlayBinding.Create([.. groups.SelectMany(group => group.Members).Select(member => member.Key), "role:cpu-loads|E/1"], Sensors, FrameMetrics.None, null);
        Assert.Empty(binding.UnboundKeys);
        Assert.Equal("/cpu/0/load/3", binding.Sources["role:cpu-loads/3"].Value);
        Assert.Equal("/cpu/0/load/3", binding.Sources["role:cpu-loads|E/1"].Value);
        Assert.Equal("/cpu/0/load/2", binding.Sources["role:cpu-loads|P/2"].Value);
    }

    /// <summary>What is offered as available, the overlay reads; what is not, it does not.</summary>
    [Fact]
    public void Every_key_means_the_same_to_the_overlay()
    {
        var sources = OverlaySources.List(Sensors, FrameMetrics.None);
        var binding = OverlayBinding.Create(sources.Select(source => source.Key), Sensors, FrameMetrics.None, null);

        Assert.Equal(sources.Where(source => source.Available).Select(source => source.Key).Order(), binding.Sources.Keys.Order());

        // What only something in the game can read is offered where the overlay does that.
        Assert.False(sources.Single(source => source.Key == "upscalerVersion").Available);
        Assert.True(OverlaySources.List(Sensors, FrameMetrics.None, OverlayGameKeys.All).Single(source => source.Key == "upscalerVersion") is { Available: true, IsText: true });

        // Two drives of one model: each key reads its own.
        var drives = sources.Where(source => source.Device?.StartsWith("SSD", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(["SSD 990 #1", "SSD 990 #2"], drives.Select(source => source.Device));
        Assert.Equal(["/ssd/0/temperature/0", "/ssd/1/temperature/0"], drives.Select(source => binding.Sources[source.Key].Value));

        // A colon in a device's name does not end it.
        Assert.Equal("/cpu/0/load/0", binding.Sources["sensor:Core%20i5%3A%2012600HX%2Fload%2FCPU%20Total"].Value);
    }

    [Theory]
    [InlineData("gpuTemp", "gpuTemp", "GPU temperature")]
    [InlineData("metric/OnlineAverage", "fps", "Average frame rate")]
    [InlineData("metric/UpscalerVersion", "upscalerVersion", "Upscaler")]
    [InlineData("vramChipTemp7", "vramChipTemp7", "Memory module 7")]
    [InlineData("sensor:RTX%205090%2Fload%2FGPU%20Core:runtime:%2Fgpu%2F0", "sensor:RTX%205090%2Fload%2FGPU%20Core", "GPU Core")]
    [InlineData("sensor-id:%2Fgpu%2F0%2Fload%2F3", "sensor-id:%2Fgpu%2F0%2Fload%2F3", "3")]
    [InlineData("frametimes", "frametimes", "Frame times")]
    [InlineData("unheardOf", "unheardOf", "unheardOf")]
    public void A_key_has_a_name_on_any_PC(string key, string canonical, string name)
    {
        Assert.Equal((canonical, name), (OverlaySources.Canonical(key), OverlaySources.NameOf(key)));
    }

    /// <summary>The tiles of every shipped design have a name somebody can read.</summary>
    [Fact]
    public void Every_reading_of_a_shipped_design_has_a_name()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName);
        var keys = new[] { folder, folder + "-linux" }
            .SelectMany(path => new OverlayPresets(path) is var presets ? presets.All.SelectMany(preset => presets.Find(preset.Id)!.Keys) : [])
            .Where(key => !key.StartsWith("role:", StringComparison.Ordinal) && !key.StartsWith("avg:", StringComparison.Ordinal))
            .Distinct();

        Assert.Empty(keys.Where(key => OverlaySources.NameOf(key) == key));
        Assert.True(OverlaySources.IsText("metric/ProcessName") && !OverlaySources.IsText("gpuLoad"));
    }
}
