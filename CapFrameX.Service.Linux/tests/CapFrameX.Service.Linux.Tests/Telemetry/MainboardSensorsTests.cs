using System.Globalization;
using CapFrameX.Service.Linux.Telemetry;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// The chips of the mainboard under the names of the Windows service: what the kernel shows of a board, and what becomes of it.
/// </summary>
public sealed class MainboardSensorsTests
{
    private const string SuperIo = "/motherboard/nct6799-nct6775.656";
    private const string Controller = "/motherboard/asusec-asus-ec-sensors";

    private static readonly string[] NuvotonTemperatures =
        ["SYSTIN", "CPUTIN", "AUXTIN0", "AUXTIN1", "AUXTIN2", "AUXTIN3", "AUXTIN4", "PECI/TSI Agent 0 Calibration", "AUXTIN5", "PCH_CHIP_CPU_MAX_TEMP", "PCH_CHIP_TEMP", "PCH_CPU_TEMP"];

    /// <summary>The second Linux PC as it was read on 2027-01-02, with the driver of its Super I/O chip loaded, at idle.</summary>
    [Fact]
    public async Task A_board_of_the_tables_has_their_names_and_dividers()
    {
        await using var source = Strix().CreateSource();

        var (names, values) = await Read(source);

        string[] expected =
        [
            "Mainboard VRM = 29", "Mainboard System = 33", "Mainboard AUXTIN0 = 20", "Mainboard AUXTIN1 = 22", "Mainboard AUXTIN2 = 23", "Mainboard AUXTIN3 = 14",
            "Mainboard Chassis Fan #1 = 0", "Mainboard CPU Fan = 716", "Mainboard Chassis Fan #2 = 0", "Mainboard Chassis Fan #3 = 0", "Mainboard Chassis Fan #4 = 0",
            "Mainboard Chassis Fan #5 = 376", "Mainboard AIO Pump = 0",
            "Mainboard +12V = 12.096", "Mainboard +5V = 4.96", "Mainboard +3.3V = 3.344", "Mainboard Vcore = 0.4", "Mainboard CPU VDDIO Memory = 1.456", "Mainboard AVCC = 3.424",
            "Mainboard +3V Standby = 3.424", "Mainboard CMOS Battery = 3.328",

            // Input 9, which the chip halves and the kernel doubles again. It is the 3.3 V of the input beside it, no voltage of the processor.
            "Mainboard Voltage Termination = 3.344",
        ];

        Assert.Equal(expected.Order(), names.Where(sensor => sensor.Id.StartsWith(SuperIo, StringComparison.Ordinal)).Select(sensor => $"{sensor.Name} = {Text(values[sensor.Id])}").Order());

        // The chipset's two dies, after the names of the board.
        Assert.Equal(
            ["Mainboard Chipset = 51.02", "Mainboard Chipset #2 = 56.459"],
            names.Where(sensor => sensor.Id.StartsWith("/motherboard/prom21_xhci", StringComparison.Ordinal)).Select(sensor => $"{sensor.Name} = {Text(values[sensor.Id])}"));

        Assert.All(names, sensor => Assert.Equal("motherboard", sensor.Kind));
        Assert.Equal(["Nuvoton NCT6799D", "AMD Chipset"], names.Select(sensor => sensor.Hardware).Distinct());
    }

    /// <summary>
    /// The controller's "CPU" stands at 11 °C while the processor has 36, and its "CPU Package" at 0. Board and VRM are those of the chip, so the
    /// controller, which costs a read of its own, is left alone.
    /// </summary>
    [Fact]
    public async Task What_cannot_be_right_and_what_is_there_twice_is_left_out()
    {
        var machine = Strix();
        await using var source = machine.CreateSource();

        var (names, _) = await Read(source);

        Assert.DoesNotContain(names, sensor => sensor.Id.StartsWith(Controller, StringComparison.Ordinal));
        Assert.DoesNotContain(names, sensor => sensor.Type == "temperature" && sensor.Name.Contains("CPU", StringComparison.Ordinal));
        Assert.DoesNotContain(names, sensor => sensor.Name.Contains("PCH", StringComparison.Ordinal) || sensor.Name.Contains("AUXTIN5", StringComparison.Ordinal));
    }

