using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.EditorParity;

/// <summary>A device of a made-up PC.</summary>
/// <param name="Type">LibreHardwareMonitor's type of hardware.</param>
/// <param name="Name">Its name.</param>
/// <param name="Root">What its ids begin with.</param>
/// <param name="Sensors">Type and name of each sensor, as LibreHardwareMonitor reports them.</param>
internal sealed record SimulatedDevice(string Type, string Name, string Root, IReadOnlyList<(string Type, string Name)> Sensors);

/// <summary>
/// A made-up PC, as 1.x's telemetry catalogue and as the telemetry source of the service describe it. The PCs are those of
/// 1.x's own test of its import (<c>OverlayDesignTransferHardware</c>).
/// </summary>
internal sealed class Machine
{
    private Machine(string name, params SimulatedDevice[] devices)
    {
        Name = name;
        Devices = [.. devices, new SimulatedDevice("Memory", "Total Memory", "ram", [("Data", "Memory Used"), ("Data", "Memory Available"), ("Load", "Memory")])];

        var catalog = Devices.SelectMany(device => device.Sensors.Select((sensor, index) => Describe(device, sensor, index))).ToList();

        OverlaySemanticKeys.Assign(catalog);
        Catalog = catalog;
        Sensors = [.. Devices.SelectMany(device => device.Sensors.Select((sensor, index) => new SensorDescriptor(IdOf(device, sensor, index), sensor.Name, device.Name, UnitOf(sensor.Type))
        {
            HardwareId = device.Root,
            HardwareKind = device.Type switch { "Cpu" => "cpu", "Memory" => "memory", "Storage" => "storage", _ => "gpu" },
            Type = sensor.Type.ToLowerInvariant(),
        }))];
    }

    public string Name { get; }

    public IReadOnlyList<SimulatedDevice> Devices { get; }

    /// <summary>The PC for 1.x.</summary>
    public IReadOnlyList<OverlayTelemetrySource> Catalog { get; }

    /// <summary>The PC for the service.</summary>
    public IReadOnlyList<SensorDescriptor> Sensors { get; }

    /// <summary>The PC for 1.x's editor.</summary>
    public IReadOnlyList<OsdTelemetrySource> EditorSources => CapFrameX.View.OverlayDesignAuthoring.OverlayDesignSources.ToEditorSources(Catalog);

    private OverlayTelemetrySource Describe(SimulatedDevice device, (string Type, string Name) sensor, int index)
    {
        // What OverlayTelemetryService.BuildHardwareSources does with a sensor.
        var twins = Devices.Count(other => other.Name == device.Name) > 1;
        var stable = $"{device.Name}/{sensor.Type.ToLowerInvariant()}/{sensor.Name}";
        var id = IdOf(device, sensor, index);
        var deviceKey = OverlaySensorSources.DeviceKey(device.Type, device.Name, twins ? "/" + device.Root : null);
        var grouped = device.Type == "Cpu" && OverlaySensorSources.TryGetCoreReading(sensor.Type, sensor.Name, out var core) ? core : default;

        return new OverlayTelemetrySource
        {
            Id = OverlaySensorSources.SensorId(stable, twins ? id : null),
            Identifier = id,
            StableIdentifier = stable,
            Name = sensor.Name,
            HardwareName = device.Name,
            HardwareType = device.Type,
            SensorType = sensor.Type,
            Unit = UnitOf(sensor.Type),
            Category = device.Type,
            Subcategory = sensor.Type,
            DeviceKey = deviceKey,
            GroupKey = grouped.Family is null ? null : $"{deviceKey}/{grouped.Family}",
            GroupName = grouped.GroupName,
            GroupOrder = grouped.Order,
            CoreType = grouped.CoreType,
            CoreIndex = grouped.Family is null ? null : grouped.CoreIndex,
            ThreadIndex = grouped.ThreadIndex,
            IsHardwareSensor = true,
            IsStableIdentifierAmbiguous = twins,
        };
    }

    private static string IdOf(SimulatedDevice device, (string Type, string Name) sensor, int index) => $"/{device.Root}/{sensor.Type.ToLowerInvariant()}/{index}";

    private static string UnitOf(string type) => type switch
    {
        "Power" => "W",
        "Clock" => "MHz",
        "Temperature" => "°C",
        "Load" or "Control" => "%",
        "Fan" => "RPM",
        "Data" => "GB",
        _ => string.Empty,
    };

