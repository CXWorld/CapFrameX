using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>What a key of a design reads on a given machine.</summary>
public sealed class OverlayBindingTests
{
    private const FrameMetrics Everything = (FrameMetrics)~0;

    private static SensorDescriptor Sensor(string kind, string hardware, string type, string name, string? metric = null, CpuTopology? topology = null) =>
        new($"/{hardware}/{type}/{name}{topology?.CoreType}{topology?.Core}{topology?.Thread}", name, hardware, "?", metric)
        {
            HardwareKind = kind,
            Type = type,
            Topology = topology,
        };

    private static SensorDescriptor[] Gpu(string name) =>
    [
        Sensor(SensorHardwareKinds.Gpu, name, "load", "GPU Core", WellKnownMetrics.GpuLoad),
        Sensor(SensorHardwareKinds.Gpu, name, "temperature", "GPU Core", WellKnownMetrics.GpuTemperature),
        Sensor(SensorHardwareKinds.Gpu, name, "power", "GPU Power", WellKnownMetrics.GpuPower),
    ];

    /// <summary>A hybrid processor of two P-cores with two threads each and three E-cores.</summary>
    private static SensorDescriptor[] Cpu(string name) =>
    [
        Sensor(SensorHardwareKinds.Cpu, name, "load", "CPU Total", WellKnownMetrics.CpuLoad),
        .. from core in new[] { 1, 2 }
           from thread in new[] { 1, 2 }
           select Sensor(SensorHardwareKinds.Cpu, name, "load", "P-Core", topology: new CpuTopology("P", core, thread)),
        .. from core in new[] { 3, 4, 5 }
           select Sensor(SensorHardwareKinds.Cpu, name, "load", "E-Core", topology: new CpuTopology("E", core, 1)),
        .. from core in new[] { 1, 2, 3, 4, 5 }
           select Sensor(SensorHardwareKinds.Cpu, name, "clock", "Core", topology: new CpuTopology(core < 3 ? "P" : "E", core)),
    ];

    /// <summary>A machine no shop sells: every reading a shipped design asks for, and more cores than any.</summary>
    internal static IReadOnlyList<SensorDescriptor> FullMachine()
    {
        const string gpu = SensorHardwareKinds.Gpu;
        const string cpu = SensorHardwareKinds.Cpu;
        const string memory = SensorHardwareKinds.Memory;

        (string Kind, string Type, string Name)[] named =
        [
            (gpu, "load", "GPU Core"), (gpu, "load", "GPU Memory"),
            (gpu, "temperature", "GPU Core"), (gpu, "temperature", "GPU Hot Spot"),
            (gpu, "temperature", "GPU Memory Junction"), (gpu, "temperature", "GPU Memory Temperature Spread"),
            (gpu, "power", "GPU Power"), (gpu, "clock", "GPU Core"), (gpu, "clock", "GPU Memory"),
            (gpu, "fan", "GPU Fan 1"), (gpu, "control", "GPU Fan 1"),
            (gpu, "data", "GPU Memory Used"), (gpu, "data", "GPU Memory Total"),
            (cpu, "load", "CPU Total"), (cpu, "temperature", "CPU Package"), (cpu, "power", "CPU Package"),
            (cpu, "clock", "CPU Max"), (cpu, "clock", "CPU P Max"), (cpu, "clock", "CPU E Max"),
            (SensorHardwareKinds.Battery, "level", "Charge Level"),
            (memory, "data", "Memory Used"), (memory, "data", "Memory Total"), (memory, "load", "Memory"),
        ];

        return
        [
            .. named.Select(entry => Sensor(entry.Kind, entry.Kind, entry.Type, entry.Name)),
            .. Enumerable.Range(1, 48).Select(module => Sensor(gpu, gpu, "temperature", $"GPU Memory Temperature #{module}")),
            .. from type in new[] { "load", "clock" }
               from coreType in new[] { "P", "E", "LPE" }
               from core in Enumerable.Range(1, 32)
               select Sensor(cpu, cpu, type, "Core", topology: new CpuTopology(coreType, core, type == "load" ? 1 : null)),
        ];
    }

