namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// The machines the telemetry tests read: what three kinds of gaming PC show under <c>/proc</c>
/// and <c>/sys</c>.
/// </summary>
/// <remarks>
/// Written from the kernel's documentation of each driver and from what such machines are known to
/// list, not copied from machines at hand - there was no Linux machine to copy from. They pin down
/// what the source does with these files; whether real hardware shows exactly these files is what
/// the telemetry validation plan's probe is for, whose reports are meant to replace them. The AMD
/// desktop's processor and its power counters are the exception: they are what a Ryzen 7 9800X3D
/// showed on 2026-12-20 (the second test PC, kernel 7.3.9).
/// </remarks>
internal static class Machines
{
    /// <summary>The Ryzen's temperature driver sits on function 3 of the processor's PCI device 18h.</summary>
    public const string AmdCpuDevice = "/sys/devices/pci0000:00/0000:00:18.3";

    /// <summary>The Radeon graphics card of the AMD desktop, behind the two bridges of its own switch.</summary>
    public const string RadeonCard = "/sys/devices/pci0000:00/0000:00:01.1/0000:01:00.0/0000:02:00.0/0000:03:00.0";

    /// <summary>The Ryzen's integrated graphics.</summary>
    public const string RadeonIntegrated = "/sys/devices/pci0000:00/0000:00:08.1/0000:0f:00.0";

    /// <summary>Intel's integrated graphics, always device 00:02.0.</summary>
    public const string IntelIntegrated = "/sys/devices/pci0000:00/0000:00:02.0";

    /// <summary>The GeForce of the NVIDIA desktop.</summary>
    public const string GeForceCard = "/sys/devices/pci0000:00/0000:00:01.1/0000:01:00.0";

