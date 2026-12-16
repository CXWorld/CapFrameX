using System.Text.RegularExpressions;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// The graphics cards and integrated GPUs: finds them under <c>/sys/class/drm</c> and hands each
/// to the reader of its kernel driver.
/// </summary>
/// <remarks>
/// <para>
/// The directory holds one entry per card, <c>card0</c>, <c>card1</c>, and one per connector of
/// each, <c>card1-DP-1</c>, <c>card1-HDMI-A-1</c>, besides the render nodes. Only the cards are
/// devices. A card that is not on the PCI bus and has no hwmon chip - the firmware framebuffer, a
/// virtual GPU - is not hardware anybody benchmarks and is passed over.
/// </para>
/// <para>
/// Every card has its own hardware id from its PCI address, so two cards of one model stay two
/// devices, and a card keeps its sensors' ids when the kernel numbers it differently. A card is
/// listed before an integrated GPU (<see cref="GpuCard.IsIntegratedLikely"/>).
/// </para>
/// <para>
/// A card none of whose readings the kernel publishes still gets a status with the reason, so
/// the source can say why a machine's graphics card has no sensors.
/// </para>
/// </remarks>
internal sealed partial class GpuReader : ITelemetryReader
{
    /// <summary>Where the kernel lists the graphics devices.</summary>
    public const string Root = "/sys/class/drm";

    // The first that knows the card's driver reads it; the last knows every driver.
    private static readonly IGpuDriver[] Drivers =
    [
        new AmdGpuDriver(),
        new IntelGpuDriver(),
        new NvidiaProprietaryGpuDriver(),
        new GenericGpuDriver(),
    ];

    /// <inheritdoc />
    public string Name => TelemetryReaders.Gpu;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var cards = context.FileSystem.ListDirectory(Root)
            .Where(entry => CardDirectory().IsMatch(entry))
            .Select(entry => GpuCard.TryRead(context.FileSystem, context.Hwmon, $"{Root}/{entry}"))
            .OfType<GpuCard>()
            .Where(card => card.IsPci || card.Hwmon.Count > 0)
            .GroupBy(card => card.HardwareId, StringComparer.Ordinal)
            .Select(same => same.OrderBy(card => card.CardPath, StringComparer.Ordinal).First())
            .OrderBy(card => card.IsIntegratedLikely)
            .ThenBy(card => card.Address, StringComparer.Ordinal)
            .ToArray();

        foreach (var card in cards)
        {
            var hardware = new HardwareInfo(card.HardwareId, GpuNames.Resolve(context, card), card.Class);
            var before = context.Sensors.Count;

            // Taken whether or not the driver's reader uses them, so no chip of a graphics card
            // shows up a second time among the mainboard's.
            foreach (var chip in card.Hwmon)
            {
                context.Hwmon.Claim(chip);
            }

            var reason = Drivers.First(driver => driver.Handles(card)).Discover(card, hardware, context);

            if (context.Sensors.Count > before)
            {
                context.Report(Name, hardware.Name, hardware.Id);
            }
            else
            {
                context.ReportUnavailable(
                    Name,
                    hardware.Name,
                    reason ?? $"{hardware.Name} has no sensors here: its driver publishes none through the kernel.",
                    hardware.Id);
            }
        }
    }

    [GeneratedRegex(@"^card\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex CardDirectory();
}