    private static string? Reads(OverlayBinding binding, string key) =>
        binding.Sources.TryGetValue(key, out var source) ? source.Value : null;

    [Fact]
    public void A_hardware_key_reads_the_sensor_of_its_metric_before_one_of_its_name()
    {
        var sensors = new[]
        {
            Sensor(SensorHardwareKinds.Cpu, "CPU", "temperature", "CPU Package"),
            Sensor(SensorHardwareKinds.Cpu, "CPU", "temperature", "Tctl", WellKnownMetrics.CpuTemperature),
            Sensor(SensorHardwareKinds.Cpu, "CPU", "power", "CPU Package"),
            Sensor(SensorHardwareKinds.Gpu, "GPU", "power", "CPU Package"),
        };

        var binding = OverlayBinding.Create(["cpuTemp", "cpuPower", "cpuClock"], sensors, Everything, null);

        Assert.Equal("/CPU/temperature/Tctl", Reads(binding, "cpuTemp"));
        Assert.Equal("/CPU/power/CPU Package", Reads(binding, "cpuPower"));
        Assert.Equal(["cpuClock"], binding.UnboundKeys);
        Assert.Equal(2, binding.SensorIds.Count);
    }

    [Theory]
    [InlineData(null, "Intel UHD Graphics 770")]
    [InlineData("NVIDIA RTX A2000 8GB Laptop GPU", "NVIDIA RTX A2000 8GB Laptop GPU")]
    [InlineData("nvidia rtx a2000", "NVIDIA RTX A2000 8GB Laptop GPU")]
    [InlineData("Intel(R) UHD Graphics (ADL-S GT1)", "Intel UHD Graphics 770")]
    [InlineData("llvmpipe (LLVM 19)", "Intel UHD Graphics 770")]
    public void With_two_GPUs_the_design_shows_the_one_the_game_presents_on(string? target, string expected)
    {
        SensorDescriptor[] sensors = [.. Gpu("Intel UHD Graphics 770"), .. Gpu("NVIDIA RTX A2000 8GB Laptop GPU")];

        var binding = OverlayBinding.Create(["gpuLoad", "gpuName", "gpuNameShort"], sensors, Everything, target);

        Assert.Equal($"/{expected}/load/GPU Core", Reads(binding, "gpuLoad"));
        Assert.Equal(expected, Reads(binding, "gpuName"));
        Assert.Equal(expected.StartsWith('I') ? "UHD 770" : "RTX A2000", Reads(binding, "gpuNameShort"));
    }

    [Theory]
    [InlineData("Intel UHD Graphics 770")]
    [InlineData(null)]
    public void A_reading_the_GPU_does_not_have_is_not_taken_from_the_other_one(string? target)
    {
        SensorDescriptor[] sensors =
        [
            .. Gpu("Intel UHD Graphics 770"),
            Sensor(SensorHardwareKinds.Gpu, "NVIDIA RTX A2000", "temperature", "GPU Hot Spot", WellKnownMetrics.GpuHotSpot),
            Sensor(SensorHardwareKinds.Gpu, "NVIDIA RTX A2000", "temperature", "GPU Memory Temperature #1"),
        ];

        var binding = OverlayBinding.Create(["gpuTemp", "gpuHotSpot", "vramChipTemp1"], sensors, Everything, target);

        Assert.Equal(["gpuHotSpot", "vramChipTemp1"], binding.UnboundKeys);
    }

    [Fact]
    public void Two_cards_of_one_vendor_are_not_guessed_apart()
    {
        SensorDescriptor[] sensors = [.. Gpu("NVIDIA GeForce RTX 5090"), .. Gpu("NVIDIA GeForce RTX 4060")];

        var binding = OverlayBinding.Create(["gpuName"], sensors, Everything, "NVIDIA Graphics Device");

        Assert.Equal("NVIDIA GeForce RTX 5090", Reads(binding, "gpuName"));
    }