    private static SimulatedDevice Nvidia(string name, string root, bool hotSpot = false) => new("GpuNvidia", name, root,
    [
        ("Load", "GPU Core"), ("Load", "GPU Memory Controller"), ("Load", "GPU Video Engine"), ("Load", "GPU Memory"),
        ("Temperature", "GPU Core"), ("Temperature", "GPU Memory Junction"), ("Clock", "GPU Core"), ("Clock", "GPU Memory"), ("Clock", "GPU Video"),
        ("Power", "GPU Power"), ("Data", "GPU Memory Used"), ("Data", "GPU Memory Total"), ("Data", "GPU Memory Free"), ("Data", "GPU Memory Dedicated"),
        ("Fan", "GPU"), ("Control", "GPU Fan"), ("Factor", "GPU Power Limit"),
        .. hotSpot ? new[] { ("Temperature", "GPU Hot Spot") } : [],
    ]);

    private static SimulatedDevice Radeon(string name, string root, bool board = false) => new("GpuAmd", name, root,
    [
        ("Load", "GPU Core"), ("Load", "GPU Memory"), ("Temperature", "GPU Core"), ("Temperature", "GPU Hot Spot"), ("Temperature", "GPU Memory"),
        ("Clock", "GPU Core"), ("Clock", "GPU Memory"), ("Power", "GPU Power"), ("Data", "GPU Memory Dedicated"), ("Data", "GPU Memory Total"),
        ("Data", "GPU Memory Shared"), ("Fan", "GPU Fan"), ("Control", "GPU Fan"),
        .. board ? new[] { ("Power", "GPU TBP") } : [],
    ]);

    private static SimulatedDevice Integrated(string name) => new("GpuAmd", name, "gpu-amd/1",
        [("Load", "GPU Core"), ("Temperature", "GPU Core"), ("Clock", "GPU Core"), ("Power", "GPU Power"), ("Data", "GPU Memory Shared")]);

    private static SimulatedDevice Drive(string name) => new("Storage", name, "nvme/0", [("Temperature", "Temperature"), ("Load", "Used Space")]);

