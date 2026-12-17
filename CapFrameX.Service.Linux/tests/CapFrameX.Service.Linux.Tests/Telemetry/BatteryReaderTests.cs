namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>A laptop's battery, from the kernel's power supply class.</summary>
public sealed class BatteryReaderTests
{
    private const string Supply = "/sys/devices/LNXSYSTM:00/LNXSYBUS:00/PNP0A08:00/device:19/PNP0C09:00/PNP0C0A:00/power_supply/BAT0";
    private const string Battery = "/battery/bat0";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task The_battery_is_listed_once_under_its_own_names()
    {
        await using var source = Laptop("Discharging").CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                $"{Battery}/level/0 | Charge Level | level | % | - | -",
                $"{Battery}/voltage/0 | Voltage | voltage | V | - | -",
                $"{Battery}/power/0 | Discharge Rate | power | W | - | -",
                $"{Battery}/power/1 | Charge Rate | power | W | - | -",
            ];

        // The hwmon chip of the same battery - "Voltage #0", "Power #1" - is not listed beside it.
        Assert.Equal(expected, sensors.Where(sensor => sensor.HardwareKind == "battery").Select(Catalogue.Line));
        Assert.All(sensors.Where(sensor => sensor.HardwareId == Battery), sensor =>
        {
            Assert.Equal("BAT0 (5B10W51893)", sensor.HardwareName);
            Assert.Equal(Second, sensor.MinInterval);
        });
        Assert.Contains(source.Readers, reader => reader is { Reader: "battery", HardwareId: Battery, Availability.IsAvailable: true });
    }

    [Theory]
    [InlineData("Discharging", 18.76, 0d)]
    [InlineData("Charging", 0d, 18.76)]
    [InlineData("Full", 0d, 0d)]
    [InlineData("Not charging", 0d, 0d)]
    public async Task The_power_is_a_discharge_or_a_charge_rate_by_the_battery_s_status(string status, double discharge, double charge)
    {
        await using var source = Laptop(status).CreateSource();
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync([$"{Battery}/level/0", $"{Battery}/voltage/0", $"{Battery}/power/0", $"{Battery}/power/1"]);

        Assert.Equal(83, values[$"{Battery}/level/0"]);
        Assert.Equal(12.154, values[$"{Battery}/voltage/0"]);
        Assert.Equal(discharge, values[$"{Battery}/power/0"]);
        Assert.Equal(charge, values[$"{Battery}/power/1"]);
    }

    [Fact]
    public async Task A_battery_that_reports_current_has_its_power_from_current_and_voltage()
    {
        var machine = Laptop("Discharging");
        machine.Files.Delete($"{Supply}/power_now");
        machine.Attribute($"{Supply}/current_now", "-1500000");

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // 1.5 A at 12.154 V; the sign some batteries give a discharge is dropped.
        Assert.Equal(18.231, await source.ReadOneAsync($"{Battery}/power/0"));
    }

    [Fact]
    public async Task A_peripheral_s_battery_is_not_the_system_s()
    {
        var machine = Machines.IntelHybridLaptop();
        const string Mouse = "/sys/devices/pci0000:00/0000:00:14.0/usb1/1-3/power_supply/hidpp_battery_0";

        machine.Attribute($"{Mouse}/type", "Battery");
        machine.Attribute($"{Mouse}/scope", "Device");
        machine.Attribute($"{Mouse}/capacity", "55");
        machine.Files.Link("/sys/class/power_supply/hidpp_battery_0", LinuxMachine.Relative("/sys/class/power_supply", Mouse));

        await using var source = machine.CreateSource();

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.Name == "Charge Level");
    }

    [Fact]
    public async Task The_battery_is_read_once_a_second_however_often_it_is_asked()
    {
        var machine = Laptop("Discharging");
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        machine.Files.ForgetAccess();

        for (var read = 0; read < 8; read++)
        {
            await source.ReadOneAsync($"{Battery}/level/0");
            machine.Time.Advance(TimeSpan.FromMilliseconds(250));
        }

        Assert.Equal(2, machine.Files.ReadCount($"{Supply}/capacity"));
    }

    private static LinuxMachine Laptop(string status)
    {
        var machine = Machines.IntelHybridLaptop();

        machine.Attribute($"{Supply}/type", "Battery");
        machine.Attribute($"{Supply}/status", status);
        machine.Attribute($"{Supply}/capacity", "83");
        machine.Attribute($"{Supply}/voltage_now", "12154000");
        machine.Attribute($"{Supply}/power_now", "18760000");
        machine.Attribute($"{Supply}/model_name", "5B10W51893");
        machine.Files.Link("/sys/class/power_supply/BAT0", LinuxMachine.Relative("/sys/class/power_supply", Supply));

        // The charger beside it, which is no battery.
        const string Charger = "/sys/devices/pci0000:00/0000:00:1f.0/PNP0C09:00/ACPI0003:00/power_supply/AC";

        machine.Attribute($"{Charger}/type", "Mains");
        machine.Attribute($"{Charger}/online", "1");
        machine.Files.Link("/sys/class/power_supply/AC", LinuxMachine.Relative("/sys/class/power_supply", Charger));
        machine.Files.ForgetAccess();

        return machine;
    }
}
