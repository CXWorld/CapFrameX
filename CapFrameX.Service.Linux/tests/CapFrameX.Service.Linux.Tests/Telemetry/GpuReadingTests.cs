using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// Graphics cards by kernel driver: Intel's Arc cards on xe and i915, an NVIDIA card on nouveau,
/// and what a card is called when the usual lists of names are missing.
/// </summary>
/// <remarks>
/// The attributes of the Intel drivers are written from the kernel's ABI documents as remembered.
/// These tests fix what the reader does with such files; that an Arc card shows exactly these is
/// not something they can know.
/// </remarks>
public sealed class GpuReadingTests
{
    private const string ArcDevice = "/sys/devices/pci0000:00/0000:00:01.0/0000:01:00.0/0000:02:01.0/0000:03:00.0";
    private const string Arc = "/gpu-intel/0000-03-00.0";

    /// <summary>A Battlemage card on the xe driver, which labels its channels "card", "pkg" and "vram".</summary>
    private static LinuxMachine ArcOnXe()
    {
        var machine = new LinuxMachine();

        machine.GraphicsCard(ArcDevice, "xe", 0x8086, 0xe20b, 0x00);
        machine.Attribute($"{ArcDevice}/tile0/gt0/freq0/act_freq", "2100");
        machine.Hwmon(
            ArcDevice,
            "xe",
            ("power1_max", "190000000"),
            ("power1_label", "card"),
            ("power2_max", "170000000"),
            ("power2_label", "pkg"),
            ("energy1_input", "5000000000"),
            ("energy1_label", "card"),
            ("energy2_input", "4000000000"),
            ("energy2_label", "pkg"),
            ("temp2_input", "63000"),
            ("temp2_label", "pkg"),
            ("temp3_input", "58000"),
            ("temp3_label", "vram"),
            ("fan1_input", "1400"),
            ("fan2_input", "1380"),
            ("in1_input", "1050"),
            ("in1_label", "pkg"));

        machine.Text("/usr/share/misc/pci.ids", "8086  Intel Corporation", "\te20b  Battlemage G21 [Arc B580]");
        machine.Files.ForgetAccess();

        return machine;
    }

    [Fact]
    public async Task An_arc_card_on_xe_reads_under_the_names_of_the_windows_source()
    {
        await using var source = ArcOnXe().CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/gpu-intel/0000-03-00.0/temperature/0 | GPU Core | temperature | °C | gpu.temp | logged",
                "/gpu-intel/0000-03-00.0/temperature/1 | GPU Memory | temperature | °C | - | -",
                "/gpu-intel/0000-03-00.0/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                "/gpu-intel/0000-03-00.0/power/1 | GPU TBP | power | W | gpu.power | logged",
                "/gpu-intel/0000-03-00.0/power/0 | GPU TDP | power | W | - | logged",
                "/gpu-intel/0000-03-00.0/fan/0 | GPU Fan | fan | RPM | - | -",
                "/gpu-intel/0000-03-00.0/fan/1 | GPU Fan #2 | fan | RPM | - | -",
                "/gpu-intel/0000-03-00.0/voltage/0 | GPU Core | voltage | V | - | -",
            ];