    [Fact]
    public void A_group_of_cores_takes_the_members_of_its_type_in_order()
    {
        string[] keys =
        [
            "role:cpu-loads|P/1", "role:cpu-loads|P/4", "role:cpu-loads|P/5", "role:cpu-loads|E/1",
            "role:cpu-loads/5", "role:cpu-clocks|E/2", "role:cpu-volts/1", "role:cpu-loads/0",
        ];

        var binding = OverlayBinding.Create(keys, Cpu("i5"), Everything, null);

        Assert.Equal("/i5/load/P-CoreP11", Reads(binding, "role:cpu-loads|P/1"));
        Assert.Equal("/i5/load/P-CoreP22", Reads(binding, "role:cpu-loads|P/4"));
        Assert.Equal("/i5/load/E-CoreE31", Reads(binding, "role:cpu-loads|E/1"));
        Assert.Equal("/i5/load/E-CoreE31", Reads(binding, "role:cpu-loads/5"));
        Assert.Equal("/i5/clock/CoreE4", Reads(binding, "role:cpu-clocks|E/2"));
        Assert.Equal(["role:cpu-loads|P/5", "role:cpu-volts/1", "role:cpu-loads/0"], binding.UnboundKeys);
    }

    [Fact]
    public void An_average_is_the_mean_of_what_the_key_behind_it_reads()
    {
        string[] keys = ["avg:10:role:cpu-loads/1", "avg:601:cpuLoad", "avg:10:fps", "avg:10:nothing"];

        var binding = OverlayBinding.Create(keys, Cpu("i5"), Everything, null);

        Assert.Equal(new OverlaySource(OverlaySourceKind.SensorAverage, "/i5/load/P-CoreP11", 10), binding.Sources["avg:10:role:cpu-loads/1"]);
        Assert.Equal(["avg:601:cpuLoad", "avg:10:fps", "avg:10:nothing"], binding.UnboundKeys);
        Assert.Equal(["/i5/load/P-CoreP11"], binding.SensorIds);
    }

    [Fact]
    public void A_number_the_frame_source_does_not_deliver_has_no_source()
    {
        string[] keys = ["fps", "frametime", "gpuActiveTime", "cpuActiveTime", "pcLatency", "captureStatus"];

        var binding = OverlayBinding.Create(keys, [], FrameMetrics.CpuBusy, null);

        Assert.Equal(["gpuActiveTime", "pcLatency"], binding.UnboundKeys);
        Assert.Equal(OverlaySourceKind.Session, binding.Sources["captureStatus"].Kind);
        Assert.Empty(binding.SensorIds);
    }

    [Fact]
    public void A_design_may_name_one_sensor_by_its_id_or_as_1x_saves_it()
    {
        string[] keys = ["/i5/load/CPU Total", "/i7/load/CPU Total", "sensor:i5%2Fclock%2FCPU%20Max%20(Tctl%2FTdie)", "sensor:i7%2Fclock%2FCPU%20Max"];
        SensorDescriptor[] sensors = [.. Cpu("i5"), Sensor(SensorHardwareKinds.Cpu, "i5", "clock", "CPU Max (Tctl/Tdie)")];

        var binding = OverlayBinding.Create(keys, sensors, Everything, null);

        Assert.Equal(["/i5/load/CPU Total", "/i5/clock/CPU Max (Tctl/Tdie)"], binding.SensorIds);
        Assert.Equal(["/i7/load/CPU Total", "sensor:i7%2Fclock%2FCPU%20Max"], binding.UnboundKeys);
    }

