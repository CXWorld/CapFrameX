using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CapFrameX.Service.Application.Overlay.Rows;

/// <summary>The values of a refresh, written as the design has them. What a key has no reading for is a dash.</summary>
public sealed partial class OverlayRowValues
{
    /// <summary>What stands for a reading that is not there.</summary>
    public const string None = "-";

    private readonly Dictionary<string, double> _numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

    private OverlayRowValues()
    {
    }

    /// <summary>Nothing has a reading.</summary>
    public static OverlayRowValues Empty { get; } = new();

    /// <summary>Reads what the backend gets: a JSON object, key to number or text.</summary>
    /// <param name="valuesJson">The object.</param>
    public static OverlayRowValues Of(string valuesJson)
    {
        ArgumentNullException.ThrowIfNull(valuesJson);

        var values = new OverlayRowValues();

        try
        {
            using var document = JsonDocument.Parse(valuesJson);

            foreach (var value in document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.EnumerateObject() : default)
            {
                if (value.Value.ValueKind == JsonValueKind.Number && value.Value.TryGetDouble(out var number) && double.IsFinite(number))
                {
                    values._numbers[value.Name] = number;
                }
                else if (value.Value.ValueKind == JsonValueKind.String && value.Value.GetString() is { Length: > 0 } text)
                {
                    values._texts[value.Name] = text;
                }
            }
        }
        catch (JsonException)
        {
            // None of it is known then, which is what is shown.
        }

        return values;
    }

    /// <summary>The number of a key; <c>null</c> without one.</summary>
    /// <param name="key">The key.</param>
    public double? Number(string key) => _numbers.TryGetValue(key, out var number) ? number : null;

    /// <summary>The text of a key; <c>null</c> without one.</summary>
    /// <param name="key">The key.</param>
    public string? Text(string key) => _texts.GetValueOrDefault(key);

    /// <summary>Writes a reading, without its unit.</summary>
    /// <param name="number">The reading.</param>
    /// <param name="hasUnit">Whether its unit belongs behind it, which is so for a number alone.</param>
    public string Write(OverlayRowNumber number, out bool hasUnit)
    {
        ArgumentNullException.ThrowIfNull(number);

        hasUnit = false;

        if (Number(number.Key) is not { } raw)
        {
            return Text(number.Key) ?? None;
        }

        var value = raw * number.Scale;

        if (!double.IsFinite(value) || (number.Duration && Math.Abs(value) > 1e15))
        {
            return None;
        }

        hasUnit = number.Unit.Length > 0;

        if (number.Duration)
        {
            var seconds = (long)Math.Floor(Math.Abs(value));

            return string.Create(CultureInfo.InvariantCulture, $"{(value < 0 ? "-" : string.Empty)}{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}");
        }

        return Conversion().Replace(number.Format, match => match.Value == "%%" ? "%" : Convert(match, value), 1).Replace("%%", "%", StringComparison.Ordinal);
    }

    /// <summary>The colour of a reading's number now.</summary>
    /// <param name="reading">The reading.</param>
    public OverlayRowColor Color(OverlayRowReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        if (reading.Limits is not { } limits || Number(reading.Number.Key) is not { } value)
        {
            return reading.Color;
        }

        return limits.HigherIsBetter
            ? value >= limits.Warn ? limits.GoodColor : value >= limits.Bad ? limits.WarnColor : limits.BadColor
            : value <= limits.Warn ? limits.GoodColor : value <= limits.Bad ? limits.WarnColor : limits.BadColor;
    }

    /// <summary>How many digits a format has behind the point.</summary>
    /// <param name="format">A format of C.</param>
    public static int Digits(string format) =>
        Conversion().Match(format) is { Success: true } match && match.Groups["digits"] is { Success: true, Value: var digits } ? Math.Min(6, int.Parse(digits, CultureInfo.InvariantCulture)) : 0;

    private static string Convert(Match match, double value)
    {
        var digits = match.Groups["digits"] is { Success: true, Value: var given } ? Math.Min(15, int.Parse(given, CultureInfo.InvariantCulture)) : 6;
        var text = match.Groups["kind"].Value switch
        {
            "d" or "i" => value.ToString("F0", CultureInfo.InvariantCulture),
            "e" => value.ToString($"0.{new string('0', digits)}e+00", CultureInfo.InvariantCulture),
            "g" or "G" => value.ToString($"G{Math.Max(1, digits)}", CultureInfo.InvariantCulture),
            _ => value.ToString($"F{digits}", CultureInfo.InvariantCulture),
        };

        // What rounds to nothing is no negative nothing.
        text = text.StartsWith('-') && text.All(letter => letter is '-' or '0' or '.') ? text[1..] : text;

        return match.Groups["flags"].Value.Contains('+') && !text.StartsWith('-') ? "+" + text : text;
    }

    [GeneratedRegex(@"%%|%(?<flags>[-+ 0#]*)\d{0,3}(?:\.(?<digits>\d{1,2}))?l*(?<kind>[fFeEgGdi])", RegexOptions.CultureInvariant)]
    private static partial Regex Conversion();
}
