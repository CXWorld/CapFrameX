using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;
using System.Windows.Media;

namespace CapFrameX.MVVM.Converter
{
    /// <summary>
    /// The brush for a text in an overlay color (hex without '#') on the background of the page. Overlay
    /// colors are chosen for a dark panel over a game: white and yellow names vanish on a light page,
    /// dark blue ones on a dark page. Such a color is moved towards black or white until it can be read.
    /// </summary>
    public sealed class ReadableColorConverter : IMultiValueConverter
    {
        // WCAG asks for 3:1 for large text and signs; more would wash out the red of AMD's names.
        public const double MinimumContrast = 3;

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var background = (values.ElementAtOrDefault(1) as SolidColorBrush)?.Color ?? Colors.Black;
            return TryParse(values.ElementAtOrDefault(0) as string, out var color)
                ? new SolidColorBrush(MakeReadable(color, background))
                : new SolidColorBrush(MakeReadable(Colors.White, background));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();

        private static Color MakeReadable(Color color, Color background)
        {
            color.A = 255;
            var end = GetLuminance(background) > 0.18 ? Colors.Black : Colors.White;
            for (double share = 0; share < 1; share += 0.05)
            {
                var candidate = Mix(color, end, share);
                if (GetContrast(candidate, background) >= MinimumContrast)
                    return candidate;
            }

            return end;
        }

        public static double GetContrast(Color first, Color second)
        {
            double a = GetLuminance(first), b = GetLuminance(second);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        private static double GetLuminance(Color color)
        {
            static double Linear(byte channel)
            {
                double value = channel / 255d;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        private static Color Mix(Color color, Color end, double share)
        {
            byte Channel(byte from, byte to) => (byte)Math.Round(from + (to - from) * share);
            return Color.FromRgb(Channel(color.R, end.R), Channel(color.G, end.G), Channel(color.B, end.B));
        }

        private static bool TryParse(string text, out Color color)
        {
            color = default;
            text = text?.Trim().TrimStart('#');
            if (text == null || (text.Length != 6 && text.Length != 8) || !text.All(Uri.IsHexDigit))
                return false;
            color = (Color)ColorConverter.ConvertFromString("#" + text);
            return true;
        }
    }
}