    /// <summary>
    /// An AMD desktop: Ryzen 7 9800X3D (8 cores, 16 threads, k10temp), a Radeon RX 7900 XT beside
    /// the processor's integrated graphics (both amdgpu), an NVMe drive, a Nuvoton Super-I/O chip,
    /// two DDR5 modules with temperature sensors, and RAPL counters only root may read.
    /// </summary>
    /// <remarks>
    /// The processor, its temperatures and its power counters are copied from a Ryzen 7 9800X3D
    /// (2026-12-20, CachyOS, kernel 7.3.9-2-cachyos): the powercap zones <c>package-0</c> and
    /// <c>core</c>, <c>0400 root</c>, and perf's <c>power</c> PMU with <c>energy-pkg</c> alone,
    /// beside a <c>power_core</c> PMU with one <c>energy-core</c> counter per core (cpumask 0-7, the
    /// first thread of each core; kernel 6.14 and later). The graphics, the drives and the board are
    /// still made up: that PC has no integrated graphics enabled and an ASUS board.
    /// </remarks>
    /// <param name="rebooted">
    /// The same machine as another boot numbers it: other hwmon numbers, the two cards the other
    /// way round, another NVMe and I2C bus number.
    /// </param>
    /// <param name="raplReadable">Whether the service may read the energy counters.</param>
    public static LinuxMachine AmdDesktop(bool rebooted = false, bool raplReadable = false)
    {
        var machine = new LinuxMachine(
            hwmonNumbers: rebooted ? [5, 2, 6, 0, 4, 1, 3] : null,
            cardNumbers: rebooted ? [1, 0] : [0, 1]);

        machine.Kernel("7.3.9-2-cachyos");

        // The second threads follow the first of all cores, as Linux numbers an AMD processor.
        machine.Processor(
            "AuthenticAMD",
            "AMD Ryzen 7 9800X3D 8-Core Processor",
            [.. Enumerable.Range(0, 8).Select(core => new SimulatedCore(core, [core, core + 8]))]);

        machine.CpuTimes([.. Enumerable.Range(0, 16).Select(cpu => (cpu, 10_000L, 90_000L))]);
        machine.Memory(total: 32_563_212, free: 18_211_456, available: 24_187_904, cached: 6_553_600, swapTotal: 8_388_604, swapFree: 8_388_604);

        machine.Hwmon(
            AmdCpuDevice,
            "k10temp",
            ("temp1_input", "58625"),
            ("temp1_label", "Tctl"),
            ("temp3_input", "51250"),
            ("temp3_label", "Tccd1"));

        var integrated = machine.GraphicsCard(RadeonIntegrated, "amdgpu", 0x1002, 0x164e, 0xc9);

        machine.Attribute($"{integrated}/gpu_busy_percent", "3");
        machine.Attribute($"{integrated}/mem_info_vram_used", "104857600");
        machine.Attribute($"{integrated}/mem_info_vram_total", "536870912");
        machine.Attribute($"{integrated}/mem_info_gtt_used", "1073741824");

        // An APU: no fan, the rail it shares with the processor, and only the momentary power.
        machine.Hwmon(
            integrated,
            "amdgpu",
            ("temp1_input", "47000"),
            ("temp1_label", "edge"),
            ("in0_input", "1012"),
            ("in0_label", "vddgfx"),
            ("in1_input", "968"),
            ("in1_label", "vddnb"),
            ("power1_input", "21043000"),
            ("power1_label", "PPT"),
            ("freq1_input", "600000000"),
            ("freq1_label", "sclk"));

        var card = machine.GraphicsCard(RadeonCard, "amdgpu", 0x1002, 0x744c, 0xcc);

        machine.Attribute($"{card}/gpu_busy_percent", "97");
        machine.Attribute($"{card}/mem_busy_percent", "41");
        machine.Attribute($"{card}/mem_info_vram_used", "9456123904");
        machine.Attribute($"{card}/mem_info_vram_total", "21458059264");
        machine.Attribute($"{card}/mem_info_gtt_used", "153026560");
        machine.Attribute($"{card}/pp_dpm_sclk", "0: 500Mhz\n1: 2254Mhz *");

        machine.Hwmon(
            card,
            "amdgpu",
            ("temp1_input", "52000"),
            ("temp1_label", "edge"),
            ("temp1_crit", "100000"),
            ("temp2_input", "64000"),
            ("temp2_label", "junction"),
            ("temp3_input", "60000"),
            ("temp3_label", "mem"),
            ("fan1_input", "1180"),
            ("fan1_max", "3300"),
            ("pwm1", "76"),
            ("pwm1_enable", "2"),
            ("in0_input", "868"),
            ("in0_label", "vddgfx"),
            ("power1_average", "143000000"),
            ("power1_label", "PPT"),
            ("power1_cap", "265000000"),
            ("freq1_input", "2254000000"),
            ("freq1_label", "sclk"),
            ("freq2_input", "1250000000"),
            ("freq2_label", "mclk"));

        // libdrm's list of marketing names: the same device id is two cards, told apart by revision.
        machine.Text(
            "/usr/share/libdrm/amdgpu.ids",
            "# List of AMDGPU IDs",
            "#",
            "# Syntax:",
            "# device_id,\trevision_id,\tproduct_name        <-- single tab after comma",
            "",
            "1.0.0",
            "164E,\tC9,\tAMD Radeon Graphics",
            "744C,\tC8,\tAMD Radeon RX 7900 XTX",
            "744C,\tCC,\tAMD Radeon RX 7900 XT");

        var drive = $"/sys/devices/pci0000:00/0000:00:02.1/0000:04:00.0/nvme/nvme{(rebooted ? 1 : 0)}";

        machine.Attribute($"{drive}/model", "Samsung SSD 990 PRO 2TB                 ");
        machine.Hwmon(
            drive,
            "nvme",
            ("temp1_input", "38850"),
            ("temp1_label", "Composite"),
            ("temp1_crit", "84850"),
            ("temp2_input", "38850"),
            ("temp2_label", "Sensor 1"),
            ("temp3_input", "45850"),
            ("temp3_label", "Sensor 2"));

        // The Super-I/O chip: the driver is nct6775, the chip it found an NCT6799, at port 0x290.
        machine.Hwmon(
            "/sys/devices/platform/nct6775.656",
            "nct6799",
            ("temp1_input", "34000"),
            ("temp1_label", "SYSTIN"),
            ("temp2_input", "41500"),
            ("temp2_label", "CPUTIN"),
            ("fan1_input", "812"),
            ("fan2_input", "1105"),
            ("fan7_input", "0"),
            ("pwm1", "128"),
            ("in0_input", "1304"),
            ("in1_input", "1016"),
            ("in2_input", "3392"),
            ("intrusion0_alarm", "0"));

        // Two memory modules on the SMBus, in the second and fourth slot: addresses 0x51 and 0x53.
        var bus = rebooted ? 3 : 0;

        machine.Hwmon($"/sys/devices/pci0000:00/0000:00:14.0/i2c-{bus}/{bus}-0051", "spd5118", ("temp1_input", "36250"));
        machine.Hwmon($"/sys/devices/pci0000:00/0000:00:14.0/i2c-{bus}/{bus}-0053", "spd5118", ("temp1_input", "37000"));

        // The core zone is AMD's per-core energy register read on cpu0: the first core's energy alone.
        machine.Rapl("intel-rapl:0", "package-0", 51_234_567_890, 65_532_610_987, raplReadable);
        machine.Rapl("intel-rapl:0:0", "core", 31_234_567_890, 65_532_610_987, raplReadable);

        // perf's RAPL PMUs of the 9800X3D: the package on cpu0, and each core on its first thread.
        machine.Attribute("/sys/bus/event_source/devices/power/type", "14");
        machine.Attribute("/sys/bus/event_source/devices/power/cpumask", "0");
        machine.Attribute("/sys/bus/event_source/devices/power/format/event", "config:0-7");
        machine.Attribute("/sys/bus/event_source/devices/power/events/energy-pkg", "event=0x02");
        machine.Attribute("/sys/bus/event_source/devices/power/events/energy-pkg.scale", "2.3283064365386962890625e-10");
        machine.Attribute("/sys/bus/event_source/devices/power/events/energy-pkg.unit", "Joules");
        machine.Attribute("/sys/bus/event_source/devices/power_core/type", "15");
        machine.Attribute("/sys/bus/event_source/devices/power_core/cpumask", "0-7");
        machine.Attribute("/sys/bus/event_source/devices/power_core/format/event", "config:0-7");
        machine.Attribute("/sys/bus/event_source/devices/power_core/events/energy-core", "event=0x01");
        machine.Attribute("/sys/bus/event_source/devices/power_core/events/energy-core.scale", "2.3283064365386962890625e-10");
        machine.Attribute("/sys/bus/event_source/devices/power_core/events/energy-core.unit", "Joules");

        machine.Files.ForgetAccess();

        return machine;
    }

