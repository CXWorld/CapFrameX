using System.Text;
using System.Text.RegularExpressions;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>
/// The part of a sensor id that says which device it is, taken from where the device sits and
/// never from a number the kernel hands out while it boots.
/// </summary>
/// <remarks>
/// <para>
/// <c>hwmon3</c>, <c>card1</c>, <c>nvme0</c> and <c>i2c-7</c> are counters: they follow the order
/// in which drivers and devices came up, and two drives or two graphics cards trade them between
/// boots. What stays is the place - a PCI address (<c>0000:03:00.0</c>, fixed by the slot and the
/// firmware's bus numbering), the name of a platform device (<c>coretemp.0</c>, <c>nct6775.656</c>,
/// where the number is the package or the chip's port), the address of a device on an I2C bus
/// (<c>0051</c>, the slot of a memory module).
/// </para>
/// <para>
/// So the token is the last PCI address on the device's path where there is one - for a drive
/// that is its controller, which leaves <c>nvme/nvme0</c> out - with the I2C address added for a
/// device behind an SMBus controller, and otherwise the device's own name. Two devices that still
/// come out alike (two disks on one SATA controller) are told apart by a running number in the
/// order of their paths, which is stable as long as the hardware is.
/// </para>
/// <para>
/// An assumption the tests cannot prove: that PCI addresses are the same after every boot. They
/// are assigned by the firmware and change when a card is added or moved, as they would for any
/// other tool that names devices by them.
/// </para>
/// </remarks>
internal static partial class DeviceIdentity
{
    /// <summary>The token of the device at a path, in the characters an id may hold; empty for an empty path.</summary>
    public static string Token(string devicePath)
    {
        var parts = devicePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            return string.Empty;
        }

        var last = parts[^1];
        var pci = parts.LastOrDefault(part => PciAddress().IsMatch(part));
        var client = I2cClient().Match(last);

        if (client.Success)
        {
            // "7-0051": bus 7 is a counter, address 0x51 is the slot.
            var address = $"i2c-{client.Groups["address"].Value}";

            return Slug(pci is null ? address : $"{pci}-{address}");
        }

        return Slug(pci ?? last);
    }

    /// <summary>The last component of a path, or the path when it has none.</summary>
    public static string LastComponent(string path)
    {
        var trimmed = path.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');

        return slash < 0 ? trimmed : trimmed[(slash + 1)..];
    }

    /// <summary>
    /// A text in lower case with everything but letters, digits, dots, underscores and hyphens
    /// turned into hyphens: <c>0000:03:00.0</c> reads <c>0000-03-00.0</c>. An id is a path, and its
    /// parts end up in URLs and in keys.
    /// </summary>
    public static string Slug(string text)
    {
        var slug = new StringBuilder(text.Length);

        foreach (var character in text.Trim().ToLowerInvariant())
        {
            var kept = character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' ? character : '-';

            if (kept != '-' || (slug.Length > 0 && slug[^1] != '-'))
            {
                slug.Append(kept);
            }
        }

        return slug.ToString().TrimEnd('-');
    }

    [GeneratedRegex(@"^[0-9a-f]{4}:[0-9a-f]{2}:[0-9a-f]{2}\.[0-9a-f]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PciAddress();

    [GeneratedRegex(@"^\d+-(?<address>[0-9a-f]{4})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex I2cClient();
}