        Assert.Equal(expected, sensors.Select(Catalogue.Line));
        Assert.All(sensors, sensor => Assert.Equal(("Intel Arc B580", SensorHardwareKinds.Gpu), (sensor.HardwareName, sensor.HardwareKind)));
    }

    [Fact]
    public async Task Its_power_is_its_energy_over_time_and_a_limit_is_no_reading()
    {
        var machine = ArcOnXe();
        await using var source = machine.CreateSource();
        var sensors = await source.GetSensorsAsync();

        // power1_max is the limit the user may set, not what the card draws.
        Assert.DoesNotContain(machine.Files.Reads, path => path.EndsWith("power1_max", StringComparison.Ordinal));

        var first = await source.ReadByIdAsync(sensors.Select(sensor => sensor.Id));

        Assert.Null(first[$"{Arc}/power/1"]);
        Assert.Null(first[$"{Arc}/power/0"]);
        Assert.Equal(63, first[$"{Arc}/temperature/0"]);
        Assert.Equal(58, first[$"{Arc}/temperature/1"]);
        Assert.Equal(2100, first[$"{Arc}/clock/0"]);
        Assert.Equal(1400, first[$"{Arc}/fan/0"]);
        Assert.Equal(1.05, first[$"{Arc}/voltage/0"]);

        machine.Time.Advance(TimeSpan.FromMilliseconds(500));
        machine.Attribute("/sys/class/hwmon/hwmon0/energy1_input", "5080000000");
        machine.Attribute("/sys/class/hwmon/hwmon0/energy2_input", "4062500000");

        var second = await source.ReadByIdAsync([$"{Arc}/power/1", $"{Arc}/power/0"]);

        // 80 J and 62.5 J in half a second.
        Assert.Equal(160, second[$"{Arc}/power/1"]);
        Assert.Equal(125, second[$"{Arc}/power/0"]);
    }

    [Fact]
    public async Task A_counter_that_starts_over_without_a_range_costs_one_value()
    {
        var machine = ArcOnXe();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync([$"{Arc}/power/1"]);

        // The driver was reloaded and counts from zero again; nothing says how far it had come.
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute("/sys/class/hwmon/hwmon0/energy1_input", "1000000");

        Assert.Null(await source.ReadOneAsync($"{Arc}/power/1"));

        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute("/sys/class/hwmon/hwmon0/energy1_input", "151000000");

        Assert.Equal(150, await source.ReadOneAsync($"{Arc}/power/1"));
    }

    [Fact]
    public async Task An_arc_card_on_i915_has_the_energy_of_its_package_alone()
    {
        var machine = new LinuxMachine();
        machine.GraphicsCard(ArcDevice, "i915", 0x8086, 0x56a0, 0x08);
        machine.Attribute($"{ArcDevice}/drm/card0/gt/gt0/rps_act_freq_mhz", "2400");

        // The device's chip and the one i915 adds per GT, which is not listed a second time.
        machine.Hwmon(ArcDevice, "i915", ("energy1_input", "900000000"), ("in0_input", "987"), ("power1_max", "120000000"), ("fan1_input", "1650"), ("temp1_input", "71000"));
        machine.Hwmon(ArcDevice, "i915_gt0", ("energy1_input", "700000000"));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/gpu-intel/0000-03-00.0/temperature/0 | GPU Core | temperature | °C | gpu.temp | logged",
                "/gpu-intel/0000-03-00.0/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                "/gpu-intel/0000-03-00.0/power/0 | GPU TDP | power | W | - | logged",
                "/gpu-intel/0000-03-00.0/fan/0 | GPU Fan | fan | RPM | - | -",
                "/gpu-intel/0000-03-00.0/voltage/0 | GPU Core | voltage | V | - | -",
            ];

        Assert.Equal(expected, sensors.Select(Catalogue.Line));
        Assert.Equal("Intel GPU (8086:56a0)", sensors[0].HardwareName);

        await source.ReadAsync([$"{Arc}/power/0"]);
        machine.Time.Advance(TimeSpan.FromSeconds(2));
        machine.Attribute("/sys/class/hwmon/hwmon0/energy1_input", "1100000000");

        Assert.Equal(100, await source.ReadOneAsync($"{Arc}/power/0"));
    }

    [Fact]
    public async Task An_nvidia_card_on_nouveau_reads_what_its_chip_has()
    {
        var machine = new LinuxMachine();
        machine.GraphicsCard(Machines.GeForceCard, "nouveau", 0x10de, 0x1b81, 0xa1);
        machine.Hwmon(Machines.GeForceCard, "nouveau", ("temp1_input", "39000"), ("fan1_input", "1011"), ("pwm1", "51"), ("in0_input", "762"), ("power1_input", "31450000"));
        machine.Text("/usr/share/hwdata/pci.ids", "10de  NVIDIA Corporation", "\t1b81  GP104 [GeForce GTX 1070]");
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        // A GeForce's "GPU Power" is the board's, which CapFrameX 1.x logs by default.
        string[] expected =
            [
                "/gpu-nvidia/0000-01-00.0/temperature/0 | GPU Core | temperature | °C | gpu.temp | logged",
                "/gpu-nvidia/0000-01-00.0/power/0 | GPU Power | power | W | gpu.power | logged",
                "/gpu-nvidia/0000-01-00.0/fan/0 | GPU Fan | fan | RPM | - | -",
                "/gpu-nvidia/0000-01-00.0/control/0 | GPU Fan | control | % | - | -",
                "/gpu-nvidia/0000-01-00.0/voltage/0 | GPU Core | voltage | V | - | -",
            ];

        Assert.Equal(expected, sensors.Select(Catalogue.Line));
        Assert.Equal("NVIDIA GeForce GTX 1070", sensors[0].HardwareName);
        Assert.Equal(new double?[] { 39, 31.45, 1011, 20, 0.762 }, (await source.ReadAsync([.. sensors.Select(sensor => sensor.Id)])).Select(sample => sample.Value));
        Assert.Equal("Linux · hwmon, sysfs, procfs", source.Description);
    }

    [Fact]
    public async Task A_card_without_a_driver_or_without_a_chip_is_named_as_having_no_sensors()
    {
        var machine = new LinuxMachine();
        machine.GraphicsCard(Machines.GeForceCard, driver: null, 0x10de, 0x2206, 0xa1);
        machine.GraphicsCard("/sys/devices/pci0000:00/0000:00:03.0/0000:05:00.0", "radeon", 0x1002, 0x6810, 0x00);
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.Empty(sensors);
        Assert.Equal(
            new[]
            {
                ("NVIDIA GPU (10de:2206)", "/gpu-nvidia/0000-01-00.0", "NVIDIA GPU (10de:2206) has no sensors here: no kernel driver is bound to it."),
                ("AMD GPU (1002:6810)", "/gpu-amd/0000-05-00.0", "AMD GPU (1002:6810) has no sensors here: its driver (radeon) publishes none through the kernel."),
            },
            source.Readers.Where(reader => reader.Reader == "gpu").Select(reader => (reader.Subject, reader.HardwareId!, reader.Availability.Reason!)));

        // Neither needs NVML, and the line under the sensor list does not claim so.
        Assert.Equal("Linux · no sensors for NVIDIA GPU (10de:2206), AMD GPU (1002:6810)", source.Description);
    }

    [Fact]
    public async Task What_is_no_graphics_card_is_passed_over()
    {
        var machine = new LinuxMachine();

        // The firmware's framebuffer: a card of a platform device, without ids and without a chip.
        machine.Attribute("/sys/devices/platform/simple-framebuffer.0/drm/card0/dev", "226:0");
        machine.Attribute("/sys/devices/platform/simple-framebuffer.0/uevent", "DRIVER=simple-framebuffer");
        machine.Files.Link("/sys/class/drm/card0", "../../devices/platform/simple-framebuffer.0/drm/card0");
        machine.Files.Link("/sys/devices/platform/simple-framebuffer.0/drm/card0/device", "../../../simple-framebuffer.0");
        await using var source = machine.CreateSource();

        Assert.Empty(await source.GetSensorsAsync());
        Assert.DoesNotContain(source.Readers, reader => reader.Reader == "gpu");
    }

    [Fact]
    public async Task The_two_radeons_of_one_device_id_are_told_apart_by_their_revision()
    {
        var machine = Machines.AmdDesktop();
        machine.Attribute($"{Machines.RadeonCard}/revision", "0xc8");
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.Equal("AMD Radeon RX 7900 XTX", sensors.WithId("/gpu-amd/0000-03-00.0/temperature/0").HardwareName);
    }

    [Fact]
    public async Task Without_libdrms_list_a_radeon_takes_its_name_from_the_pci_database()
    {
        var machine = Machines.AmdDesktop();
        machine.Files.Delete("/usr/share/libdrm/amdgpu.ids");
        machine.Text(
            "/usr/share/misc/pci.ids",
            "1002  Advanced Micro Devices, Inc. [AMD/ATI]",
            "\t164e  Raphael",
            "\t744c  Navi 31 [Radeon RX 7900 XT/7900 XTX/7900 GRE/7900M]",
            "\t\t1da2 e471  NITRO+ RX 7900 XTX Vapor-X",
            "1022  Advanced Micro Devices, Inc. [AMD]",
            "\t744c  Not a graphics card");
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        // The products in brackets where the entry has them, the chip's name where it has not.
        Assert.Equal("AMD Radeon RX 7900 XT/7900 XTX/7900 GRE/7900M", sensors.WithId("/gpu-amd/0000-03-00.0/temperature/0").HardwareName);
        Assert.Equal("AMD Raphael", sensors.WithId("/gpu-amd/0000-0f-00.0/temperature/0").HardwareName);
    }

    [Fact]
    public async Task A_laptops_radeon_without_a_fan_of_its_own_is_still_the_card()
    {
        // Two amdgpu devices, neither with a fan: the laptop's embedded controller drives the fans.
        // The processor's graphics are behind its internal bridge 00:08.1, the card behind a root port.
        var machine = new LinuxMachine();
        const string Integrated = "/sys/devices/pci0000:00/0000:00:08.1/0000:c5:00.0";
        const string Card = "/sys/devices/pci0000:00/0000:00:01.1/0000:01:00.0/0000:02:00.0/0000:03:00.0";

        machine.GraphicsCard(Integrated, "amdgpu", 0x1002, 0x15bf, 0xc1);
        machine.Hwmon(Integrated, "amdgpu", ("temp1_input", "50000"), ("temp1_label", "edge"));
        machine.GraphicsCard(Card, "amdgpu", 0x1002, 0x7480, 0xc7);
        machine.Hwmon(Card, "amdgpu", ("temp1_input", "66000"), ("temp1_label", "edge"));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.Equal(new[] { "/gpu-amd/0000-03-00.0/temperature/0", "/gpu-amd/0000-c5-00.0/temperature/0" }, sensors.Select(sensor => sensor.Id));
    }

    [Fact]
    public async Task The_integrated_gpu_is_listed_after_the_card_whichever_the_kernel_numbers_first()
    {
        foreach (var rebooted in new[] { false, true })
        {
            await using var source = Machines.AmdDesktop(rebooted).CreateSource();

            var sensors = await source.GetSensorsAsync();

            Assert.Equal(
                new[] { "/gpu-amd/0000-03-00.0", "/gpu-amd/0000-0f-00.0" },
                sensors.Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Gpu).Select(sensor => sensor.HardwareId).Distinct());
        }
    }
}