    /// <summary>Nothing loads the driver of a Super I/O chip by itself. The controller's comes alone, and its sensors have the names they had from the chip.</summary>
    [Fact]
    public async Task Without_the_driver_of_the_chip_the_controller_has_the_plain_names()
    {
        await using var source = Strix(withSuperIo: false).CreateSource();

        var (names, values) = await Read(source);

        Assert.Equal(
            ["Mainboard System = 33", "Mainboard VRM = 28"],
            names.Where(sensor => sensor.Id.StartsWith(Controller, StringComparison.Ordinal)).Select(sensor => $"{sensor.Name} = {Text(values[sensor.Id])}"));
        Assert.Equal("Embedded Controller", names[0].Hardware);
    }

    /// <summary>A board a user reported (issue 541), with the values of his log as this kernel shows them: three dividers of two are in the kernel's number.</summary>
    [Fact]
    public async Task A_reported_board_has_the_voltages_its_owner_compared()
    {
        var machine = Board("ASUSTeK COMPUTER INC.", "ROG MAXIMUS Z790 APEX ENCORE", "6.12.1");

        Chip(machine, "nct6798", [1232, 1008, 3408, 3296, 1008, 1104, 56, 3392, 3200, 1040, 1296, 1088, 1048, 624, 912], [2528, 0, 2347, 4313, 0, 4873, 0], [28, 34]);

        await using var source = machine.CreateSource();
        var (names, values) = await Read(source);
        var byName = names.Where(sensor => sensor.Type == "voltage").ToDictionary(sensor => sensor.Name, sensor => values[sensor.Id]!.Value);

        Assert.Equal(12.096, byName["Mainboard +12V"], 3);
        Assert.Equal(5.04, byName["Mainboard +5V"], 3);
        Assert.Equal(1.368, byName["Mainboard Vcore"], 3);
        Assert.Equal(1.439, byName["Mainboard IMC VDD"], 3);
        Assert.Equal(1.04, byName["Mainboard CPU Termination"], 3);
        Assert.Equal(1.088, byName["Mainboard CPU L2"], 3);
        Assert.Equal(1.248, byName["Mainboard CPU System Agent"], 3);
        Assert.Contains(names, sensor => sensor.Name == "Mainboard Water Pump" && values[sensor.Id] == 4873);
        Assert.Contains(names, sensor => sensor.Name == "Mainboard System" && values[sensor.Id] == 28);
    }

    /// <summary>Before kernel 6.5 these three inputs read half, and a distribution may have the correction earlier: nothing tells.</summary>
    [Theory]
    [InlineData("6.1.0-18-amd64", false)]
    [InlineData("6.5.0", true)]
    public async Task What_an_old_kernel_scales_differently_is_left_out(string release, bool isListed)
    {
        var machine = Board("ASUSTeK COMPUTER INC.", "ROG MAXIMUS Z790 APEX ENCORE", release);

        Chip(machine, "nct6798", [1232, 1008, 3408, 3296, 1008, 1104, 56, 3392, 3200, 1040, 1296, 1088, 1048, 624, 912], [2528], [28, 34]);

        await using var source = machine.CreateSource();
        var (names, _) = await Read(source);

        Assert.Equal(isListed, names.Any(sensor => sensor.Name is "Mainboard IMC VDD" or "Mainboard CPU L2" or "Mainboard CPU Termination"));
        Assert.Contains(names, sensor => sensor.Name == "Mainboard Vcore");
    }

