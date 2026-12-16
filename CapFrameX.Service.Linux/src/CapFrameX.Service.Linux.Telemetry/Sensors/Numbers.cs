using System.Globalization;

namespace CapFrameX.Service.Linux.Telemetry.Sensors;

/// <summary>Reading the kernel's numbers, and turning its units into the catalogue's.</summary>
internal static class Numbers
{
    /// <summary>Bytes in a gibibyte, the "GB" of the catalogue as on Windows.</summary>
    public const double BytesPerGigabyte = 1024d * 1024d * 1024d;

    /// <summary>Kibibytes in a gibibyte; <c>/proc/meminfo</c> counts in kibibytes and writes "kB".</summary>
    public const double KilobytesPerGigabyte = 1024d * 1024d;

    /// <summary>A whole number in a file's text, or <c>null</c>.</summary>
    public static long? ParseInteger(string? text) =>
        text is not null
        && long.TryParse(text.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    /// <summary>A hexadecimal number with or without <c>0x</c>, as the PCI attributes write ids.</summary>
    public static int? ParseHex(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var span = text.AsSpan().Trim();

        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            span = span[2..];
        }

        return int.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>
    /// A raw value divided into the catalogue's unit: millidegrees by 1000, microwatts by a
    /// million. A power of ten divides into the decimal the kernel meant, so nothing is rounded.
    /// </summary>
    public static double? Scale(long? raw, double divisor) => raw is { } value ? value / divisor : null;

    /// <summary>
    /// A computed value - a share, a quotient by 1024 - rounded to the places that mean something,
    /// so the catalogue carries 21.457 and not 21.456703186035156.
    /// </summary>
    public static double? Round(double? value, int digits) =>
        value is { } number && double.IsFinite(number) ? Math.Round(number, digits, MidpointRounding.AwayFromZero) : null;

    /// <summary>The highest of the values that exist, or <c>null</c> when none does.</summary>
    public static double? Max(IEnumerable<double?> values)
    {
        double? highest = null;

        foreach (var value in values)
        {
            if (value is { } number && (highest is null || number > highest))
            {
                highest = number;
            }
        }

        return highest;
    }

    /// <summary>The mean of the values that exist, or <c>null</c> when none does.</summary>
    public static double? Average(IEnumerable<double?> values)
    {
        var sum = 0d;
        var count = 0;

        foreach (var value in values)
        {
            if (value is { } number)
            {
                sum += number;
                count++;
            }
        }

        return count == 0 ? null : sum / count;
    }

    /// <summary>
    /// The CPU numbers of a kernel CPU list, <c>0-3,8,10-11</c>
    /// (Documentation/admin-guide/cputopology.rst); empty when the text is none.
    /// </summary>
    public static IReadOnlyList<int> ParseCpuList(string? text)
    {
        var cpus = new List<int>();

        if (string.IsNullOrWhiteSpace(text))
        {
            return cpus;
        }

        foreach (var part in text.Trim().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = part.IndexOf('-');

            if (dash < 0)
            {
                if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var single))
                {
                    cpus.Add(single);
                }

                continue;
            }

            if (int.TryParse(part.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out var first)
                && int.TryParse(part.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var last)
                && last >= first
                && last - first < 4096)
            {
                for (var cpu = first; cpu <= last; cpu++)
                {
                    cpus.Add(cpu);
                }
            }
        }

        return cpus;
    }
}
