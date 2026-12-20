using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Capture.Hotkeys;

/// <summary>What the keys of a <see cref="HotkeyGesture"/> are on Linux.</summary>
/// <remarks>
/// Each key has two names there: the keysym (<c>X11/keysymdef.h</c>), which a keyboard layout gives to
/// a key, and the input code (<c>linux/input-event-codes.h</c>), which is its place on the keyboard.
/// </remarks>
public static class LinuxKeys
{
    private const uint FirstFunctionKeysym = 0xffbe;
    private const uint FirstKeypadDigitKeysym = 0xffb0;

    // The input codes run along the rows of a US keyboard.
    private static readonly (uint First, string Keys)[] Rows =
    [
        (2, "1234567890"),
        (16, "QWERTYUIOP"),
        (30, "ASDFGHJKL"),
        (44, "ZXCVBNM"),
    ];

    private static readonly uint[] KeypadDigits = [82, 79, 80, 81, 75, 76, 77, 71, 72, 73];

    private static readonly Dictionary<string, (uint Keysym, uint KeyCode)> Named = new()
    {
        ["Space"] = (0x20, 57),
        ["Enter"] = (0xff0d, 28),
        ["Tab"] = (0xff09, 15),
        ["Escape"] = (0xff1b, 1),
        ["Backspace"] = (0xff08, 14),
        ["Insert"] = (0xff63, 110),
        ["Delete"] = (0xffff, 111),
        ["Home"] = (0xff50, 102),
        ["End"] = (0xff57, 107),
        ["PageUp"] = (0xff55, 104),
        ["PageDown"] = (0xff56, 109),
        ["Up"] = (0xff52, 103),
        ["Down"] = (0xff54, 108),
        ["Left"] = (0xff51, 105),
        ["Right"] = (0xff53, 106),
        ["Pause"] = (0xff13, 119),
        ["ScrollLock"] = (0xff14, 70),
        ["PrintScreen"] = (0xff61, 99),
        ["NumLock"] = (0xff7f, 69),
        ["CapsLock"] = (0xffe5, 58),
        ["Multiply"] = (0xffaa, 55),
        ["Add"] = (0xffab, 78),
        ["Subtract"] = (0xffad, 74),
        ["Decimal"] = (0xffae, 83),
        ["Divide"] = (0xffaf, 98),
    };

    /// <summary>Describes a gesture for the layers.</summary>
    /// <param name="gesture">The gesture.</param>
    /// <param name="id">The number its presses are to be reported with.</param>
    /// <param name="hotkey">The combination when this returns <c>true</c>.</param>
    public static bool TryTranslate(HotkeyGesture gesture, uint id, out LayerHotkey hotkey)
    {
        var (keysym, keyCode) = Find(gesture.Key);

        hotkey = new LayerHotkey(id, Modifiers(gesture.Modifiers), keysym, keyCode);

        return keyCode != 0;
    }

    private static uint Modifiers(HotkeyModifiers modifiers) =>
        (modifiers.HasFlag(HotkeyModifiers.Ctrl) ? LayerProtocol.ModifierCtrl : 0)
        | (modifiers.HasFlag(HotkeyModifiers.Alt) ? LayerProtocol.ModifierAlt : 0)
        | (modifiers.HasFlag(HotkeyModifiers.Shift) ? LayerProtocol.ModifierShift : 0)
        | (modifiers.HasFlag(HotkeyModifiers.Win) ? LayerProtocol.ModifierSuper : 0);

    private static (uint Keysym, uint KeyCode) Find(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return default;
        }

        if (Named.TryGetValue(key, out var named))
        {
            return named;
        }

        if (key.Length == 1)
        {
            foreach (var (first, keys) in Rows)
            {
                if (keys.IndexOf(key[0]) is >= 0 and var place)
                {
                    // Letters and digits are their own keysyms, the letters in lower case.
                    return (char.ToLowerInvariant(key[0]), first + (uint)place);
                }
            }

            return default;
        }

        if (key[0] == 'F' && int.TryParse(key.AsSpan(1), out var function) && function is >= 1 and <= 24)
        {
            var keyCode = function switch { <= 10 => 58 + function, <= 12 => 76 + function, _ => 170 + function };

            return (FirstFunctionKeysym + (uint)function - 1, (uint)keyCode);
        }

        return key.Length == 4 && key.StartsWith("Num", StringComparison.Ordinal) && char.IsAsciiDigit(key[3])
            ? (FirstKeypadDigitKeysym + key[3] - '0', KeypadDigits[key[3] - '0'])
            : default;
    }
}