    /// <summary>Gigabyte: two chips of ITE, temperatures without labels, supplies inside the chip that the kernel doubles.</summary>
    [Fact]
    public async Task A_board_with_two_chips_has_the_names_of_both()
    {
        var machine = Board("Gigabyte Technology Co., Ltd.", "Z790 AORUS MASTER", "7.3.9");

        machine.Hwmon(
            "/sys/devices/platform/it87.2624",
            "it8689",
            [.. Inputs("temp", 1, [35_000, 41_000, 38_000, 44_000, 52_000, 47_000]), .. Inputs("fan", 1, [1180, 820, 0, 640, 0, 0]),
                .. Inputs("in", 0, [1188, 2016, 2016, 2004, 1020, 912, 1392, 3336, 3120, 3360]),
                ("in7_label", "3VSB"), ("in8_label", "Vbat"), ("in9_label", "+3.3V")]);
        machine.Hwmon(
            "/sys/devices/platform/it87.2656",
            "it87952",
            [.. Inputs("temp", 1, [36_000, 40_000, 33_000]), .. Inputs("fan", 1, [0, 0, 0]), .. Inputs("in", 0, [1000, 1000, 1000])]);

        await using var source = machine.CreateSource();
        var (names, values) = await Read(source);
        var first = names.Where(sensor => sensor.Id.StartsWith("/motherboard/it8689", StringComparison.Ordinal)).ToDictionary(sensor => (sensor.Type, sensor.Name), sensor => values[sensor.Id]);

        Assert.Equal(1180, first[("fan", "Mainboard CPU Fan")]);
        Assert.Equal(12.096, first[("voltage", "Mainboard +12V")]);
        Assert.Equal(5.01, first[("voltage", "Mainboard +5V")]);
        Assert.Equal(3.336, first[("voltage", "Mainboard +3V Standby")]);
        Assert.Equal(52, first[("temperature", "Mainboard VRM")]);
        Assert.Equal(3.12, first[("voltage", "Mainboard CMOS Battery")]);
        Assert.Contains(names, sensor => sensor.Id.StartsWith("/motherboard/it87952", StringComparison.Ordinal) && sensor.Type == "temperature");
        Assert.Equal(["ITE IT8689E", "ITE IT87952E"], names.Select(sensor => sensor.Hardware).Distinct());
        Assert.Equal(names.Length, names.Select(sensor => (sensor.Type, sensor.Name)).Distinct().Count());
    }

    /// <summary>A supply that is far off has another divider than the tables think, or is another input.</summary>
    [Fact]
    public async Task A_supply_that_is_off_by_more_than_a_tenth_is_left_out()
    {
        var machine = Board("ASUSTeK COMPUTER INC.", "ROG STRIX X670E-E GAMING WIFI", "7.3.9");

        Chip(machine, "nct6799", [360, 992, 3424, 3344, 500], [716], [33, 29]);

        await using var source = machine.CreateSource();
        var (names, _) = await Read(source);

        Assert.Contains(names, sensor => sensor.Name == "Mainboard +5V");
        Assert.DoesNotContain(names, sensor => sensor.Name == "Mainboard +12V");
    }

    /// <summary>
    /// The first input of these boards has a divider of 1.11. On the X670E-E it was read beside what the processor asked for (2027-01-02): 0.400 V at idle,
    /// where no current flows, and 1.110 V with all threads, to which the board adds what is lost on the way.
    /// </summary>
    [Theory]
    [InlineData("ROG STRIX X670E-E GAMING WIFI", 360, 0.4)]
    [InlineData("ROG STRIX X670E-E GAMING WIFI", 1072, 1.19)]
    [InlineData("ROG STRIX X670E-A GAMING WIFI", 1072, 1.19)]
    [InlineData("ROG STRIX X670E-F GAMING WIFI", 1000, 1.11)]
    [InlineData("ProArt X670E-CREATOR WIFI", 1072, 1.19)]
    public async Task The_core_voltage_has_the_divider_of_the_board(string board, long millivolts, double volts)
    {
        var machine = Board("ASUSTeK COMPUTER INC.", board, "7.3.9");

        Chip(machine, "nct6799", [millivolts, 992, 3424, 3344, 1008], [716], [33, 29]);

        await using var source = machine.CreateSource();
        var (names, values) = await Read(source);

        Assert.Equal(volts, values[names.Single(sensor => sensor.Name == "Mainboard Vcore").Id]!.Value, 3);
    }

