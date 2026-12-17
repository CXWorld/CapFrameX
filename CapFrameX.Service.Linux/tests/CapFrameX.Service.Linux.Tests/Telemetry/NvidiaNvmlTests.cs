using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// An NVIDIA card on NVIDIA's own driver, read through NVML: what is listed, what the readings
/// are, and above all when the library is asked and when it is left alone.
/// </summary>
public sealed class NvidiaNvmlTests
{
    private const string Card = "/gpu-nvidia/0000-01-00.0";
    private const string RuntimeStatus = Machines.GeForceCard + "/power/runtime_status";
    private const string RuntimeControl = Machines.GeForceCard + "/power/control";
    private const string SuspendedTime = Machines.GeForceCard + "/power/runtime_suspended_time";

    private static readonly TimeSpan Quarter = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task A_desktop_card_is_listed_with_what_nvml_says_it_has()
    {
        var nvml = new FakeNvml();
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                $"{Card}/temperature/0 | GPU Core | temperature | °C | gpu.temp | logged",
                $"{Card}/load/0 | GPU Core | load | % | gpu.load | logged",
                $"{Card}/load/1 | GPU Memory Controller | load | % | - | -",
                $"{Card}/load/2 | GPU Video Engine | load | % | - | -",
                $"{Card}/load/3 | GPU Memory | load | % | - | -",
                $"{Card}/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                $"{Card}/clock/1 | GPU Memory | clock | MHz | - | -",
                $"{Card}/power/0 | GPU Power | power | W | gpu.power | logged",
                $"{Card}/control/0 | GPU Fan | control | % | - | -",
                $"{Card}/control/1 | GPU Fan #2 | control | % | - | -",
                $"{Card}/data/0 | GPU Memory Dedicated | data | GB | gpu.vram.used | logged",
                $"{Card}/data/1 | GPU Memory Total | data | GB | gpu.vram.total | -",
                $"{Card}/data/2 | GPU Memory Free | data | GB | - | -",
                $"{Card}/factor/0 | GPU Power Limit | factor |  | - | logged",
                $"{Card}/factor/1 | GPU Thermal Limit | factor |  | - | -",
            ];

        Assert.Equal(expected, sensors.Where(sensor => sensor.HardwareId == Card).Select(Catalogue.Line));
        Assert.All(sensors.Where(sensor => sensor.HardwareId == Card), sensor => Assert.Equal("NVIDIA GeForce RTX 3080", sensor.HardwareName));

        var card = Assert.Single(source.Readers, reader => reader.Reader == "gpu");

        Assert.True(card.Availability.IsAvailable);
        Assert.Equal("Linux 6.11.5 · hwmon, sysfs, procfs, NVML 595.104.02", source.Description);

