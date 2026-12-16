namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// A sensor keeps its id across boots.
/// </summary>
/// <remarks>
/// The settings store which sensors a user logs by id, and a capture stores its readings by id.
/// The kernel's own numbers are no basis for that: hwmon chips are numbered in the order their
/// drivers loaded, two graphics cards and two NVMe drives in the order they answered, an I2C bus
/// by when its adapter registered. The second machine of each test is the first as another boot
/// numbers it.
/// </remarks>
public sealed class StableSensorIdTests
{
    [Fact]
    public async Task The_numbers_of_a_boot_are_nowhere_in_an_id()
    {
        var first = Machines.AmdDesktop();
        var second = Machines.AmdDesktop(rebooted: true);

        // The premise: the two boots do number things differently.
        Assert.Equal("k10temp", first.Files.ReadText("/sys/class/hwmon/hwmon0/name").Text!.Trim());
        Assert.Equal("nvme", second.Files.ReadText("/sys/class/hwmon/hwmon0/name").Text!.Trim());
        Assert.Equal("/sys/class/drm/card1", first.CardOf(Machines.RadeonCard));
        Assert.Equal("/sys/class/drm/card0", second.CardOf(Machines.RadeonCard));

        await using var before = first.CreateSource();
        await using var after = second.CreateSource();

        var sensors = await before.GetSensorsAsync();
        var again = await after.GetSensorsAsync();

        Assert.Equal(sensors.Select(Catalogue.Line), again.Select(Catalogue.Line));
        Assert.Equal(sensors.Select(sensor => (sensor.Id, sensor.HardwareId, sensor.HardwareName)), again.Select(sensor => (sensor.Id, sensor.HardwareId, sensor.HardwareName)));
    }

    [Fact]
    public async Task An_id_reads_the_same_device_after_the_reboot()
    {
        var first = Machines.AmdDesktop();
        var second = Machines.AmdDesktop(rebooted: true);
        await using var before = first.CreateSource();
        await using var after = second.CreateSource();
        string[] ids = [.. (await before.GetSensorsAsync()).Select(sensor => sensor.Id)];
        await after.GetSensorsAsync();

        // Every file holds the same value on both; an id that had moved to another chip would not.
        var values = await before.ReadByIdAsync(ids);
        var again = await after.ReadByIdAsync(ids);

        Assert.Equal(values, again);
        Assert.Equal(52, again["/gpu-amd/0000-03-00.0/temperature/0"]);
        Assert.Equal(47, again["/gpu-amd/0000-0f-00.0/temperature/0"]);
        Assert.Equal(36.25, again["/memory/spd5118-0000-00-14.0-i2c-0051/temperature/1"]);
        Assert.Equal(37, again["/memory/spd5118-0000-00-14.0-i2c-0053/temperature/1"]);
    }

    [Fact]
    public async Task Two_drives_that_trade_their_numbers_keep_their_ids()
    {
        var first = Machines.NvidiaDesktop();
        var second = Machines.NvidiaDesktop(rebooted: true);
        await using var before = first.CreateSource();
        await using var after = second.CreateSource();

        var sensors = await before.GetSensorsAsync();
        var again = await after.GetSensorsAsync();

        Assert.Equal(sensors.Select(Catalogue.Line), again.Select(Catalogue.Line));

        // nvme0 was the Samsung and is now the WD; the id follows the slot, not the number.
        Assert.Equal("Samsung SSD 980 PRO 1TB", again.WithId("/nvme/0000-02-00.0/temperature/1").HardwareName);
        Assert.Equal("WD_BLACK SN850X 2000GB", again.WithId("/nvme/0000-04-00.0/temperature/1").HardwareName);
        Assert.Equal(41.85, await after.ReadOneAsync("/nvme/0000-02-00.0/temperature/1"));
        Assert.Equal(44.85, await after.ReadOneAsync("/nvme/0000-04-00.0/temperature/1"));
        Assert.Equal(31, await after.ReadOneAsync("/storage/drivetemp-0000-07-00.0/temperature/1"));
        Assert.Equal(33, await after.ReadOneAsync("/storage/drivetemp-0000-07-00.0-2/temperature/1"));
    }

    [Fact]
    public async Task Two_graphics_cards_of_one_model_are_two_devices()
    {
        var machine = new LinuxMachine();
        const string Upper = "/sys/devices/pci0000:00/0000:00:01.1/0000:01:00.0/0000:02:00.0/0000:03:00.0";
        const string Lower = "/sys/devices/pci0000:00/0000:00:03.1/0000:0a:00.0/0000:0b:00.0/0000:0c:00.0";

        foreach (var (device, temperature) in new[] { (Upper, "61000"), (Lower, "48000") })
        {
            machine.GraphicsCard(device, "amdgpu", 0x1002, 0x744c, 0xcc);
            machine.Hwmon(device, "amdgpu", ("temp1_input", temperature), ("temp1_label", "edge"), ("fan1_input", "900"));
        }

        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.Equal(
            new[] { "/gpu-amd/0000-03-00.0", "/gpu-amd/0000-0c-00.0" },
            sensors.Select(sensor => sensor.HardwareId).Distinct());
        Assert.Equal(61, await source.ReadOneAsync("/gpu-amd/0000-03-00.0/temperature/0"));
        Assert.Equal(48, await source.ReadOneAsync("/gpu-amd/0000-0c-00.0/temperature/0"));
    }
}
