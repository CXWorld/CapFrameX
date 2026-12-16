using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// One graphics device as the DRM subsystem lists it: <c>/sys/class/drm/cardN</c>.
/// </summary>
/// <remarks>
/// <c>cardN/device</c> is the device the card belongs to, for a graphics card its PCI function,
/// with the attributes every PCI device has (<c>vendor</c>, <c>device</c>, <c>revision</c>,
/// <c>uevent</c>) and those its driver adds. <c>uevent</c> names the driver and the PCI address in
/// one read (<c>DRIVER=amdgpu</c>, <c>PCI_ID=1002:744C</c>, <c>PCI_SLOT_NAME=0000:03:00.0</c>). The
/// card's hwmon chip is a directory below the device, <c>device/hwmon/hwmonN</c>.
/// <para>
/// The card's number is a counter like every other: with a firmware framebuffer in the way the
/// only graphics card of a machine is <c>card1</c>, and two cards trade numbers between boots.
/// What identifies a card is its PCI address.
/// </para>
/// </remarks>
/// <param name="CardPath">The card's directory, <c>/sys/class/drm/card1</c>.</param>
/// <param name="Driver">The kernel driver bound to the device: <c>amdgpu</c>, <c>i915</c>, <c>xe</c>, <c>nvidia</c>, <c>nouveau</c>; empty when none is.</param>
/// <param name="VendorId">The PCI vendor id, when it is a PCI device.</param>
/// <param name="DeviceId">The PCI device id.</param>
/// <param name="Revision">The PCI revision, which tells the models of one device id apart.</param>
/// <param name="Address">The PCI address, or the device's name where it is none.</param>
/// <param name="Parent">The name of the device above it in the kernel's device tree: the bridge it is behind, or the host bridge <c>pci0000:00</c>.</param>
/// <param name="Hwmon">The hwmon chips below the device.</param>
/// <param name="DeviceFiles">The names in the device's directory.</param>
internal sealed record GpuCard(
    string CardPath,
    string Driver,
    int? VendorId,
    int? DeviceId,
    int? Revision,
    string Address,
    string Parent,
    IReadOnlyList<HwmonChip> Hwmon,
    IReadOnlySet<string> DeviceFiles)
{
    // Where every Ryzen with graphics has them: behind the processor's internal bridge to bus A.
    private const string AmdInternalBridge = "0000:00:08.1";

    /// <summary>PCI vendor id of AMD's graphics.</summary>
    public const int Amd = 0x1002;

    /// <summary>PCI vendor id of Intel.</summary>
    public const int Intel = 0x8086;

    /// <summary>PCI vendor id of NVIDIA.</summary>
    public const int Nvidia = 0x10de;

    /// <summary>The device's directory, <c>/sys/class/drm/card1/device</c>.</summary>
    public string DevicePath => $"{CardPath}/device";

    /// <summary>Whether the device is on the PCI bus.</summary>
    public bool IsPci => VendorId is not null;

    /// <summary>Whether the driver put a file of that name into the device's directory.</summary>
    public bool Has(string deviceFile) => DeviceFiles.Contains(deviceFile);

    /// <summary>The hardware class, by vendor as the Windows source tells graphics cards apart.</summary>
    public HardwareClass Class => VendorId switch
    {
        Amd => HardwareClass.GpuAmd,
        Intel => HardwareClass.GpuIntel,
        Nvidia => HardwareClass.GpuNvidia,
        _ => HardwareClass.GpuOther,
    };

    /// <summary>The card's hardware id, <c>/gpu-amd/0000-03-00.0</c>.</summary>
    public string HardwareId => Class switch
    {
        HardwareClass.GpuAmd => $"/gpu-amd/{DeviceIdentity.Slug(Address)}",
        HardwareClass.GpuIntel => $"/gpu-intel/{DeviceIdentity.Slug(Address)}",
        HardwareClass.GpuNvidia => $"/gpu-nvidia/{DeviceIdentity.Slug(Address)}",
        _ => $"/gpu/{DeviceIdentity.Slug(Address)}",
    };

    /// <summary>
    /// Whether the card is probably the processor's integrated GPU, which is listed after a
    /// graphics card: the shared report reads a capture's first GPU.
    /// </summary>
    /// <remarks>
    /// The kernel has no attribute that says so; where the device sits does. A graphics card is in
    /// a slot, behind a root port, on a bus of its own. A GPU on the root bus itself is part of the
    /// processor or the chipset - Intel's is always 00:02.0 there - and the graphics of a Ryzen are
    /// behind the processor's internal bridge 00:08.1. That is how such machines are known to be
    /// laid out, not something a document of the kernel promises. Which GPU renders the captured
    /// game is a different question, which only the Vulkan layer can answer (validation plan, T7).
    /// </remarks>
    public bool IsIntegratedLikely =>
        IsPci && (Parent.StartsWith("pci", StringComparison.Ordinal) || (VendorId == Amd && Parent == AmdInternalBridge));

    /// <summary>Reads a card, or <c>null</c> when the directory has no device.</summary>
    public static GpuCard? TryRead(ILinuxFileSystem fileSystem, HwmonCatalog hwmon, string cardPath)
    {
        var device = $"{cardPath}/device";

        if (!fileSystem.Exists(device))
        {
            return null;
        }

        var events = ParseEvents(fileSystem.ReadText($"{device}/uevent").Text);
        var files = fileSystem.ListDirectory(device).ToHashSet(StringComparer.Ordinal);

        var driver = events.GetValueOrDefault("DRIVER")
            ?? (files.Contains("driver") ? DeviceIdentity.LastComponent(fileSystem.Canonicalize($"{device}/driver")) : string.Empty);

        int? vendor = null;
        int? model = null;

        if (events.GetValueOrDefault("PCI_ID")?.Split(':') is [var vendorText, var modelText])
        {
            vendor = Numbers.ParseHex(vendorText);
            model = Numbers.ParseHex(modelText);
        }

        vendor ??= files.Contains("vendor") ? Numbers.ParseHex(fileSystem.ReadTrimmed($"{device}/vendor")) : null;
        model ??= files.Contains("device") ? Numbers.ParseHex(fileSystem.ReadTrimmed($"{device}/device")) : null;

        var place = fileSystem.Canonicalize(device);
        var address = events.GetValueOrDefault("PCI_SLOT_NAME") ?? DeviceIdentity.LastComponent(place);
        var above = place.LastIndexOf('/');

        var chips = files.Contains("hwmon")
            ? fileSystem.ListDirectory($"{device}/hwmon")
                .Where(HwmonCatalog.IsChipDirectory)
                .Select(entry => hwmon.ByEntry(entry) ?? HwmonChip.TryRead(fileSystem, $"{device}/hwmon/{entry}"))
                .OfType<HwmonChip>()
                .OrderBy(chip => chip.Name, StringComparer.Ordinal)
                .ToArray()
            : [];

        return new GpuCard(
            cardPath,
            driver,
            vendor,
            model,
            files.Contains("revision") ? Numbers.ParseHex(fileSystem.ReadTrimmed($"{device}/revision")) : null,
            address,
            above > 0 ? DeviceIdentity.LastComponent(place[..above]) : string.Empty,
            chips,
            files);
    }

    private static Dictionary<string, string> ParseEvents(string? text)
    {
        var events = new Dictionary<string, string>(StringComparer.Ordinal);

        if (text is null)
        {
            return events;
        }

        foreach (var line in text.AsSpan().EnumerateLines())
        {
            var equals = line.IndexOf('=');

            if (equals > 0)
            {
                events[line[..equals].Trim().ToString()] = line[(equals + 1)..].Trim().ToString();
            }
        }

        return events;
    }
}
