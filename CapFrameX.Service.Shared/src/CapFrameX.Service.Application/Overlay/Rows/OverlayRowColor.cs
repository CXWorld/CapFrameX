using System.Globalization;
using System.Text.Json.Nodes;

namespace CapFrameX.Service.Application.Overlay.Rows;

/// <summary>A colour of a row: opaque, since a row has nothing behind it but the game.</summary>
/// <param name="Red">Red.</param>
/// <param name="Green">Green.</param>
/// <param name="Blue">Blue.</param>
public readonly record struct OverlayRowColor(byte Red, byte Green, byte Blue)
{
    // What is darker than the first is made as light as the second. Designs write dark on their bright tiles, which rows do not have.
    private const double Dark = 0.18;
    private const double Light = 0.32;

    /// <summary>Six digits, as RTSS takes them.</summary>
    public string Hex => $"{Red:X2}{Green:X2}{Blue:X2}";

    /// <summary>The colour, or a lighter one of the same hue where it could not be read over a game.</summary>
    public OverlayRowColor Readable()
    {
        if (Luminance >= Dark)
        {
            return this;
        }

        var (hue, saturation, lightness) = Hsl;

        while (lightness < 1)
        {
            lightness = Math.Min(1, lightness + 0.02);

            if (Of(hue, saturation, lightness) is { } lighter && lighter.Luminance >= Light)
            {
                return lighter;
            }
        }

        return new OverlayRowColor(255, 255, 255);
    }

    /// <summary>Reads <c>#RRGGBB</c> or <c>#RRGGBBAA</c>.</summary>
    /// <param name="node">The colour of a widget.</param>
    /// <param name="alpha">How opaque it is, 0 to 255.</param>
    internal static OverlayRowColor? Read(JsonNode? node, out int alpha)
    {
        alpha = 255;

        if (node is not JsonValue value || !value.TryGetValue<string>(out var text) || text.Length is not (7 or 9) || text[0] != '#'
            || !uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        if (text.Length == 9)
        {
            alpha = (int)(number & 0xFF);
            number >>= 8;
        }

        return new OverlayRowColor((byte)(number >> 16), (byte)(number >> 8), (byte)number);
    }

    private double Luminance
    {
        get
        {
            return (0.2126 * Linear(Red)) + (0.7152 * Linear(Green)) + (0.0722 * Linear(Blue));

            static double Linear(byte part) => part / 255.0 is var value && value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }

    private (double Hue, double Saturation, double Lightness) Hsl
    {
        get
        {
            var (red, green, blue) = (Red / 255.0, Green / 255.0, Blue / 255.0);
            var (most, least) = (Math.Max(red, Math.Max(green, blue)), Math.Min(red, Math.Min(green, blue)));
            var (span, lightness) = (most - least, (most + least) / 2);

            if (span == 0)
            {
                return (0, 0, lightness);
            }

            var hue = most == red ? ((green - blue) / span) + (green < blue ? 6 : 0) : most == green ? ((blue - red) / span) + 2 : ((red - green) / span) + 4;

            return (hue / 6, span / (1 - Math.Abs((2 * lightness) - 1)), lightness);
        }
    }

    private static OverlayRowColor Of(double hue, double saturation, double lightness)
    {
        var span = saturation * Math.Min(lightness, 1 - lightness);

        return new OverlayRowColor(Part(0), Part(8), Part(4));

        byte Part(double shift)
        {
            var at = (shift + (hue * 12)) % 12;

            return (byte)Math.Round(255 * Math.Clamp(lightness - (span * Math.Max(-1, Math.Min(Math.Min(at - 3, 9 - at), 1))), 0, 1));
        }
    }
}