    private static SimulatedDevice Processor(string name, bool intel, params (string? Type, int Count, int Threads)[] layout)
    {
        var cores = layout.SelectMany(run => Enumerable.Repeat((run.Type, run.Threads), run.Count)).Select((core, index) => (Number: index + 1, core.Type, core.Threads)).ToArray();
        var types = layout.Select(run => run.Type).Where(type => type is not null).Distinct().ToArray();

        string Core((int Number, string? Type, int Threads) core) => $"Core #{core.Number}{(core.Type is null ? "" : " ")}{core.Type}";

        return new SimulatedDevice("Cpu", name, intel ? "intelcpu/0" : "amdcpu/0",
        [
            ("Load", "CPU Total"), ("Load", "CPU Core Max"),
            .. cores.SelectMany(core => core.Threads == 1 ? [Core(core)] : Enumerable.Range(1, core.Threads).Select(thread => $"{Core(core)} Thread #{thread}")).Select(load => ("Load", load)),
            ("Temperature", intel ? "CPU Package" : "CPU Package (Tctl/Tdie)"),
            .. intel ? cores.Select(core => ("Temperature", Core(core))).Prepend(("Temperature", "Core Max")) : [("Temperature", "CCD1 (Tdie)")],
            ("Clock", "CPU Max"),
            .. cores.Select(core => ("Clock", Core(core))),
            .. types.Length > 1 ? types.Select(type => ("Clock", $"CPU {type} Max")) : [],
            // Intel names the effective clocks of its threads without the type of the core, AMD with it.
            .. cores.SelectMany(core => Enumerable.Range(1, core.Threads).Select(thread => ("Clock", $"{(intel ? $"Core #{core.Number}" : Core(core))} Thread #{thread} (Effective)"))),
            ("Power", "CPU Package"), ("Power", "CPU Cores"),
            .. intel ? [] : cores.Select(core => ("Power", $"{Core(core)} (SMU)")),
        ]);
    }

    public static IReadOnlyList<Machine> All { get; } = MakeAll();

    private static Machine[] MakeAll()
    {
        var ultra285 = Processor("Intel Core Ultra 9 285K", true, ("P", 8, 1), ("E", 16, 1));
        var ryzen9800 = Processor("AMD Ryzen 7 9800X3D", false, (null, 8, 2));
        var ryzen9950 = Processor("AMD Ryzen 9 9950X3D", false, (null, 16, 2));
        var samsung = Drive("Samsung SSD 990 PRO 2TB");
        var western = Drive("WD_BLACK SN850X 2000GB");
        var crucial = Drive("Crucial T700 2TB");
        var rtx5090 = Nvidia("NVIDIA GeForce RTX 5090", "gpu-nvidia/0");
        var rtx4060 = Nvidia("NVIDIA GeForce RTX 4060", "gpu-nvidia/1", hotSpot: true);
        var radeon9070 = Radeon("AMD Radeon RX 9070 XT", "gpu-amd/0", board: true);
        var radeon7900 = Radeon("AMD Radeon RX 7900 XTX", "gpu-amd/0");
        var graphics = Integrated("AMD Radeon(TM) Graphics");
        var arcB580 = new SimulatedDevice("GpuIntel", "Intel(R) Arc(TM) B580 Graphics", "gpu-intel/0",
        [
            ("Load", "GPU Core"), ("Load", "GPU Media Engine"), ("Temperature", "GPU Core"), ("Temperature", "GPU Memory"), ("Clock", "GPU Core"), ("Clock", "GPU Memory"),
            ("Power", "GPU Power"), ("Power", "GPU TBP"), ("Data", "GPU Memory Dedicated"), ("Data", "GPU Memory Total"), ("Fan", "GPU Fan"),
        ]);

        return
        [
            new("285K, RTX 5090", ultra285, rtx5090, samsung),
            new("245K, RTX 5070 Ti", Processor("Intel Core Ultra 5 245K", true, ("P", 6, 1), ("E", 8, 1)), Nvidia("NVIDIA GeForce RTX 5070 Ti", "gpu-nvidia/0"), western),
            new("14900K, RTX 4060, UHD 770", Processor("Intel Core i9-14900K", true, ("P", 8, 2), ("E", 16, 1)), rtx4060,
                new SimulatedDevice("GpuIntel", "Intel(R) UHD Graphics 770", "gpu-intel/1", [("Load", "GPU Core"), ("Data", "D3D Shared Memory Used")]), samsung),
            new("13600K, RX 9070 XT", Processor("Intel Core i5-13600K", true, ("P", 6, 2), ("E", 8, 1)), radeon9070, western),
            new("12400, Arc B580", Processor("Intel Core i5-12400", true, (null, 6, 2)), arcB580, crucial),
            new("155H, Arc Graphics", Processor("Intel Core Ultra 7 155H", true, ("P", 6, 2), ("E", 8, 1), ("LPE", 2, 1)),
                new SimulatedDevice("GpuIntel", "Intel(R) Arc(TM) Graphics", "gpu-intel/0",
                    [("Load", "GPU Core"), ("Temperature", "GPU Core"), ("Clock", "GPU Core"), ("Power", "GPU Power"), ("Data", "D3D Shared Memory Used")]), samsung),
            new("9800X3D, RTX 5090", ryzen9800, rtx5090, graphics, samsung),
            new("9950X3D, RX 7900 XTX", ryzen9950, radeon7900, graphics, crucial),
            new("7600X, RX 9070 XT", Processor("AMD Ryzen 5 7600X", false, (null, 6, 2)), radeon9070, graphics, western),
            new("HX 370, RTX 4060 Laptop", Processor("AMD Ryzen AI 9 HX 370 w/ Radeon 890M", false, ("P", 4, 2), ("D", 8, 2)),
                Nvidia("NVIDIA GeForce RTX 4060 Laptop GPU", "gpu-nvidia/0", hotSpot: true), Integrated("AMD Radeon 890M"), samsung),
            new("285K, RTX 5090 and RTX 4060", ultra285, rtx5090, rtx4060, crucial),
            new("9800X3D, Arc B580", ryzen9800, arcB580, graphics, western),
            new("9950X3D, two RX 7900 XTX", ryzen9950, radeon7900, radeon7900 with { Root = "gpu-amd/1" }, crucial),
        ];
    }
}