    /// <summary>What 1.x's editor makes of a key when it saves: the same reading, under the same key.</summary>
    [Theory]
    [InlineData("metric/OnlineAverage", "fps")]
    [InlineData("metric/Online1PercentLow", "fps1pctLow")]
    [InlineData("metric/Framerate", "fpsCurrent")]
    [InlineData("metric/Frametime", "frametimeCurrent")]
    [InlineData("metric/OnlineFrameTimeAverage", "frametime")]
    [InlineData("metric/OnlinePcLatency", "pcLatency")]
    [InlineData("metric/DisplayTime", "displayTime")]
    [InlineData("metric/ProcessName", "processName")]
    [InlineData("metric/GraphicsAPI", "graphicsApi")]
    [InlineData("metric/OnlinePresentMode", "presentMode")]
    [InlineData("metric/CaptureTimer", "captureTimer")]
    [InlineData("metric/CustomCPUShort", "cpuNameShort")]
    [InlineData("metric/CustomGPU", "gpuName")]
    [InlineData("metric/OnlineStutteringPercentage", "stuttering")]
    [InlineData("metric/OnlineGpuActiveTimePercentageDeviation", "gpuActiveDeviation")]
    [InlineData("metric/RunHistoryTable", "runHistoryTable")]
    [InlineData("metric/RunHistory", "runHistory")]
    [InlineData("metric/RunHistoryCount", "runCount")]
    [InlineData("metric/RunHistoryAggregation", "runAggregation")]
    [InlineData("metric/RunHistoryOutlierCount", "runOutlierCount")]
    [InlineData("metric/GPUDriver", "gpuDriver")]
    [InlineData("metric/Resolution", "resolution")]
    [InlineData("metric/HookOverlayStatus", "hookStatus")]
    [InlineData("metric/SystemTime", "systemTime")]
    [InlineData("metric/OS", "osVersion")]
    [InlineData("metric/Mainboard", "mainboardName")]
    [InlineData("metric/CustomRAM", "ramDescription")]
    [InlineData("metric/BatteryLifePercent", "batteryLevel")]
    [InlineData("derived/ram-total/sensor:RAM%2Fdata%2FMemory%20Used", "ramTotal")]
    public void A_key_1x_saved_reads_what_its_meaning_reads(string saved, string meaning)
    {
        var binding = OverlayBinding.Create([saved, meaning], FullMachine(), Everything, null);

        Assert.Empty(binding.UnboundKeys);
        Assert.Equal(binding.Sources[meaning], binding.Sources[saved]);
    }

    [Theory]
    [InlineData("metric/UpscalerVersion")]
    [InlineData("metric/PmdGpuPowerCurrent")]
    [InlineData("metric/FrameGenerationFactor")]
    [InlineData("metric/CxAppCpuUsage")]
    [InlineData("metric/BatteryLifeRemaining")]
    [InlineData("metric/Ping")]
    [InlineData("metric/Nothing")]
    [InlineData("metric/")]
    [InlineData("metric/DisplayResolution:DP-1")]
    [InlineData("OnlineAverage")]
    public void A_saved_key_without_a_reader_here_is_not_available(string key) =>
        Assert.Equal([key], OverlayBinding.Create([key], FullMachine(), Everything, null).UnboundKeys);

    /// <summary>Every group of cores 1.x offers takes its own readings of a core and no others.</summary>
    [Theory]
    [InlineData("role:cpu-clocks/2", "Core #2 P")]
    [InlineData("role:cpu-clocks|E/1", "Core #3 E")]
    [InlineData("role:cpu-effective-clocks/2", "Core #1 P Thread #2 (Effective)")]
    [InlineData("role:cpu-effective-clocks|E/1", "Core #3 E Thread #1 (Effective)")]
    [InlineData("role:cpu-temperatures/3", "Core #3 E")]
    [InlineData("role:cpu-thermal-headroom/1", "Core #1 P Distance to TjMax")]
    [InlineData("role:cpu-core-power/2", "Core #2 (SMU)")]
    [InlineData("role:cpu-core-vid/3", "Core #3 E VID")]
    public void A_group_of_cores_is_read_by_the_names_1x_gives_them(string key, string expected)
    {
        static SensorDescriptor Core(string type, string name) => Sensor(SensorHardwareKinds.Cpu, "cpu", type, name);

        SensorDescriptor[] sensors =
        [
            Core("clock", "Core #3 E"), Core("clock", "Core #1 P"), Core("clock", "Core #2 P"), Core("clock", "CPU Max"),
            Core("clock", "Core #3 E Thread #1 (Effective)"), Core("clock", "Core #1 P Thread #1 (Effective)"),
            Core("clock", "Core #1 P Thread #2 (Effective)"), Core("clock", "Core #2 P Thread #1 (Effective)"),
            Core("temperature", "CPU Package"), Core("temperature", "Core #1 P"), Core("temperature", "Core #2 P"),
            Core("temperature", "Core #3 E"), Core("temperature", "Core #1 P Distance to TjMax"),
            Core("power", "Core #1 (SMU)"), Core("power", "Core #2 (SMU)"), Core("power", "CPU Cores"),
            Core("voltage", "CPU Core"), Core("voltage", "Core #1 P VID"), Core("voltage", "Core #2 P VID"), Core("voltage", "Core #3 E VID"),
        ];

        var read = Reads(OverlayBinding.Create([key], sensors, Everything, null), key);

        Assert.Equal(sensors.Single(sensor => sensor.Name == expected && sensor.Id == read).Id, read);
    }