        // The card is found at its PCI address, and the library is connected once.
        Assert.Equal(1, nvml.CallsOf(nameof(INvmlLibrary.Initialize)));
        Assert.Equal(1, nvml.CallsOf(nameof(INvmlLibrary.Device)));
    }

    [Fact]
    public async Task The_readings_are_nvml_s_in_the_catalogue_s_units()
    {
        var nvml = new FakeNvml();
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);
        var sensors = await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(sensors.Where(sensor => sensor.HardwareId == Card).Select(sensor => sensor.Id));

        Assert.Equal(61, values[$"{Card}/temperature/0"]);
        Assert.Equal(97, values[$"{Card}/load/0"]);
        Assert.Equal(41, values[$"{Card}/load/1"]);
        Assert.Equal(12, values[$"{Card}/load/2"]);
        Assert.Equal(60, values[$"{Card}/load/3"]);
        Assert.Equal(1905, values[$"{Card}/clock/0"]);
        Assert.Equal(9502, values[$"{Card}/clock/1"]);
        Assert.Equal(215.3, values[$"{Card}/power/0"]);
        Assert.Equal(45, values[$"{Card}/control/0"]);
        Assert.Equal(47, values[$"{Card}/control/1"]);
        Assert.Equal(6, values[$"{Card}/data/0"]);
        Assert.Equal(10, values[$"{Card}/data/1"]);
        Assert.Equal(4, values[$"{Card}/data/2"]);
        Assert.Equal(0, values[$"{Card}/factor/0"]);
        Assert.Equal(0, values[$"{Card}/factor/1"]);
    }

    [Theory]
    [InlineData(NvmlClockReasons.SoftwarePowerCap, 1, 0)]
    [InlineData(NvmlClockReasons.HardwarePowerBrakeSlowdown, 1, 0)]
    [InlineData(NvmlClockReasons.SoftwareThermalSlowdown, 0, 1)]
    [InlineData(NvmlClockReasons.HardwareThermalSlowdown, 0, 1)]
    [InlineData(NvmlClockReasons.SoftwarePowerCap | NvmlClockReasons.HardwareThermalSlowdown, 1, 1)]
    [InlineData(0x1UL, 0, 0)] // "GPU idle" is no limit.
    public async Task A_limit_reads_one_while_its_reason_holds_the_clocks_down(ulong reasons, double power, double thermal)
    {
        var nvml = new FakeNvml { Reasons = reasons };
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync([$"{Card}/factor/0", $"{Card}/factor/1"]);

        Assert.Equal(power, values[$"{Card}/factor/0"]);
        Assert.Equal(thermal, values[$"{Card}/factor/1"]);

        // Both come from one answer.
        Assert.Equal(2, nvml.CallsOf(nameof(INvmlLibrary.ClockReasons)));
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("suspending")]
    [InlineData("resuming")]
    public async Task A_sleeping_card_is_listed_and_never_asked(string status)
    {
        var nvml = new FakeNvml();
        var machine = Laptop(status);
        await using var source = machine.CreateSource(nvml);

        var sensors = await source.GetSensorsAsync();
        var card = sensors.Where(sensor => sensor.HardwareId == Card).ToArray();

        // What every card answers, without a fan: nobody could ask this one.
        Assert.Equal(13, card.Length);
        Assert.DoesNotContain(card, sensor => sensor.Type == "control");
        Assert.True(Assert.Single(source.Readers, reader => reader.Reader == "gpu").Availability.IsAvailable);
        Assert.Equal("Linux 6.11.5 · hwmon, sysfs, procfs, NVML", source.Description);

        for (var read = 0; read < 8; read++)
        {
            var values = await source.ReadAsync([.. card.Select(sensor => sensor.Id)]);

            Assert.All(values, sample => Assert.Null(sample.Value));
            machine.Time.Advance(Quarter);
        }

        // Connecting wakes a card as every query does: none of it happened.
        Assert.Equal(0, nvml.DriverCalls);
    }

    [Fact]
    public async Task A_card_that_comes_up_reports_power_and_load_two_seconds_later()
    {
        var nvml = new FakeNvml { Milliwatts = 749_773, LimitMilliwatts = 0 };
        var machine = Laptop("suspended");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        string[] ids = [$"{Card}/temperature/0", $"{Card}/clock/0", $"{Card}/power/0", $"{Card}/load/0", $"{Card}/load/1"];

        Assert.All(await source.ReadAsync(ids), sample => Assert.Null(sample.Value));

        // A game starts on the card.
        machine.Attribute(RuntimeStatus, "active");

        var first = await source.ReadByIdAsync(ids);

        Assert.Equal(61, first[$"{Card}/temperature/0"]);
        Assert.Equal(1905, first[$"{Card}/clock/0"]);
        Assert.Null(first[$"{Card}/power/0"]);
        Assert.Null(first[$"{Card}/load/0"]);
        Assert.Null(first[$"{Card}/load/1"]);

        machine.Time.Advance(TimeSpan.FromMilliseconds(1900));
        Assert.Null((await source.ReadByIdAsync(ids))[$"{Card}/power/0"]);

        nvml.Milliwatts = 58_400;
        machine.Time.Advance(TimeSpan.FromMilliseconds(100));

        var settled = await source.ReadByIdAsync(ids);

        Assert.Equal(58.4, settled[$"{Card}/power/0"]);
        Assert.Equal(97, settled[$"{Card}/load/0"]);
        Assert.Equal(41, settled[$"{Card}/load/1"]);
        Assert.Equal(1, nvml.CallsOf(nameof(INvmlLibrary.Initialize)));
    }

    [Fact]
    public async Task A_card_found_awake_long_after_it_woke_reports_power_and_load_at_the_first_read()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("suspended").Attribute(SuspendedTime, "1000");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        // Nothing reads the card for a minute; a game wakes it 30 s in, and a capture starts.
        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(RuntimeStatus, "active").Attribute(SuspendedTime, "31000");

        var values = await source.ReadByIdAsync([$"{Card}/power/0", $"{Card}/load/0", $"{Card}/load/1"]);

        Assert.Equal(215.3, values[$"{Card}/power/0"]);
        Assert.Equal(97, values[$"{Card}/load/0"]);
        Assert.Equal(41, values[$"{Card}/load/1"]);
    }

    [Fact]
    public async Task A_card_whose_resume_began_three_seconds_before_the_first_read_settles_one_more_second()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("suspended").Attribute(SuspendedTime, "1000");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        // Suspended for 57 of the 60 s: the resume began 3 s ago and took up to 2 s of them.
        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(RuntimeStatus, "active").Attribute(SuspendedTime, "58000");

        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromMilliseconds(900));
        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));
    }

    [Fact]
    public async Task A_card_that_woke_twice_since_the_last_read_settles_from_its_second_wake()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("suspended").Attribute(SuspendedTime, "1000");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        // A minute without a read: asleep for 25 s, up from then to 52 s, asleep again, and its
        // resume began 3 s ago. The kernel's count only says the card was suspended for 30 s of the
        // minute, which a single wake 30 s ago would give too; NVML's samples show the sleep as a
        // gap, and their last run began 1 s ago.
        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(RuntimeStatus, "active").Attribute(SuspendedTime, "31000");
        nvml.SampleTimes = Samples(machine, (33, 14), (1, 0));

        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));
        Assert.Null(await source.ReadOneAsync($"{Card}/load/0"));

        machine.Time.Advance(TimeSpan.FromMilliseconds(900));
        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));
        Assert.Equal(97, await source.ReadOneAsync($"{Card}/load/0"));

        // Asked once for the wake.
        Assert.Equal(1, nvml.CallsOf(nameof(INvmlLibrary.UtilizationSampleTimes)));
    }

    [Fact]
    public async Task Without_the_kernel_s_count_the_samples_alone_tell_a_card_up_for_a_while()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("suspended");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(RuntimeStatus, "active");
        nvml.SampleTimes = Samples(machine, (14, 0));

        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));
    }

    [Fact]
    public async Task Samples_that_stopped_a_while_ago_tell_nothing()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("suspended");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        // The last run ended 5 s ago: an earlier wake's, for all the reader can tell.
        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(RuntimeStatus, "active");
        nvml.SampleTimes = Samples(machine, (20, 5));

        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromMilliseconds(1900));
        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));
    }

    [Fact]
    public async Task Samples_are_not_trusted_beyond_the_kernel_s_count()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("suspended").Attribute(SuspendedTime, "1000");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        // The count says the resume began 3 s ago, so the card has been up about a second; a run
        // of samples without the gap a sleep leaves does not make that longer.
        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(RuntimeStatus, "active").Attribute(SuspendedTime, "58000");
        nvml.SampleTimes = Samples(machine, (14, 0));

        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));
    }

    [Fact]
    public async Task A_card_that_slept_and_woke_between_two_reads_settles_again()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("active").Attribute(SuspendedTime, "1000");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        machine.Time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));

        // No read for a minute: the card slept for 58.5 s of it and is awake again.
        machine.Time.Advance(TimeSpan.FromSeconds(60));
        machine.Attribute(SuspendedTime, "59500");

        Assert.Null(await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));
    }

    [Fact]
    public async Task A_card_that_stayed_awake_between_two_reads_does_not_settle_again()
    {
        var machine = Laptop("active").Attribute(SuspendedTime, "1000");
        await using var source = machine.CreateSource(new FakeNvml());
        await source.GetSensorsAsync();

        machine.Time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));

        machine.Time.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(215.3, await source.ReadOneAsync($"{Card}/power/0"));
    }

    [Fact]
    public async Task A_card_that_falls_asleep_is_left_alone_at_once()
    {
        var nvml = new FakeNvml();
        var machine = Laptop("active");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        machine.Time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(61, await source.ReadOneAsync($"{Card}/temperature/0"));

        machine.Attribute(RuntimeStatus, "suspended");

        var asked = nvml.DriverCalls;

        machine.Time.Advance(Quarter);
        Assert.Null(await source.ReadOneAsync($"{Card}/temperature/0"));
        Assert.Null(await source.ReadOneAsync($"{Card}/data/0"));
        Assert.Equal(asked, nvml.DriverCalls);
    }

    [Fact]
    public async Task The_memory_of_an_idle_card_that_may_sleep_is_asked_once_a_minute()
    {
        var nvml = new FakeNvml { GpuLoad = 0 };
        var machine = Laptop("active");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        machine.Time.Advance(TimeSpan.FromSeconds(3));

        var before = nvml.CallsOf(nameof(INvmlLibrary.Memory));

        // Polling the memory is what keeps a card awake that nothing uses.
        for (var read = 0; read < 20; read++)
        {
            Assert.Equal(6, await source.ReadOneAsync($"{Card}/data/0"));
            machine.Time.Advance(Quarter);
        }

        Assert.Equal(before + 1, nvml.CallsOf(nameof(INvmlLibrary.Memory)));

        nvml.UsedBytes = 7UL * 1024 * 1024 * 1024;
        machine.Time.Advance(TimeSpan.FromSeconds(55));

        Assert.Equal(7, await source.ReadOneAsync($"{Card}/data/0"));
        Assert.Equal(before + 2, nvml.CallsOf(nameof(INvmlLibrary.Memory)));

        // Under load the card is awake anyway, and the memory is read with everything else.
        nvml.GpuLoad = 80;

        for (var read = 0; read < 4; read++)
        {
            machine.Time.Advance(Quarter);
            await source.ReadOneAsync($"{Card}/data/0");
        }

        Assert.Equal(before + 6, nvml.CallsOf(nameof(INvmlLibrary.Memory)));
    }

    [Fact]
    public async Task The_memory_of_a_card_that_never_sleeps_is_asked_with_every_read()
    {
        var nvml = new FakeNvml { GpuLoad = 0 };
        var machine = Laptop("active", control: "on");
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        var before = nvml.CallsOf(nameof(INvmlLibrary.Memory));

        for (var read = 0; read < 5; read++)
        {
            await source.ReadByIdAsync([$"{Card}/data/0", $"{Card}/data/1", $"{Card}/data/2", $"{Card}/load/3"]);
            machine.Time.Advance(Quarter);
        }

        // Four sensors, one question per read.
        Assert.Equal(before + 5, nvml.CallsOf(nameof(INvmlLibrary.Memory)));
    }

    [Theory]
    [InlineData(749_773u, 62_678u, null)]
    [InlineData(300_000u, 62_678u, 300d)]
    [InlineData(749_773u, 0u, 749.773)]
    public async Task A_power_far_beyond_the_limit_in_force_is_not_reported(uint milliwatts, uint limit, double? expected)
    {
        var nvml = new FakeNvml { Milliwatts = milliwatts, LimitMilliwatts = limit };
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);
        await source.GetSensorsAsync();

        Assert.Equal(expected, await source.ReadOneAsync($"{Card}/power/0"));
    }

    [Fact]
    public async Task What_a_card_does_not_have_is_not_listed()
    {
        var nvml = new FakeNvml { PowerStatus = NvmlStatus.NotSupported, Fans = [] };
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);

        var card = (await source.GetSensorsAsync()).Where(sensor => sensor.HardwareId == Card).ToArray();

        Assert.DoesNotContain(card, sensor => sensor.Type is "power" or "control");
        Assert.Contains(card, sensor => sensor is { Type: "temperature", Name: "GPU Core" });
    }

    [Fact]
    public async Task Without_the_library_the_card_has_no_sensors_and_the_reason_names_it()
    {
        var nvml = new FakeNvml { LoadFailure = "libnvidia-ml.so.1 was not found" };
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.HardwareId == Card);

        var card = Assert.Single(source.Readers, reader => reader.Reader == "gpu");

        Assert.False(card.Availability.IsAvailable);
        Assert.Equal(
            "NVIDIA GeForce RTX 3080 runs on NVIDIA's own driver, which publishes temperature, load, power and memory use "
            + "only through its library NVML and not through the kernel, and that library cannot be used here: "
            + "libnvidia-ml.so.1 was not found. So the card has no sensors.",
            card.Availability.Reason);
        Assert.Equal("Linux 6.11.5 · no sensors for NVIDIA GeForce RTX 3080 (needs NVML)", source.Description);
        Assert.Equal(0, nvml.DriverCalls);
    }

    [Fact]
    public async Task A_library_that_appears_later_is_found_by_the_next_discovery()
    {
        var nvml = new FakeNvml { LoadFailure = "libnvidia-ml.so.1 was not found" };
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.HardwareId == Card);

        nvml.LoadFailure = null;

        Assert.Contains(await source.GetSensorsAsync(), sensor => sensor.HardwareId == Card);
    }

    [Fact]
    public async Task A_driver_nvml_cannot_reach_is_the_reason_and_is_tried_again_later()
    {
        var nvml = new FakeNvml { InitializeStatus = 9 };
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource(nvml);

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.HardwareId == Card);
        Assert.Equal(
            "NVIDIA GeForce RTX 3080 has no sensors here: NVML cannot connect to NVIDIA's driver: Driver Not Loaded.",
            Assert.Single(source.Readers, reader => reader.Reader == "gpu").Availability.Reason);

        // Not with every discovery: a connection that failed is left alone for ten seconds.
        nvml.InitializeStatus = NvmlStatus.Success;
        machine.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.HardwareId == Card);
        Assert.Equal(1, nvml.CallsOf(nameof(INvmlLibrary.Initialize)));

        machine.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Contains(await source.GetSensorsAsync(), sensor => sensor.HardwareId == Card);
        Assert.Equal(2, nvml.CallsOf(nameof(INvmlLibrary.Initialize)));
    }

    [Fact]
    public async Task A_card_nvml_does_not_know_has_no_sensors_and_the_reason_names_its_address()
    {
        var nvml = new FakeNvml { Address = "0000:0a:00.0" };
        await using var source = Machines.NvidiaDesktop().CreateSource(nvml);

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.HardwareId == Card);
        Assert.Equal(
            "NVIDIA GeForce RTX 3080 has no sensors here: NVML does not know the card at 0000:01:00.0: Not Found.",
            Assert.Single(source.Readers, reader => reader.Reader == "gpu").Availability.Reason);
    }

    [Fact]
    public async Task A_lost_connection_is_made_anew_by_the_next_read()
    {
        var nvml = new FakeNvml();
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        Assert.Equal(61, await source.ReadOneAsync($"{Card}/temperature/0"));

        // The driver was reloaded under the service.
        nvml.QueryStatus = NvmlStatus.Uninitialized;
        machine.Time.Advance(Quarter);

        Assert.Null(await source.ReadOneAsync($"{Card}/temperature/0"));
        Assert.Equal(1, nvml.CallsOf(nameof(INvmlLibrary.Shutdown)));

        nvml.QueryStatus = null;
        machine.Time.Advance(Quarter);

        Assert.Equal(61, await source.ReadOneAsync($"{Card}/temperature/0"));
        Assert.Equal(2, nvml.CallsOf(nameof(INvmlLibrary.Initialize)));
        Assert.Equal(2, nvml.CallsOf(nameof(INvmlLibrary.Device)));
    }

    [Fact]
    public async Task Only_the_requested_readings_are_asked()
    {
        var nvml = new FakeNvml();
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource(nvml);
        await source.GetSensorsAsync();

        var asked = new Dictionary<string, int>(nvml.Calls, StringComparer.Ordinal);

        await source.ReadAsync([$"{Card}/temperature/0"]);

        Assert.Equal(asked[nameof(INvmlLibrary.Temperature)] + 1, nvml.CallsOf(nameof(INvmlLibrary.Temperature)));
        Assert.Equal(asked[nameof(INvmlLibrary.PowerUsage)], nvml.CallsOf(nameof(INvmlLibrary.PowerUsage)));
        Assert.Equal(asked[nameof(INvmlLibrary.Memory)], nvml.CallsOf(nameof(INvmlLibrary.Memory)));
        Assert.Equal(asked[nameof(INvmlLibrary.Utilization)], nvml.CallsOf(nameof(INvmlLibrary.Utilization)));
    }

    [Fact]
    public async Task Disposing_disconnects_an_awake_card_and_leaves_a_sleeping_one_asleep()
    {
        var awake = new FakeNvml();

        await using (var source = Machines.NvidiaDesktop().CreateSource(awake))
        {
            await source.GetSensorsAsync();
            await source.ReadAsync([$"{Card}/temperature/0"]);
        }

        Assert.Equal(1, awake.CallsOf(nameof(INvmlLibrary.Shutdown)));
        Assert.True(awake.IsDisposed);

        var asleep = new FakeNvml();
        var machine = Laptop("active");

        await using (var source = machine.CreateSource(asleep))
        {
            await source.GetSensorsAsync();
            await source.ReadAsync([$"{Card}/temperature/0"]);

            machine.Attribute(RuntimeStatus, "suspended");
            machine.Time.Advance(Quarter);
            await source.ReadAsync([$"{Card}/temperature/0"]);
        }

        // Disconnecting is a call into the driver too.
        Assert.Equal(0, asleep.CallsOf(nameof(INvmlLibrary.Shutdown)));
        Assert.True(asleep.IsDisposed);
    }

    /// <summary>
    /// Load samples as NVML keeps them: one every 200 ms over each run, given in seconds before now,
    /// as microseconds since the Unix epoch, oldest first.
    /// </summary>
    private static ulong[] Samples(LinuxMachine machine, params (double From, double To)[] runs)
    {
        var now = (ulong)((machine.Time.GetUtcNow() - DateTimeOffset.UnixEpoch).Ticks / 10);

        return
        [
            .. runs
                .SelectMany(run => Enumerable.Range(0, (int)Math.Round((run.From - run.To) / 0.2) + 1).Select(step => run.From - (step * 0.2)))
                .Select(ago => now - (ulong)Math.Round(ago * 1_000_000))
                .Order(),
        ];
    }

    /// <summary>The desktop's card as a laptop has it: with runtime power management the kernel reports.</summary>
    private static LinuxMachine Laptop(string status, string control = "auto") =>
        Machines.NvidiaDesktop()
            .Attribute(RuntimeStatus, status)
            .Attribute(RuntimeControl, control);
}