    /// <summary>
    /// An Intel hybrid laptop: Core i7-13700H (6 P-cores with two threads each, 8 E-cores,
    /// coretemp), Iris Xe graphics on i915, RAPL present and readable by root alone, a battery, an
    /// ACPI thermal zone, the WLAN adapter's and the laptop's own sensors, an NVMe drive.
    /// </summary>
    public static LinuxMachine IntelHybridLaptop()
    {
        var machine = new LinuxMachine();

        machine.Kernel("6.8.0-51-generic");

        // P-cores first, their threads side by side; the core ids are the APIC's and leave gaps.
        SimulatedCore[] cores =
        [
            .. Enumerable.Range(0, 6).Select(core => new SimulatedCore(core * 4, [core * 2, (core * 2) + 1])),
            .. Enumerable.Range(0, 8).Select(core => new SimulatedCore(24 + core, [12 + core])),
        ];

        machine.Processor("GenuineIntel", "13th Gen Intel(R) Core(TM) i7-13700H", cores, caches: true);
        machine.Attribute("/sys/devices/cpu_core/cpus", "0-11");
        machine.Attribute("/sys/devices/cpu_atom/cpus", "12-19");
        machine.CpuTimes([.. Enumerable.Range(0, 20).Select(cpu => (cpu, 5_000L, 45_000L))]);
        machine.Memory(total: 16_117_248, free: 2_097_152, available: 9_437_184, cached: 5_242_880, swapTotal: 4_194_300, swapFree: 3_145_728);

        (string File, string Value)[] temperatures =
        [
            ("temp1_input", "61000"),
            ("temp1_label", "Package id 0"),
            ("temp1_crit", "100000"),
            .. cores.SelectMany(core => new[]
            {
                ($"temp{core.CoreId + 2}_input", (55_000 + (core.CoreId * 100)).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ($"temp{core.CoreId + 2}_label", $"Core {core.CoreId}"),
            }),
        ];

        machine.Hwmon("/sys/devices/platform/coretemp.0", "coretemp", temperatures);

        var graphics = machine.GraphicsCard(IntelIntegrated, "i915", 0x8086, 0xa7a0, 0x04);
        var card = $"{graphics}/drm/card0";

        machine.Attribute($"{card}/gt/gt0/rps_act_freq_mhz", "1250");
        machine.Attribute($"{card}/gt/gt0/rps_cur_freq_mhz", "1300");
        machine.Attribute($"{card}/gt_act_freq_mhz", "1250");

        machine.Text(
            "/usr/share/hwdata/pci.ids",
            "#",
            "#\tList of PCI ID's",
            "#",
            "1002  Advanced Micro Devices, Inc. [AMD/ATI]",
            "\t744c  Navi 31 [Radeon RX 7900 XT/7900 XTX/7900 GRE/7900M]",
            "8086  Intel Corporation",
            "\ta780  Raptor Lake-S GT1 [UHD Graphics 770]",
            "\ta7a0  Raptor Lake-P [Iris Xe Graphics]",
            "\t\t17aa 22e8  ThinkPad P1 Gen 6",
            "\ta7a1  Raptor Lake-P [Iris Xe Graphics]",
            "10de  NVIDIA Corporation",
            "\t2206  GA102 [GeForce RTX 3080]");

        machine.Rapl("intel-rapl:0", "package-0", 9_876_543_210, 262_143_328_850, readable: false);
        machine.Rapl("intel-rapl:0:0", "core", 5_432_109_876, 262_143_328_850, readable: false);
        machine.Rapl("intel-rapl:0:1", "uncore", 432_109_876, 262_143_328_850, readable: false);
        machine.Rapl("intel-rapl:1", "psys", 19_876_543_210, 262_143_328_850, readable: false);
        machine.Rapl("intel-rapl-mmio:0", "package-0", 9_876_543_210, 262_143_328_850, readable: false);

        machine.Hwmon(
            "/sys/devices/LNXSYSTM:00/LNXSYBUS:00/PNP0A08:00/device:19/PNP0C09:00/PNP0C0A:00/power_supply/BAT0",
            "BAT0",
            ("in0_input", "12154"),
            ("power1_input", "18760000"));

        machine.Hwmon("/sys/devices/virtual/thermal/thermal_zone0", "acpitz", ("temp1_input", "47000"), ("temp1_crit", "110000"));
        machine.Hwmon("/sys/devices/pci0000:00/0000:00:14.3", "iwlwifi_1", ("temp1_input", "41000"));

        machine.Hwmon(
            "/sys/devices/platform/thinkpad_hwmon",
            "thinkpad",
            ("fan1_input", "2840"),
            ("fan2_input", "2615"),
            ("temp1_input", "52000"),
            ("temp2_input", "46000"),
            ("pwm1", "115"));

        const string Drive = "/sys/devices/pci0000:00/0000:00:06.0/0000:02:00.0/nvme/nvme0";

        machine.Attribute($"{Drive}/model", "SKHynix_HFS001TEJ9X115N");
        machine.Hwmon(Drive, "nvme", ("temp1_input", "33850"), ("temp1_label", "Composite"));

        machine.Files.ForgetAccess();

        return machine;
    }

    /// <summary>
    /// A desktop with an NVIDIA card on NVIDIA's own driver: Ryzen 9 5900X (12 cores, 24 threads,
    /// two core complex dies) on the out-of-tree zenpower driver, a GeForce RTX 3080, two NVMe
    /// drives and two SATA disks on one controller, an ITE Super-I/O chip, and RAPL counters an
    /// administrator made readable.
    /// </summary>
    /// <param name="rebooted">The same machine as another boot numbers it.</param>
    /// <param name="raplReadable">Whether the service may read the energy counters.</param>
    public static LinuxMachine NvidiaDesktop(bool rebooted = false, bool raplReadable = true)
    {
        var machine = new LinuxMachine(hwmonNumbers: rebooted ? [3, 5, 0, 4, 2, 1] : null);

        machine.Kernel("6.11.5-arch1-1");
        machine.Processor(
            "AuthenticAMD",
            "AMD Ryzen 9 5900X 12-Core Processor",
            [.. Enumerable.Range(0, 12).Select(core => new SimulatedCore(core, [core, core + 12]))]);

        machine.CpuTimes([.. Enumerable.Range(0, 24).Select(cpu => (cpu, 20_000L, 80_000L))]);
        machine.Memory(total: 65_780_244, free: 40_211_456, available: 55_574_528, cached: 12_582_912, swapTotal: 0, swapFree: 0);

        machine.Hwmon(
            AmdCpuDevice,
            "zenpower",
            ("temp1_input", "55250"),
            ("temp1_label", "Tdie"),
            ("temp2_input", "55250"),
            ("temp2_label", "Tctl"),
            ("temp3_input", "52500"),
            ("temp3_label", "Tccd1"),
            ("temp4_input", "49750"),
            ("temp4_label", "Tccd2"),
            ("in1_input", "1331"),
            ("in1_label", "SVI2_Core"),
            ("in2_input", "1087"),
            ("in2_label", "SVI2_SoC"),
            ("curr1_input", "21500"),
            ("curr1_label", "SVI2_C_Core"),
            ("curr2_input", "9100"),
            ("curr2_label", "SVI2_C_SoC"),
            ("power1_input", "28616500"),
            ("power1_label", "SVI2_P_Core"),
            ("power2_input", "9891700"),
            ("power2_label", "SVI2_P_SoC"));

        // No hwmon chip and no telemetry file below the device: that is the whole point.
        machine.GraphicsCard(GeForceCard, "nvidia", 0x10de, 0x2206, 0xa1);
        machine.Text(
            "/proc/driver/nvidia/gpus/0000:01:00.0/information",
            "Model: \t\t NVIDIA GeForce RTX 3080",
            "IRQ:   \t\t 91",
            "GPU UUID: \t GPU-00000000-0000-0000-0000-000000000000",
            "Video BIOS: \t 94.02.42.00.a8",
            "Bus Type: \t PCIe",
            "Bus Location: \t 0000:01:00.0",
            "Device Minor: \t 0");

        machine.Rapl("intel-rapl:0", "package-0", 12_000_000_000, 65_532_610_987, raplReadable);
        machine.Rapl("intel-rapl:0:0", "core", 8_000_000_000, 65_532_610_987, raplReadable);

        machine.Hwmon(
            "/sys/devices/platform/it87.2624",
            "it8688",
            ("temp1_input", "36000"),
            ("temp2_input", "44000"),
            ("fan1_input", "934"),
            ("in0_input", "1020"));

        // Two NVMe drives: which of them is nvme0 is decided by which answers first.
        var first = $"/sys/devices/pci0000:00/0000:00:01.2/0000:02:00.0/nvme/nvme{(rebooted ? 1 : 0)}";
        var second = $"/sys/devices/pci0000:00/0000:00:01.3/0000:04:00.0/nvme/nvme{(rebooted ? 0 : 1)}";

        machine.Attribute($"{first}/model", "Samsung SSD 980 PRO 1TB");
        machine.Attribute($"{second}/model", "WD_BLACK SN850X 2000GB");
        machine.Hwmon(first, "nvme", ("temp1_input", "41850"), ("temp1_label", "Composite"));
        machine.Hwmon(second, "nvme", ("temp1_input", "44850"), ("temp1_label", "Composite"));

        // Two SATA disks on one controller: one PCI address for both.
        const string Sata = "/sys/devices/pci0000:00/0000:00:08.3/0000:07:00.0";

        machine.Attribute($"{Sata}/ata1/host0/target0:0:0/0:0:0:0/model", "ST4000DM004-2CV1");
        machine.Attribute($"{Sata}/ata2/host1/target1:0:0/1:0:0:0/model", "WDC WD40EZAZ-00S");
        machine.Hwmon($"{Sata}/ata1/host0/target0:0:0/0:0:0:0", "drivetemp", ("temp1_input", "31000"));
        machine.Hwmon($"{Sata}/ata2/host1/target1:0:0/1:0:0:0", "drivetemp", ("temp1_input", "33000"));

        machine.Files.ForgetAccess();

        return machine;
    }
}