    [Fact]
    public void Of_two_cards_of_one_model_a_saved_key_reads_the_one_with_its_id()
    {
        static SensorDescriptor Card(int number) => new($"/gpu/{number}/load/0", "GPU Core", "RTX 5090", "%", null)
        {
            HardwareKind = SensorHardwareKinds.Gpu,
            HardwareId = $"/gpu/{number}",
            Type = "Load",
        };

        string[] keys =
        [
            "sensor:RTX%205090%2Fload%2FGPU%20Core:runtime:%2Fgpu%2F1%2Fload%2F0",
            "sensor:RTX%205090%2Fload%2FGPU%20Core:runtime:%2Fgpu%2F7%2Fload%2F0",
            "sensor:RTX%205090%2Fload%2FGPU%20Core",
            "sensor-id:%2Fgpu%2F1%2Fload%2F0",
            "sensor-id:%2Fgpu%2F7%2Fload%2F0",
            "avg:10:sensor:RTX%205090%2Fload%2FGPU%20Core:runtime:%2Fgpu%2F1%2Fload%2F0",
        ];

        var binding = OverlayBinding.Create(keys, [Card(0), Card(1)], Everything, "RTX 5090");

        Assert.Equal("/gpu/1/load/0", Reads(binding, keys[0]));
        Assert.Equal("/gpu/0/load/0", Reads(binding, keys[1]));
        Assert.Equal("/gpu/0/load/0", Reads(binding, keys[2]));
        Assert.Equal("/gpu/1/load/0", Reads(binding, keys[3]));
        Assert.Equal([keys[4]], binding.UnboundKeys);
        Assert.Equal(new OverlaySource(OverlaySourceKind.SensorAverage, "/gpu/1/load/0", 10), binding.Sources[keys[5]]);
    }

    [Theory]
    [InlineData("12th Gen Intel(R) Core(TM) i5-12600HX", "i5-12600HX")]
    [InlineData("Intel(R) Core(TM) Ultra X7 358H", "Ultra X7 358H")]
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", "R7 9800X3D")]
    [InlineData("AMD Ryzen AI 9 HX 370 w/ Radeon 890M", "AI 9 HX 370")]
    public void A_processor_has_a_short_name(string name, string expected) => Assert.Equal(expected, HardwareShortNames.Cpu(name));

    [Theory]
    [InlineData("NVIDIA RTX A2000 8GB Laptop GPU", "RTX A2000")]
    [InlineData("NVIDIA GeForce RTX 5090", "RTX 5090")]
    [InlineData("AMD Radeon RX 9070 XT", "RX 9070 XT")]
    [InlineData("AMD Radeon 890M", "Radeon 890M")]
    [InlineData("Intel(R) Arc(TM) 140V GPU (16GB)", "Arc 140V")]
    [InlineData("Intel UHD Graphics 770", "UHD 770")]
    public void A_GPU_has_a_short_name(string name, string expected) => Assert.Equal(expected, HardwareShortNames.Gpu(name));
}
