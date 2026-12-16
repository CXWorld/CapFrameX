using System.Text.RegularExpressions;
using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>
/// The hwmon chips of the machine, and which reader took which.
/// </summary>
/// <remarks>
/// Every chip is in <c>/sys/class/hwmon</c>, whatever it belongs to: the processor's temperature
/// driver, a graphics card's, a drive's, the mainboard's. The CPU reader and the GPU reader claim
/// theirs, so their readings appear with the processor and the card under the names the Windows
/// source uses; the generic reader lists the rest as it finds it.
/// <para>
/// The chips are kept in the order of their device paths. The order of the directory is the order
/// of the numbers, which is the order the drivers happened to load in.
/// </para>
/// </remarks>
internal sealed partial class HwmonCatalog(ILinuxFileSystem fileSystem)
{
    /// <summary>Where the kernel lists the chips.</summary>
    public const string Root = "/sys/class/hwmon";

    private readonly HashSet<HwmonChip> _claimed = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<HwmonChip>? _chips;

    /// <summary>Every chip; read when first asked for.</summary>
    public IReadOnlyList<HwmonChip> Chips => _chips ??= Read();

    /// <summary>The chips no reader has taken.</summary>
    public IEnumerable<HwmonChip> Unclaimed => Chips.Where(chip => !_claimed.Contains(chip));

    /// <summary>The chip in a directory of that name, <c>hwmon3</c>.</summary>
    public HwmonChip? ByEntry(string entry) => Chips.FirstOrDefault(chip => chip.Entry == entry);

    /// <summary>Whether a reader took the chip.</summary>
    public bool IsClaimed(HwmonChip chip) => _claimed.Contains(chip);

    /// <summary>Takes a chip, so the generic reader does not list it a second time.</summary>
    public void Claim(HwmonChip chip) => _claimed.Add(chip);

    /// <summary>Whether a directory name is a chip's.</summary>
    public static bool IsChipDirectory(string entry) => ChipDirectory().IsMatch(entry);

    private IReadOnlyList<HwmonChip> Read() =>
        [.. fileSystem.ListDirectory(Root)
            .Where(IsChipDirectory)
            .Select(entry => HwmonChip.TryRead(fileSystem, $"{Root}/{entry}"))
            .OfType<HwmonChip>()
            .OrderBy(chip => chip.DevicePath, StringComparer.Ordinal)
            .ThenBy(chip => chip.Name, StringComparer.Ordinal)
            .ThenBy(chip => chip.Channels.Count)];

    [GeneratedRegex(@"^hwmon\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex ChipDirectory();
}