    /// <summary>The firmware of this chip decides what a channel is, and the kernel labels it: the pin of a voltage, the source of a temperature.</summary>
    [Fact]
    public async Task A_chip_that_labels_its_channels_is_read_by_the_labels()
    {
        var machine = Board("Micro-Star International Co., Ltd.", "MAG B650 TOMAHAWK WIFI (MS-7D75)", "7.3.9");

        machine.Hwmon(
            "/sys/devices/platform/nct6687.2592",
            "nct6687",
            [.. Inputs("temp", 1, [47_500, 38_000, 41_000, 55_000]), ("temp1_label", "AMD TSI Addr 98h"), ("temp2_label", "Diode 0 (curr)"), ("temp3_label", "Thermistor 15"), ("temp4_label", "PCH CHIP"),
                .. Inputs("fan", 1, [1050, 2200, 0, 880]),
                .. Inputs("in", 0, [1008, 1000, 1216, 3344]), ("in0_label", "VIN0"), ("in1_label", "VIN1"), ("in2_label", "VIN2"), ("in3_label", "VCC")]);

        await using var source = machine.CreateSource();
        var (names, values) = await Read(source);
        var byName = names.ToDictionary(sensor => (sensor.Type, sensor.Name), sensor => values[sensor.Id]);

        Assert.Equal(47.5, byName[("temperature", "Mainboard CPU")]);
        Assert.Equal(55, byName[("temperature", "Mainboard Chipset")]);
        Assert.Equal(41, byName[("temperature", "Mainboard Thermistor 15")]);
        Assert.Equal(12.096, byName[("voltage", "Mainboard +12V")]);
        Assert.Equal(5, byName[("voltage", "Mainboard +5V")]);
        Assert.Equal(1050, byName[("fan", "Mainboard CPU Fan")]);
    }

    /// <summary>A header that loses its sensor, or a driver that fails, leaves no number behind.</summary>
    [Theory]
    [InlineData("-60000")]
    [InlineData("-40000")]
    [InlineData("127500")]
    [InlineData("")]
    public async Task A_value_no_sensor_has_is_none(string value)
    {
        var machine = Strix();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        machine.Files.Write("/sys/devices/platform/nct6775.656/hwmon/hwmon1/temp1_input", value + "\n");

        Assert.Null(await source.ReadOneAsync($"{SuperIo}/temperature/1"));
        Assert.Equal(29, await source.ReadOneAsync($"{SuperIo}/temperature/2"));
    }

    /// <summary>A driver can fail for a moment. On a board the tables know, a sensor does not go away for that.</summary>
    [Fact]
    public async Task A_read_that_fails_at_the_start_costs_no_sensor()
    {
        const string vrm = "/sys/devices/platform/nct6775.656/hwmon/hwmon1/temp2_input";
        const string supply = "/sys/devices/platform/nct6775.656/hwmon/hwmon1/in4_input";

        var machine = Strix();
        machine.Files.Write(vrm, "\n");
        machine.Files.Write(supply, "\n");

        await using var source = machine.CreateSource();
        var (names, values) = await Read(source);

        Assert.Null(values[$"{SuperIo}/temperature/2"]);
        Assert.Contains(names, sensor => sensor.Name == "Mainboard VRM");

        machine.Files.Write(vrm, "29000\n");
        machine.Files.Write(supply, "1008\n");
        machine.Time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(29, await source.ReadOneAsync($"{SuperIo}/temperature/2"));
        Assert.Equal(12.096, await source.ReadOneAsync($"{SuperIo}/voltage/4"));
    }

