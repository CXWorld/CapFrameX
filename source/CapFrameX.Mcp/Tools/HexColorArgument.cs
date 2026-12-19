using System;
using System.Linq;

namespace CapFrameX.Mcp.Tools
{
    internal static class HexColorArgument
    {
        // Null and empty pass: callers decide what an empty color means.
        public static void Validate(string color, string parameterName)
        {
            if (color == null || color.Length == 0)
                return;
            if ((color.Length != 6 && color.Length != 8) || !color.All(Uri.IsHexDigit))
            {
                throw new ArgumentException(
                    "Color must be empty or contain exactly 6 or 8 hexadecimal RGB/ARGB digits without '#'.",
                    parameterName);
            }
        }

        public static string NormalizeArgb(string color)
        {
            string upper = color.ToUpperInvariant();
            return upper.Length == 6 ? "FF" + upper : upper;
        }
    }
}
