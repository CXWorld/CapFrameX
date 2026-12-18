using System.Text.RegularExpressions;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// CPU and GPU names for narrow overlay fields: trademarks, vendor words and clock, core count or
/// graphics suffixes go, the model stays. "Intel(R) Arc(TM) 140V GPU (16GB)" is "Arc 140V", "AMD
/// Ryzen 7 9800X3D 8-Core Processor" is "R7 9800X3D".
/// </summary>
/// <remarks>
/// A port of CapFrameX 1.x's <c>HardwareShortNames</c>, so a design shows the same name in both. Added
/// for Linux: "Laptop GPU" and a memory size go as well, which drivers there put into the name
/// ("NVIDIA RTX A2000 8GB Laptop GPU" is "RTX A2000").
/// </remarks>
public static partial class HardwareShortNames
{
    /// <summary>The short name of a GPU.</summary>
    /// <param name="name">The full name.</param>
    public static string Gpu(string name)
    {
        var tokens = Tokens(name);

        while (tokens.Count > 1 && Is(tokens[0], "NVIDIA", "GeForce", "AMD", "ATI", "Intel"))
        {
            tokens.RemoveAt(0);
        }

        // "Radeon RX 9070 XT" is known as "RX 9070 XT"; an integrated "Radeon 890M" keeps its brand.
        if (tokens.Count > 2 && Is(tokens[0], "Radeon") && tokens[1].StartsWith("RX", StringComparison.OrdinalIgnoreCase))
        {
            tokens.RemoveAt(0);
        }

        // "Arc 140V GPU", "UHD Graphics 770": the word only stays when it is all that names the model.
        var model = tokens.Where(token => !Is(token, "Graphics", "GPU", "Laptop") && !MemorySize().IsMatch(token)).ToList();

        return Join(model.Count >= 2 ? model : tokens, name);
    }

    /// <summary>The short name of a processor.</summary>
    /// <param name="name">The full name.</param>
    public static string Cpu(string name)
    {
        var tokens = Tokens(CpuSuffix().Replace(name, string.Empty));

        if (tokens.Any(token => token.Any(char.IsDigit)))
        {
            tokens.RemoveAll(token => Is(token, "CPU", "Processor") || CoreCount().IsMatch(token));
        }

        // 12th to 14th generation Core CPUs are named "13th Gen Intel(R) Core(TM) i7-13700K".
        if (tokens.Count > 2 && Ordinal().IsMatch(tokens[0]) && Is(tokens[1], "Gen"))
        {
            tokens.RemoveRange(0, 2);
        }

        while (tokens.Count > 1 && Is(tokens[0], "Intel", "AMD"))
        {
            tokens.RemoveAt(0);
        }

        // "Core i5-14600K" is "i5-14600K", "Core Ultra 7 258V" is "Ultra 7 258V".
        if (tokens.Count > 1 && Is(tokens[0], "Core") && (Is(tokens[1], "Ultra") || IntelCoreModel().IsMatch(tokens[1])))
        {
            tokens.RemoveAt(0);
        }

        // "Ryzen 7 9800X3D" is "R7 9800X3D", "Ryzen AI 9 HX 370" is "AI 9 HX 370".
        if (tokens.Count > 2 && Is(tokens[0], "Ryzen"))
        {
            if (tokens[1].Length == 1 && char.IsDigit(tokens[1][0]))
            {
                tokens[1] = "R" + tokens[1];
                tokens.RemoveAt(0);
            }
            else if (Is(tokens[1], "AI"))
            {
                tokens.RemoveAt(0);
            }
        }

        return Join(tokens, name);
    }

    private static List<string> Tokens(string name) =>
        [.. Parenthesized().Replace(Marks().Replace(name, " "), " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static string Join(List<string> tokens, string name) => tokens.Count == 0 ? name.Trim() : string.Join(' ', tokens);

    private static bool Is(string token, params ReadOnlySpan<string> words)
    {
        foreach (var word in words)
        {
            if (string.Equals(token, word, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"\((?:R|TM|C)\)|[\u00AE\u2122\u00A9]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marks();

    [GeneratedRegex(@"\([^)]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex Parenthesized();

    [GeneratedRegex(@"\s+(?:CPU\s+)?@.*$|\s+(?:w/|with)\s+Radeon.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CpuSuffix();

    [GeneratedRegex(@"^(?:\d+|Dual|Quad|Six|Eight|Ten|Twelve|Sixteen)-Cores?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreCount();

    [GeneratedRegex(@"^\d+(?:st|nd|rd|th)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ordinal();

    [GeneratedRegex(@"^i\d-", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelCoreModel();

    [GeneratedRegex(@"^\d+GB$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MemorySize();
}
