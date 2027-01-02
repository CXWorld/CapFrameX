using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>
/// What kind of hardware a hwmon chip is, judged by its name.
/// </summary>
/// <remarks>
/// A chip's <c>name</c> is its driver's, or the model a driver for a family of chips detected
/// (<c>nct6775</c> reports <c>nct6799</c>, <c>it87</c> reports <c>it8688</c>); the kernel says
/// nothing else about what a chip is for. The lists below are the drivers a desktop or a laptop
/// that plays games commonly loads. They are a best effort and only decide where a chip is listed
/// and under which icon: a chip they do not know is "other" and reads all the same.
/// </remarks>
internal static class HwmonClassifier
{
    private static readonly string[] Storage = ["nvme", "drivetemp"];

    // Temperature sensors on memory modules: DDR5 SPD hubs and the JC-42.4 sensors of DDR3/DDR4.
    private static readonly string[] Memory = ["spd5118", "jc42"];

    // Processor drivers the CPU reader does not take over, because their readings have no
    // counterpart among the names of the Windows source.
    private static readonly string[] Cpu = ["k8temp", "via_cputemp", "fam15h_power", "cpu_thermal", "zenergy", "amd_energy"];

    // A graphics driver whose card was not found under /sys/class/drm.
    private static readonly string[] Gpu = ["amdgpu", "radeon", "nouveau", "i915", "xe"];

    private static readonly string[] Network =
    [
        "iwlwifi", "mt76", "mt79", "ath9", "ath1", "rtw", "r8169", "igb", "igc", "ixgbe", "i40e", "ice_", "mlx",
        "bnxt", "tg3", "e1000", "atlantic", "brcmf",
    ];

    // Super-I/O chips (Nuvoton, ITE, Winbond, Fintek, SMSC), embedded controllers and the ACPI
    // and WMI drivers of board and laptop makers.
    private static readonly string[] Motherboard =
    [
        "nct", "it8", "it9", "w83", "f718", "f81", "f75", "sch5", "smsc", "pc87", "dme1737", "lm", "adt7",
        "asus", "gigabyte", "msi", "dell", "hp", "thinkpad", "lenovo", "ideapad", "legion", "acer",
        "acpitz", "pch_", "applesmc", "surface", "oxp", "steamdeck", "jupiter", "cros_ec", "framework",
        "system76", "tuxedo", "gpd", "ayaneo", "prom21_xhci",
    ];

    /// <summary>The class of a chip and the first part of its hardware id.</summary>
    /// <remarks>
    /// The first part is what the shared sensor statistics tell the kind of a capture's hardware
    /// by (<c>CaptureSensorStatistics.KindOf</c>), so each class has one it recognises.
    /// </remarks>
    public static (HardwareClass Class, string Segment) Classify(string chipName)
    {
        var name = chipName.Trim().ToLowerInvariant();

        if (Storage.Contains(name))
        {
            return (HardwareClass.Storage, name == "nvme" ? "nvme" : "storage");
        }

        if (Memory.Contains(name))
        {
            return (HardwareClass.Memory, "memory");
        }

        if (Cpu.Contains(name))
        {
            return (HardwareClass.Cpu, "cpu-hwmon");
        }

        if (Gpu.Any(prefix => name == prefix || name.StartsWith(prefix + "_", StringComparison.Ordinal)))
        {
            return (HardwareClass.GpuOther, "gpu-hwmon");
        }

        if (name.Contains("psu", StringComparison.Ordinal))
        {
            return (HardwareClass.Psu, "psu");
        }

        // A battery's chip carries the name of its power supply: BAT0, BAT1, BATT.
        if (name.StartsWith("bat", StringComparison.Ordinal))
        {
            return (HardwareClass.Battery, "battery");
        }

        if (Network.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return (HardwareClass.Network, "network");
        }

        if (Motherboard.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return (HardwareClass.Motherboard, "motherboard");
        }

        return (HardwareClass.Other, "hwmon");
    }
}
