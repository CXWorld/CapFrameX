using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>One channel of a hwmon chip: <c>temp1</c>, <c>fan2</c>, <c>in0</c>.</summary>
/// <param name="Type">The channel's type as the file names spell it: <c>temp</c>, <c>fan</c>, <c>in</c>, <c>curr</c>, <c>power</c>, <c>energy</c>, <c>freq</c>, <c>pwm</c>.</param>
/// <param name="Number">Its number; the driver's own, which does not change between boots.</param>
/// <param name="Label">What the driver calls it, when it says: the content of <c>temp1_label</c>.</param>
/// <param name="Attributes">The attributes it has, by suffix: <c>input</c>, <c>average</c>, <c>label</c>; the empty suffix for a file without one, as <c>pwm1</c>.</param>
internal sealed record HwmonChannel(string Type, int Number, string? Label, IReadOnlySet<string> Attributes)
{
    /// <summary>Whether the channel has the attribute.</summary>
    public bool Has(string attribute) => Attributes.Contains(attribute);
}

/// <summary>
/// One hwmon chip: a directory under <c>/sys/class/hwmon</c> with a <c>name</c> and the readings
/// of one driver instance.
/// </summary>
/// <remarks>
/// The layout is the kernel's hwmon sysfs interface (Documentation/hwmon/sysfs-interface.rst):
/// <c>name</c> is the chip's name, and every reading is a file <c>{type}{number}_{attribute}</c>
/// holding one number - temperatures in millidegrees Celsius, voltages in millivolts, currents in
/// milliamperes, power in microwatts, energy in microjoules, fans in revolutions per minute,
/// frequencies in hertz, <c>pwmN</c> from 0 to 255.
/// <para>
/// Reading a chip here lists its directory and reads its name and labels, which are texts the
/// driver holds. No reading is read: some of them wake a sleeping graphics card or take
/// milliseconds on a slow bus, and discovering the hardware must do neither. Only the chips of
/// the mainboard are read then, by <see cref="MainboardSensors"/>.
/// </para>
/// </remarks>
internal sealed partial class HwmonChip
{
    private static readonly string[] TypeOrder = ["temp", "fan", "in", "curr", "power", "energy", "freq", "pwm"];

    private HwmonChip(string directory, string entry, string name, string devicePath, IReadOnlyList<HwmonChannel> channels)
    {
        Directory = directory;
        Entry = entry;
        Name = name;
        DevicePath = devicePath;
        Channels = channels;
    }

    /// <summary>The chip's directory as it was found: <c>/sys/class/hwmon/hwmon3</c>.</summary>
    public string Directory { get; }

    /// <summary>
    /// The directory's name, <c>hwmon3</c>. The number is given in the order the drivers
    /// registered and differs from boot to boot, so nothing stable is derived from it.
    /// </summary>
    public string Entry { get; }

    /// <summary>The chip's name: the driver's, or the model the driver detected (<c>nct6799</c>).</summary>
    public string Name { get; }

    /// <summary>
    /// Where the device the chip belongs to sits in the kernel's device tree, with every link
    /// followed: <c>/sys/devices/pci0000:00/0000:00:18.3</c>. Empty for a chip without a device.
    /// </summary>
    public string DevicePath { get; }

    /// <summary>The chip's channels, by type and number.</summary>
    public IReadOnlyList<HwmonChannel> Channels { get; }

    /// <summary>The channels of one type.</summary>
    public IEnumerable<HwmonChannel> OfType(string type) => Channels.Where(channel => channel.Type == type);

    /// <summary>The file of a channel's attribute.</summary>
    public string File(HwmonChannel channel, string attribute) =>
        attribute.Length == 0
            ? $"{Directory}/{channel.Type}{channel.Number.ToString(CultureInfo.InvariantCulture)}"
            : $"{Directory}/{channel.Type}{channel.Number.ToString(CultureInfo.InvariantCulture)}_{attribute}";

    /// <summary>Reads a chip, or <c>null</c> when the directory is none: it has no readable name.</summary>
    public static HwmonChip? TryRead(ILinuxFileSystem fileSystem, string directory)
    {
        if (fileSystem.ReadTrimmed($"{directory}/name") is not { Length: > 0 } name)
        {
            return null;
        }

        var attributes = new Dictionary<(string Type, int Number), HashSet<string>>();

        foreach (var file in fileSystem.ListDirectory(directory))
        {
            var match = Attribute().Match(file);

            if (!match.Success
                || !int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                continue;
            }

            var key = (match.Groups["type"].Value, number);

            if (!attributes.TryGetValue(key, out var found))
            {
                found = new HashSet<string>(StringComparer.Ordinal);
                attributes.Add(key, found);
            }

            found.Add(match.Groups["attribute"].Value);
        }

        var channels = attributes
            .OrderBy(channel => Array.IndexOf(TypeOrder, channel.Key.Type))
            .ThenBy(channel => channel.Key.Number)
            .Select(channel => new HwmonChannel(
                channel.Key.Type,
                channel.Key.Number,
                channel.Value.Contains("label")
                    && fileSystem.ReadTrimmed($"{directory}/{channel.Key.Type}{channel.Key.Number.ToString(CultureInfo.InvariantCulture)}_label") is { Length: > 0 } label
                        ? label
                        : null,
                channel.Value))
            .ToArray();

        var slash = directory.LastIndexOf('/');
        var device = $"{directory}/device";

        return new HwmonChip(
            directory,
            slash < 0 ? directory : directory[(slash + 1)..],
            name,
            fileSystem.Exists(device) ? fileSystem.Canonicalize(device) : string.Empty,
            channels);
    }

    [GeneratedRegex(@"^(?<type>temp|fan|in|curr|power|energy|freq|pwm)(?<n>\d{1,4})(?:_(?<attribute>[a-z0-9_]+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();
}
