using System;
using System.Collections.Generic;
using CapFrameX.Contracts.Configuration;
using CapFrameX.OSD.Interop;

namespace CapFrameX.OSD.Integration
{
    /// <summary>The native text style of the classic layout (bold text, outline, graph frames) derived from the settings.</summary>
    public static class ClassicTextStyle
    {
        private const uint OpaqueBlack = 0x000000FFu;

        public static IReadOnlyCollection<string> SettingKeys { get; } = new[]
        {
            nameof(IAppConfiguration.OsdBoldText),
            nameof(IAppConfiguration.OsdTextOutline),
            nameof(IAppConfiguration.OsdTextOutlineColor),
            nameof(IAppConfiguration.OsdTextOutlineWidth),
            nameof(IAppConfiguration.OsdFramelessGraphs)
        };

        public static OsdTextStyle From(IAppConfiguration configuration)
        {
            // Opaque whatever the setting says: a translucent outline costs one Direct2D layer per
            // text in every frame, inside the game as well.
            uint rgba = OsdColor.FromCapFrameXHex(configuration.OsdTextOutlineColor, OpaqueBlack) | 0xFFu;
            int width = Math.Clamp(configuration.OsdTextOutlineWidth, 1, 2);
            return new OsdTextStyle(configuration.OsdBoldText, configuration.OsdTextOutline, rgba, width,
                configuration.OsdFramelessGraphs);
        }
    }
}
