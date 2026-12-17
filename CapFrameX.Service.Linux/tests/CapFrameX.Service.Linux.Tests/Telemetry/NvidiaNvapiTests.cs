using CapFrameX.Service.Linux.Telemetry;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// NVAPI beside NVML for an NVIDIA card: what it adds, what a card or a machine without it lacks,
/// and above all when it is asked and when it is left alone - every NVAPI reading kept a card
/// awake that NVML's let sleep.
/// </summary>
public sealed class NvidiaNvapiTests
{
    private const string Card = "/gpu-nvidia/0000-01-00.0";
    private const string RuntimeStatus = Machines.GeForceCard + "/power/runtime_status";
    private const string RuntimeControl = Machines.GeForceCard + "/power/control";
    private const string SuspendedTime = Machines.GeForceCard + "/power/runtime_suspended_time";

    private const string HotSpot = $"{Card}/temperature/1";
    private const string Voltage = $"{Card}/voltage/0";
    private const string Bus = $"{Card}/load/4";
    private const string VoltageLimit = $"{Card}/factor/2";

    // In the catalogue's order.
    private static readonly string[] NvapiIds = [HotSpot, Bus, Voltage, VoltageLimit];
    private static readonly TimeSpan Quarter = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task A_desktop_card_gets_nvapi_s_sensors_beside_nvml_s()
    {
        var nvapi = new FakeNvapi();
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), nvapi);

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                $"{Card}/temperature/0 | GPU Core | temperature | °C | gpu.temp | logged",
                $"{Card}/temperature/1 | GPU Hot Spot | temperature | °C | gpu.temp.hotspot | -",
                $"{Card}/load/0 | GPU Core | load | % | gpu.load | logged",
                $"{Card}/load/1 | GPU Memory Controller | load | % | - | -",
                $"{Card}/load/2 | GPU Video Engine | load | % | - | -",
                $"{Card}/load/3 | GPU Memory | load | % | - | -",
                $"{Card}/load/4 | GPU Bus | load | % | - | -",
                $"{Card}/load/5 | GPU Power | load | % | - | -",
                $"{Card}/load/6 | GPU Board Power | load | % | - | -",
                $"{Card}/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                $"{Card}/clock/1 | GPU Memory | clock | MHz | - | -",
                $"{Card}/power/0 | GPU Power | power | W | gpu.power | logged",
                $"{Card}/voltage/0 | GPU Voltage | voltage | V | - | -",
                $"{Card}/fan/0 | GPU Fan 1 | fan | RPM | - | -",
                $"{Card}/fan/1 | GPU Fan 2 | fan | RPM | - | -",
                $"{Card}/control/0 | GPU Fan | control | % | - | -",
                $"{Card}/control/1 | GPU Fan #2 | control | % | - | -",
                $"{Card}/data/0 | GPU Memory Dedicated | data | GB | gpu.vram.used | logged",
                $"{Card}/data/1 | GPU Memory Total | data | GB | gpu.vram.total | -",
                $"{Card}/data/2 | GPU Memory Free | data | GB | - | -",
                $"{Card}/factor/0 | GPU Power Limit | factor |  | - | logged",
                $"{Card}/factor/1 | GPU Thermal Limit | factor |  | - | -",
                $"{Card}/factor/2 | GPU Voltage Limit | factor |  | - | -",
            ];

        Assert.Equal(expected, sensors.Where(sensor => sensor.HardwareId == Card).Select(Catalogue.Line));

        // The card's own status is NVML's, NVAPI's is apart; the source line is unchanged.
        Assert.True(Assert.Single(source.Readers, reader => reader.Reader == TelemetryReaders.Gpu).Availability.IsAvailable);
        var nvapiStatus = Assert.Single(source.Readers, reader => reader.Reader == TelemetryReaders.GpuNvapi);

        Assert.Equal(("NVIDIA GeForce RTX 3080", Card), (nvapiStatus.Subject, nvapiStatus.HardwareId));
        Assert.True(nvapiStatus.Availability.IsAvailable);
        Assert.Equal("Linux 6.11.5 · hwmon, sysfs, procfs, NVML 595.104.02", source.Description);

        // Connected once, and the GPU found by the card's bus.
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.PhysicalGpus)));
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.BusId)));
    }

    [Fact]
    public async Task The_readings_are_nvapi_s_in_the_catalogue_s_units()
    {
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), new FakeNvapi());
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(
            [HotSpot, Voltage, Bus, $"{Card}/load/5", $"{Card}/load/6", $"{Card}/fan/0", $"{Card}/fan/1", VoltageLimit, $"{Card}/temperature/0"]);

        Assert.Equal(72.5, values[HotSpot]);
        Assert.Equal(1.08125, values[Voltage]);
        Assert.Equal(41, values[Bus]);
        Assert.Equal(87.5, values[$"{Card}/load/5"]);
        Assert.Equal(91.25, values[$"{Card}/load/6"]);
        Assert.Equal(1650, values[$"{Card}/fan/0"]);
        Assert.Equal(1702, values[$"{Card}/fan/1"]);
        Assert.Equal(1, values[VoltageLimit]);

        // NVML stays the source of the core's temperature.
        Assert.Equal(61, values[$"{Card}/temperature/0"]);
    }

    [Theory]
    [InlineData(NvapiPerformanceLimits.Voltage, 1)]
    [InlineData(NvapiPerformanceLimits.Voltage | NvapiPerformanceLimits.Power, 1)]
    [InlineData(NvapiPerformanceLimits.Power | NvapiPerformanceLimits.Temperature, 0)]
    [InlineData(0x10u, 0)] // What the test machine's idle card read; the Windows reader names no such bit.
    public async Task The_voltage_limit_reads_one_while_the_performance_status_names_it(uint limits, double expected)
    {
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), new FakeNvapi { Limits = limits });
        await source.GetSensorsAsync();

        Assert.Equal(expected, await source.ReadOneAsync(VoltageLimit));
    }

    [Theory]
    [InlineData(1, "GPU Fan")]
    [InlineData(3, "GPU Fan 1|GPU Fan 2|GPU Fan 3")]
    public async Task Fans_are_named_as_the_windows_reader_names_them(int coolers, string names)
    {
        var nvapi = new FakeNvapi { Coolers = [.. Enumerable.Range(1, coolers).Select(id => ((uint)id, 1500u + (uint)id))] };
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), nvapi);

        var fans = (await source.GetSensorsAsync()).Where(sensor => sensor.HardwareId == Card && sensor.Type == "fan").ToArray();

        Assert.Equal(names.Split('|'), fans.Select(fan => fan.Name));
        Assert.Equal(1501, await source.ReadOneAsync($"{Card}/fan/0"));
    }

    [Fact]
    public async Task A_card_without_coolers_reads_its_tachometer()
    {
        var nvapi = new FakeNvapi { CoolersStatus = NvapiStatus.NotSupported, TachometerStatus = NvapiStatus.Ok, TachometerRpm = 1320 };
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), nvapi);

        var fan = Assert.Single(await source.GetSensorsAsync(), sensor => sensor.HardwareId == Card && sensor.Type == "fan");

        Assert.Equal(("GPU Fan", $"{Card}/fan/0"), (fan.Name, fan.Id));
        Assert.Equal(1320, await source.ReadOneAsync(fan.Id));
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("suspending")]
    [InlineData("resuming")]
    public async Task A_sleeping_card_is_listed_with_the_usual_readings_and_never_asked(string status)
    {
        var nvml = new FakeNvml();
        var nvapi = new FakeNvapi();
        var machine = Laptop(status);
        await using var source = machine.CreateSource(nvml, nvapi);

        var card = (await source.GetSensorsAsync()).Where(sensor => sensor.HardwareId == Card).ToArray();

        // What the cards the Windows reader reads answer: no fan and no power topology, which a
        // laptop's card - the one that sleeps - does not have.
        Assert.Equal(NvapiIds, card.Where(sensor => NvapiIds.Contains(sensor.Id)).Select(sensor => sensor.Id));
        Assert.DoesNotContain(card, sensor => sensor.Type == "fan" || sensor.Id is $"{Card}/load/5" or $"{Card}/load/6");

        for (var read = 0; read < 8; read++)
        {
            Assert.All(await source.ReadAsync([.. card.Select(sensor => sensor.Id)]), sample => Assert.Null(sample.Value));
            machine.Time.Advance(Quarter);
        }

        // Connecting wakes a card, as every call does: none of it happened.
        Assert.Equal(0, nvapi.DriverCalls);
        Assert.Equal(0, nvml.DriverCalls);
    }

    [Fact]
    public async Task An_idle_card_that_may_sleep_is_not_asked()
    {
        var nvml = new FakeNvml { GpuLoad = 0 };
        var nvapi = new FakeNvapi();
        var machine = Laptop("active");
        await using var source = machine.CreateSource(nvml, nvapi);
        await source.GetSensorsAsync();

        // Discovery found it awake and asked once what it has.
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.CurrentVoltage)));
        var asked = nvapi.DriverCalls;

        for (var read = 0; read < 40; read++)
        {
            machine.Time.Advance(Quarter);
            Assert.All(await source.ReadAsync(NvapiIds), sample => Assert.Null(sample.Value));
        }

        // Asked four times a second, every NVAPI reading kept such a card awake.
        Assert.Equal(asked, nvapi.DriverCalls);
    }

    [Fact]
    public async Task A_working_card_is_asked_and_left_alone_five_seconds_after_its_load_has_gone()
    {
        var nvml = new FakeNvml { GpuLoad = 0 };
        var nvapi = new FakeNvapi();
        var machine = Laptop("suspended");
        await using var source = machine.CreateSource(nvml, nvapi);
        await source.GetSensorsAsync();

        // A game starts on the card; for two seconds the card settles and NVML reports no load.
        machine.Attribute(RuntimeStatus, "active");
        nvml.GpuLoad = 95;

        Assert.All(await source.ReadAsync(NvapiIds), sample => Assert.Null(sample.Value));
        Assert.Equal(0, nvapi.DriverCalls);

        machine.Time.Advance(TimeSpan.FromSeconds(2));

        var working = await source.ReadByIdAsync(NvapiIds);

        Assert.Equal(72.5, working[HotSpot]);
        Assert.Equal(1.08125, working[Voltage]);
        Assert.Equal(41, working[Bus]);
        Assert.Equal(1, working[VoltageLimit]);
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));

        // The game ends: five more seconds of readings, then none.
        nvml.GpuLoad = 0;
        var readings = 0;

        for (var read = 0; read < 40; read++)
        {
            machine.Time.Advance(Quarter);

            if ((await source.ReadOneAsync(Voltage)) is not null)
            {
                readings++;
            }
        }

        // Worked until 2.0 s: the reads at 2.25 to 6.75 s ask, those from 7.0 s on do not.
        Assert.Equal(19, readings);
        Assert.Equal(1 + 1 + 19, nvapi.CallsOf(nameof(INvapiLibrary.CurrentVoltage)));
    }

    [Fact]
    public async Task A_card_that_has_been_working_for_a_while_is_asked_at_the_first_read()
    {
        var nvapi = new FakeNvapi();
        var machine = Laptop("suspended").Attribute(SuspendedTime, "1000");
        await using var source = machine.CreateSource(new FakeNvml(), nvapi);
        await source.GetSensorsAsync();

        // Nothing reads the card while a game wakes it; 30 s later a capture starts.
        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(RuntimeStatus, "active").Attribute(SuspendedTime, "31000");

        var values = await source.ReadByIdAsync(NvapiIds);

        Assert.Equal(72.5, values[HotSpot]);
        Assert.Equal(1.08125, values[Voltage]);
        Assert.Equal(41, values[Bus]);
        Assert.Equal(1, values[VoltageLimit]);
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));
    }

    [Fact]
    public async Task A_card_that_never_sleeps_is_asked_whenever_its_sensors_are()
    {
        var nvapi = new FakeNvapi();
        var machine = Laptop("active", control: "on");
        await using var source = machine.CreateSource(new FakeNvml { GpuLoad = 0 }, nvapi);
        await source.GetSensorsAsync();

        for (var read = 0; read < 5; read++)
        {
            Assert.Equal(1.08125, await source.ReadOneAsync(Voltage));
            machine.Time.Advance(Quarter);
        }

        Assert.Equal(1 + 5, nvapi.CallsOf(nameof(INvapiLibrary.CurrentVoltage)));
    }

    [Fact]
    public async Task A_card_that_falls_asleep_is_left_alone_at_once()
    {
        var nvapi = new FakeNvapi();
        var machine = Laptop("active");
        await using var source = machine.CreateSource(new FakeNvml(), nvapi);
        await source.GetSensorsAsync();

        machine.Time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(72.5, await source.ReadOneAsync(HotSpot));

        machine.Attribute(RuntimeStatus, "suspended");
        var asked = nvapi.DriverCalls;

        machine.Time.Advance(Quarter);
        Assert.All(await source.ReadAsync(NvapiIds), sample => Assert.Null(sample.Value));
        Assert.Equal(asked, nvapi.DriverCalls);
    }

    [Fact]
    public async Task Without_the_library_the_card_is_listed_as_with_nvml_alone()
    {
        var withoutNvapi = await ListAsync(new FakeNvapi { LoadFailure = "libnvidia-api.so.1 was not found" });
        var nvmlAlone = Machines.NvidiaDesktop();

        await using var nvml = nvmlAlone.CreateSource(new FakeNvml());

        Assert.Equal((await nvml.GetSensorsAsync()).Select(Catalogue.Line), withoutNvapi.Sensors);
        Assert.Equal(nvml.Description, withoutNvapi.Description);

        var status = Assert.Single(withoutNvapi.Readers, reader => reader.Reader == TelemetryReaders.GpuNvapi);

        Assert.False(status.Availability.IsAvailable);
        Assert.Equal(
            "NVAPI, which reads what NVML does not report - the hot spot, the core voltage, the voltage limit, the bus load, "
            + "the fans' speed and the power topology - cannot be used here: libnvidia-api.so.1 was not found.",
            status.Availability.Reason);
        Assert.True(Assert.Single(withoutNvapi.Readers, reader => reader.Reader == TelemetryReaders.Gpu).Availability.IsAvailable);
    }

    [Fact]
    public async Task A_library_that_appears_later_is_found_by_the_next_discovery()
    {
        var nvapi = new FakeNvapi { LoadFailure = "libnvidia-api.so.1 was not found" };
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), nvapi);

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.Id == HotSpot);

        nvapi.LoadFailure = null;

        Assert.Contains(await source.GetSensorsAsync(), sensor => sensor.Id == HotSpot);
    }

    public static TheoryData<string, string[], string> AbsentInterfaces => new()
    {
        { nameof(FakeNvapi.ThermalStatus), [HotSpot], "GPU Hot Spot: NVAPI's thermal sensors answer \"not supported\"." },
        { nameof(FakeNvapi.VoltageStatus), [Voltage], "GPU Voltage: NVAPI's core voltage answers \"not supported\"." },
        { nameof(FakeNvapi.PerformanceStatus), [VoltageLimit], "GPU Voltage Limit: NVAPI's performance status answers \"not supported\"." },
        { nameof(FakeNvapi.UsagesStatus), [Bus], "GPU Bus: NVAPI's usages answer \"not supported\"." },
        { nameof(FakeNvapi.CoolersStatus), [$"{Card}/fan/0", $"{Card}/fan/1"], "GPU Fan: NVAPI's coolers answer \"not supported\" and its tachometer \"not supported\"." },
        { nameof(FakeNvapi.PowerStatus), [$"{Card}/load/5", $"{Card}/load/6"], "GPU Power, GPU Board Power: NVAPI's power topology answers \"not supported\"." },
    };

    [Theory]
    [MemberData(nameof(AbsentInterfaces))]
    public async Task An_interface_that_answers_not_supported_costs_its_sensors_and_nothing_else(string property, string[] lost, string reason)
    {
        var complete = await ListAsync(new FakeNvapi());

        var nvapi = new FakeNvapi();
        typeof(FakeNvapi).GetProperty(property)!.SetValue(nvapi, NvapiStatus.NotSupported);

        var partial = await ListAsync(nvapi);

        Assert.Equal(complete.Sensors.Where(line => !lost.Any(id => line.StartsWith(id + " ", StringComparison.Ordinal))), partial.Sensors);
        Assert.Equal(complete.Sensors.Length - lost.Length, partial.Sensors.Length);

        var missing = Assert.Single(partial.Readers, reader => reader.Reader == TelemetryReaders.GpuNvapi && !reader.Availability.IsAvailable);

        Assert.Equal(reason, $"{missing.Subject["NVIDIA GeForce RTX 3080 ".Length..]}: {missing.Availability.Reason}");
    }

    [Theory]
    [InlineData(NvapiStatus.NoImplementation)]
    [InlineData(NvapiStatus.IncompatibleStructVersion)]
    [InlineData(NvapiStatus.FunctionNotFound)]
    public async Task A_driver_that_answers_differently_loses_the_sensor(int status)
    {
        var listed = await ListAsync(new FakeNvapi { VoltageStatus = status });

        Assert.DoesNotContain(listed.Sensors, line => line.StartsWith(Voltage, StringComparison.Ordinal));
        Assert.Contains(listed.Sensors, line => line.StartsWith(HotSpot, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_bus_the_card_does_not_report_and_a_topology_without_entries_cost_their_sensors()
    {
        var listed = await ListAsync(new FakeNvapi { BusPresent = false, PowerEntries = [] });

        Assert.DoesNotContain(listed.Sensors, line => line.StartsWith(Bus, StringComparison.Ordinal) || line.Contains("Power | load", StringComparison.Ordinal));
        Assert.Contains(listed.Readers, reader => reader.Availability.Reason == "NVAPI reports no load for the bus interface.");
        Assert.Contains(listed.Readers, reader => reader.Availability.Reason == "NVAPI's power topology has no entry for this card.");
    }

    [Fact]
    public async Task A_card_with_one_thermal_sensor_has_no_hot_spot()
    {
        var listed = await ListAsync(new FakeNvapi { Temperatures = [61] });

        Assert.DoesNotContain(listed.Sensors, line => line.StartsWith(HotSpot, StringComparison.Ordinal));
        Assert.Contains(listed.Readers, reader => reader.Availability.Reason == "NVAPI reports one thermal sensor, and the hot spot is the second.");
    }

    [Fact]
    public async Task A_geforce_rtx_50_card_has_no_hot_spot_because_its_second_sensor_is_the_core()
    {
        var machine = Machines.NvidiaDesktop();
        machine.Text("/proc/driver/nvidia/gpus/0000:01:00.0/information", "Model: \t\t NVIDIA GeForce RTX 5090", "Bus Location: \t 0000:01:00.0");
        await using var source = machine.CreateSource(new FakeNvml(), new FakeNvapi());

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Id == HotSpot);
        Assert.Contains(sensors, sensor => sensor.Id == Voltage);
        Assert.Contains(source.Readers, reader => reader is { Reader: TelemetryReaders.GpuNvapi, Subject: "NVIDIA GeForce RTX 5090 GPU Hot Spot" });
    }

    [Fact]
    public async Task A_card_nvapi_does_not_know_by_its_bus_has_nvml_s_sensors_and_the_reason()
    {
        var listed = await ListAsync(new FakeNvapi { Bus = 2 });

        Assert.DoesNotContain(listed.Sensors, line => line.StartsWith(HotSpot, StringComparison.Ordinal));
        Assert.Contains(listed.Sensors, line => line.StartsWith($"{Card}/temperature/0", StringComparison.Ordinal));
        Assert.Equal(
            "NVAPI knows no GPU on the card's bus (0000:01:00.0).",
            Assert.Single(listed.Readers, reader => reader.Reader == TelemetryReaders.GpuNvapi).Availability.Reason);
    }

    [Fact]
    public async Task Two_gpus_on_one_bus_are_not_told_apart()
    {
        var listed = await ListAsync(new FakeNvapi { GpusOnBus = 2 });

        Assert.DoesNotContain(listed.Sensors, line => line.StartsWith(HotSpot, StringComparison.Ordinal));
        Assert.False(Assert.Single(listed.Readers, reader => reader.Reader == TelemetryReaders.GpuNvapi).Availability.IsAvailable);
    }

    [Fact]
    public async Task A_driver_nvapi_cannot_reach_costs_its_sensors_and_is_tried_again_ten_seconds_later()
    {
        var nvapi = new FakeNvapi { InitializeStatus = NvapiStatus.NvidiaDeviceNotFound };
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource(new FakeNvml(), nvapi);

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.Id == HotSpot);
        Assert.Equal(
            "NVAPI cannot connect to NVIDIA's driver: no NVIDIA device found.",
            Assert.Single(source.Readers, reader => reader.Reader == TelemetryReaders.GpuNvapi).Availability.Reason);

        nvapi.InitializeStatus = NvapiStatus.Ok;
        machine.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.Id == HotSpot);
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));

        machine.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Contains(await source.GetSensorsAsync(), sensor => sensor.Id == HotSpot);
        Assert.Equal(2, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));
    }

    [Theory]
    [InlineData(NvapiStatus.ApiNotInitialized)]
    [InlineData(NvapiStatus.HandleInvalidated)]
    [InlineData(NvapiStatus.NvidiaDeviceNotFound)]
    [InlineData(NvapiStatus.InvalidHandle)]
    public async Task A_lost_connection_is_given_up_and_made_anew_by_the_next_read(int lost)
    {
        var nvapi = new FakeNvapi();
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource(new FakeNvml(), nvapi);
        await source.GetSensorsAsync();

        Assert.Equal(72.5, await source.ReadOneAsync(HotSpot));

        // The driver was reloaded under the service.
        nvapi.QueryStatus = lost;
        machine.Time.Advance(Quarter);

        Assert.Null(await source.ReadOneAsync(HotSpot));
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.Unload)));

        nvapi.QueryStatus = null;
        machine.Time.Advance(Quarter);

        Assert.Equal(72.5, await source.ReadOneAsync(HotSpot));
        Assert.Equal(2, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));
        Assert.Equal(2, nvapi.CallsOf(nameof(INvapiLibrary.BusId)));

        // What the card has was asked once and is kept.
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.CurrentVoltage)));
    }

    [Fact]
    public async Task A_connection_lost_while_the_card_is_asked_what_it_has_is_made_anew_and_the_card_asked_again()
    {
        var nvapi = new FakeNvapi { QueryStatus = NvapiStatus.HandleInvalidated };
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource(new FakeNvml(), nvapi);

        // Nothing it answered is taken for what the card has: it is listed with the usual readings.
        var sensors = await source.GetSensorsAsync();

        Assert.Contains(sensors, sensor => sensor.Id == HotSpot);
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.Unload)));

        nvapi.QueryStatus = null;
        machine.Time.Advance(Quarter);

        Assert.Equal(1.08125, await source.ReadOneAsync(Voltage));
        Assert.Equal(2, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));
        Assert.Equal(1 + 2, nvapi.CallsOf(nameof(INvapiLibrary.CurrentVoltage)));
    }

    [Fact]
    public async Task A_failure_of_the_moment_costs_that_read_and_keeps_the_connection()
    {
        var nvapi = new FakeNvapi();
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource(new FakeNvml(), nvapi);
        await source.GetSensorsAsync();

        nvapi.VoltageStatus = NvapiStatus.Error;
        Assert.Null(await source.ReadOneAsync(Voltage));

        nvapi.VoltageStatus = NvapiStatus.Ok;
        machine.Time.Advance(Quarter);
        Assert.Equal(1.08125, await source.ReadOneAsync(Voltage));

        Assert.Equal(0, nvapi.CallsOf(nameof(INvapiLibrary.Unload)));
        Assert.Equal(1, nvapi.CallsOf(nameof(INvapiLibrary.Initialize)));
    }

    [Fact]
    public async Task Readings_of_one_read_share_one_call_and_only_the_requested_are_asked()
    {
        var nvapi = new FakeNvapi();
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), nvapi);
        await source.GetSensorsAsync();

        var asked = new Dictionary<string, int>(nvapi.Calls, StringComparer.Ordinal);

        await source.ReadAsync([HotSpot, $"{Card}/fan/0", $"{Card}/fan/1", $"{Card}/load/5", $"{Card}/load/6"]);

        Assert.Equal(asked[nameof(INvapiLibrary.ThermalSensors)] + 1, nvapi.CallsOf(nameof(INvapiLibrary.ThermalSensors)));
        Assert.Equal(asked[nameof(INvapiLibrary.FanCoolers)] + 1, nvapi.CallsOf(nameof(INvapiLibrary.FanCoolers)));
        Assert.Equal(asked[nameof(INvapiLibrary.PowerTopology)] + 1, nvapi.CallsOf(nameof(INvapiLibrary.PowerTopology)));
        Assert.Equal(asked[nameof(INvapiLibrary.CurrentVoltage)], nvapi.CallsOf(nameof(INvapiLibrary.CurrentVoltage)));
        Assert.Equal(asked[nameof(INvapiLibrary.Usages)], nvapi.CallsOf(nameof(INvapiLibrary.Usages)));
        Assert.Equal(asked[nameof(INvapiLibrary.PerformanceLimits)], nvapi.CallsOf(nameof(INvapiLibrary.PerformanceLimits)));
    }

    [Fact]
    public async Task The_thermal_sensors_are_found_bit_after_bit_as_on_windows()
    {
        var nvapi = new FakeNvapi();
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), nvapi);
        await source.GetSensorsAsync();

        // Nine sensors answer, the tenth bit is refused.
        Assert.Equal(10, nvapi.CallsOf(nameof(INvapiLibrary.ThermalSensors)));
    }

    [Fact]
    public async Task Disposing_unloads_nvapi_for_an_awake_card_and_leaves_a_sleeping_one_asleep()
    {
        var awake = new FakeNvapi();

        await using (var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), awake))
        {
            await source.GetSensorsAsync();
            await source.ReadAsync([HotSpot]);
        }

        Assert.Equal(1, awake.CallsOf(nameof(INvapiLibrary.Unload)));
        Assert.True(awake.IsDisposed);

        var asleep = new FakeNvapi();
        var machine = Laptop("active");

        await using (var source = machine.CreateSource(new FakeNvml(), asleep))
        {
            await source.GetSensorsAsync();
            machine.Time.Advance(TimeSpan.FromSeconds(3));
            await source.ReadAsync([HotSpot]);

            machine.Attribute(RuntimeStatus, "suspended");
            machine.Time.Advance(Quarter);
            await source.ReadAsync([HotSpot]);
        }

        // Unloading a sleeping card took two seconds and woke it.
        Assert.Equal(0, asleep.CallsOf(nameof(INvapiLibrary.Unload)));
        Assert.True(asleep.IsDisposed);
    }

    [Fact]
    public void The_structures_have_the_sizes_and_versions_the_windows_reader_uses()
    {
        Assert.Equal(168u | (2u << 16), NativeNvapi.ThermalSensorsVersion);
        Assert.Equal(76u | (1u << 16), NativeNvapi.VoltageVersion);
        Assert.Equal(1360u | (1u << 16), NativeNvapi.PerformanceStatusVersion);
        Assert.Equal(136u | (1u << 16), NativeNvapi.UsagesVersion);
        Assert.Equal(1704u | (1u << 16), NativeNvapi.FanCoolersVersion);
        Assert.Equal(72u | (1u << 16), NativeNvapi.PowerTopologyVersion);
    }

    /// <summary>The desktop's card as a laptop has it: with runtime power management the kernel reports.</summary>
    private static LinuxMachine Laptop(string status, string control = "auto") =>
        Machines.NvidiaDesktop()
            .Attribute(RuntimeStatus, status)
            .Attribute(RuntimeControl, control);

    private static async Task<(string[] Sensors, IReadOnlyList<TelemetryReaderStatus> Readers, string? Description)> ListAsync(FakeNvapi nvapi)
    {
        await using var source = Machines.NvidiaDesktop().CreateSource(new FakeNvml(), nvapi);
        var sensors = await source.GetSensorsAsync();

        return ([.. sensors.Select(Catalogue.Line)], source.Readers, source.Description);
    }
}