    /// <summary>One read of a file has the driver read the whole chip, which takes 45 ms on that board: once at the start, then only for who asks.</summary>
    [Fact]
    public async Task The_chip_is_read_once_when_found_and_then_only_for_its_sensors()
    {
        var machine = Strix();
        await using var source = machine.CreateSource();
        var sensors = await source.GetSensorsAsync();
        var start = machine.Files.Reads.Count;

        for (var read = 0; read < 20; read++)
        {
            machine.Time.Advance(TimeSpan.FromMilliseconds(250));
            await source.ReadAsync([.. sensors.Where(sensor => sensor.HardwareKind != "motherboard").Select(sensor => sensor.Id)]);
        }

        Assert.DoesNotContain(machine.Files.Reads.Skip(start), path => path.Contains("nct6775", StringComparison.Ordinal) || path.Contains("asus-ec", StringComparison.Ordinal));

        for (var read = 0; read < 16; read++)
        {
            await source.ReadAsync([$"{SuperIo}/temperature/2"]);
            machine.Time.Advance(TimeSpan.FromMilliseconds(250));
        }

        Assert.Equal(2, machine.Files.Reads.Skip(start).Count(path => path.Contains("nct6775", StringComparison.Ordinal)));
    }

    private static LinuxMachine Strix(bool withSuperIo = true)
    {
        var machine = Board("ASUSTeK COMPUTER INC.", "ROG STRIX X670E-E GAMING WIFI", "7.3.9-2-cachyos");

        machine.Hwmon(
            "/sys/devices/platform/asus-ec-sensors",
            "asusec",
            [.. Inputs("temp", 1, [11_000, 0, 33_000, 28_000]), ("temp1_label", "CPU"), ("temp2_label", "CPU Package"), ("temp3_label", "Motherboard"), ("temp4_label", "VRM")]);

        if (withSuperIo)
        {
            Chip(
                machine,
                "nct6799",
                [360, 992, 3424, 3344, 1008, 1000, 1112, 3424, 3328, 3344, 1056, 1056, 1032, 1312, 1240, 880, 3424, 2024],
                [0, 716, 0, 0, 0, 376, 0],
                [33, 29, 20, 22, 23, 14, 26, 11, -60, 0, 0, 0]);
        }

        machine.Hwmon("/sys/devices/pci0000:00/0000:00:02.1/0000:0f:00.0", "prom21_xhci", ("temp1_input", "51020"));
        machine.Hwmon("/sys/devices/pci0000:00/0000:00:02.1/0000:11:00.0", "prom21_xhci", ("temp1_input", "56459"));

        return machine;
    }

    private static LinuxMachine Board(string vendor, string name, string kernel) => new LinuxMachine()
        .Kernel(kernel)
        .Attribute("/sys/class/dmi/id/board_vendor", vendor)
        .Attribute("/sys/class/dmi/id/board_name", name);

    private static void Chip(LinuxMachine machine, string name, long[] voltages, long[] fans, long[] temperatures) => machine.Hwmon(
        "/sys/devices/platform/nct6775.656",
        name,
        [.. Inputs("in", 0, voltages), .. Inputs("fan", 1, fans), .. Inputs("temp", 1, [.. temperatures.Select(value => value * 1000)]),
            .. temperatures.Select((_, index) => ($"temp{index + 1}_label", NuvotonTemperatures[index]))]);

    private static IEnumerable<(string File, string Value)> Inputs(string type, int first, long[] values) =>
        values.Select((value, index) => ($"{type}{index + first}_input", value.ToString(CultureInfo.InvariantCulture)));

    private static async Task<((string Id, string Name, string Type, string Hardware, string Kind)[] Names, Dictionary<string, double?> Values)> Read(LinuxTelemetrySource source)
    {
        var sensors = (await source.GetSensorsAsync()).Where(sensor => sensor.HardwareKind == "motherboard").ToArray();

        Assert.All(sensors, sensor => Assert.Null(sensor.MetricKey));
        Assert.All(sensors, sensor => Assert.False(sensor.LoggedByDefault));

        return ([.. sensors.Select(sensor => (sensor.Id, sensor.Name, sensor.Type, sensor.HardwareName, sensor.HardwareKind))], await source.ReadByIdAsync(sensors.Select(sensor => sensor.Id)));
    }

    private static string Text(double? value) => value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "none";
}
