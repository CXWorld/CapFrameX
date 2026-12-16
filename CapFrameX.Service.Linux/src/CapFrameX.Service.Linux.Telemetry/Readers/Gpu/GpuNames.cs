using System.Globalization;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// What a graphics device is called.
/// </summary>
/// <remarks>
/// <para>
/// The kernel knows a card by its PCI ids and has no product name for it; the names are in files
/// that user space keeps. Tried in this order:
/// </para>
/// <list type="number">
/// <item>NVIDIA's driver says the model itself, in <c>/proc/driver/nvidia/gpus/&lt;address&gt;/information</c>.</item>
/// <item>
/// <c>/usr/share/libdrm/amdgpu.ids</c>, the list libdrm ships for Radeon cards: device id,
/// revision, marketing name. It is what tells an RX 7900 XT from an RX 7900 XTX, which share a
/// device id.
/// </item>
/// <item>
/// The PCI id database, <c>pci.ids</c>, where the distribution puts it. Its names are the
/// chip's, with the products in brackets ("Navi 21 [Radeon RX 6800/6800 XT / 6900 XT]"); the
/// bracket is taken where there is one.
/// </item>
/// <item>The vendor and the ids, "AMD GPU (1002:744c)".</item>
/// </list>
/// <para>
/// None of these files has to exist, and where they are differs between distributions; the paths
/// below are the ones of Debian, Fedora and Arch as far as known. A machine without them reads
/// its sensors all the same, under the last form of the name.
/// </para>
/// </remarks>
internal static class GpuNames
{
    private const string AmdProducts = "/usr/share/libdrm/amdgpu.ids";

    private static readonly string[] PciDatabases =
    [
        "/usr/share/hwdata/pci.ids",
        "/usr/share/misc/pci.ids",
        "/usr/share/pci.ids",
    ];

    /// <summary>The card's name, with its vendor in front.</summary>
    public static string Resolve(DiscoveryContext context, GpuCard card)
    {
        var vendor = card.VendorId switch
        {
            GpuCard.Amd => "AMD",
            GpuCard.Intel => "Intel",
            GpuCard.Nvidia => "NVIDIA",
            _ => null,
        };

        string? product = null;

        if (card.Driver == "nvidia")
        {
            product = NvidiaModel(context.FileSystem.ReadText($"/proc/driver/nvidia/gpus/{card.Address}/information").Text);
        }

        if (product is null && card is { VendorId: GpuCard.Amd, DeviceId: { } amdModel, Revision: { } revision })
        {
            product = AmdProduct(context.ReadStatic(AmdProducts), amdModel, revision);
        }

        if (product is null && card is { VendorId: { } vendorId, DeviceId: { } model })
        {
            foreach (var database in PciDatabases)
            {
                product = PciProduct(context.ReadStatic(database), vendorId, model);

                if (product is not null)
                {
                    break;
                }
            }
        }

        if (product is null)
        {
            var ids = card is { VendorId: { } v, DeviceId: { } d }
                ? $" ({v.ToString("x4", CultureInfo.InvariantCulture)}:{d.ToString("x4", CultureInfo.InvariantCulture)})"
                : string.Empty;

            return $"{vendor ?? card.Driver} GPU{ids}".Trim();
        }

        return vendor is null || product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase)
            ? product
            : $"{vendor} {product}";
    }

    private static string? NvidiaModel(string? information)
    {
        if (information is null)
        {
            return null;
        }

        foreach (var line in information.AsSpan().EnumerateLines())
        {
            if (line.StartsWith("Model:", StringComparison.Ordinal) && line[6..].Trim() is { Length: > 0 } model)
            {
                return model.ToString();
            }
        }

        return null;
    }

    private static string? AmdProduct(string? products, int device, int revision)
    {
        if (products is null)
        {
            return null;
        }

        // "744C,	CC,	AMD Radeon RX 7900 XT" - and comments, and a version line without commas.
        foreach (var line in products.AsSpan().EnumerateLines())
        {
            if (line.IsEmpty || line[0] == '#')
            {
                continue;
            }

            var first = line.IndexOf(',');
            var second = first < 0 ? -1 : line[(first + 1)..].IndexOf(',');

            if (second < 0)
            {
                continue;
            }

            second += first + 1;

            if (int.TryParse(line[..first].Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var listedDevice)
                && int.TryParse(line[(first + 1)..second].Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var listedRevision)
                && listedDevice == device
                && listedRevision == revision
                && line[(second + 1)..].Trim() is { Length: > 0 } name)
            {
                return name.ToString();
            }
        }

        return null;
    }

    private static string? PciProduct(string? database, int vendor, int device)
    {
        if (database is null)
        {
            return null;
        }

        // A vendor is a line "10de  NVIDIA Corporation" at the margin, its devices follow with one
        // tab, their subsystems with two.
        var inVendor = false;

        foreach (var line in database.AsSpan().EnumerateLines())
        {
            if (line.IsEmpty || line[0] == '#')
            {
                continue;
            }

            if (line[0] != '\t')
            {
                if (inVendor)
                {
                    break;
                }

                inVendor = IsId(line, vendor);

                continue;
            }

            if (!inVendor || line.Length < 2 || line[1] == '\t' || !IsId(line[1..], device))
            {
                continue;
            }

            var name = line[5..].Trim();
            var open = name.LastIndexOf('[');
            var close = name.LastIndexOf(']');

            return (open >= 0 && close > open + 1 ? name[(open + 1)..close] : name).Trim().ToString();
        }

        return null;
    }

    private static bool IsId(ReadOnlySpan<char> line, int id) =>
        line.Length > 4
        && char.IsWhiteSpace(line[4])
        && int.TryParse(line[..4], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var listed)
        && listed == id;
}
