namespace CapFrameX.Service.Core.Platform;

/// <summary>Modifier keys of a hotkey gesture.</summary>
[Flags]
public enum HotkeyModifiers
{
    /// <summary>No modifier.</summary>
    None = 0,

    /// <summary>Control.</summary>
    Ctrl = 1 << 0,

    /// <summary>Alt.</summary>
    Alt = 1 << 1,

    /// <summary>Shift.</summary>
    Shift = 1 << 2,

    /// <summary>The Windows or Super key.</summary>
    Win = 1 << 3,
}

/// <summary>
/// A hotkey as the settings store it: modifiers and one key, platform-neutral, written
/// <c>Ctrl+Alt+Shift+Win+Key</c>.
/// </summary>
/// <remarks>
/// The service checks a gesture when the user sets it, rather than when a backend fails to register
/// it, so a typo is refused with a reason instead of silently leaving the capture without a hotkey.
/// Key names are the ones CapFrameX 1.x stored (<c>F11</c>, <c>Alt+R</c>); the 1.x spelling
/// <c>Control</c> is read as <c>Ctrl</c>. What a platform can register is its backend's business.
/// </remarks>
/// <param name="Modifiers">The modifier keys.</param>
/// <param name="Key">The key, in its canonical spelling: <c>F11</c>, <c>R</c>, <c>7</c>, <c>Num7</c>, <c>PageUp</c>.</param>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, string Key)
{
    private static readonly string[] NamedKeys =
    [
        "Space", "Enter", "Tab", "Escape", "Backspace", "Insert", "Delete", "Home", "End", "PageUp", "PageDown",
        "Up", "Down", "Left", "Right", "Pause", "ScrollLock", "PrintScreen", "NumLock", "CapsLock",
        "Multiply", "Add", "Subtract", "Decimal", "Divide",
    ];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Esc"] = "Escape",
        ["Return"] = "Enter",
        ["Ins"] = "Insert",
        ["Del"] = "Delete",
        ["PgUp"] = "PageUp",
        ["Prior"] = "PageUp",
        ["PgDn"] = "PageDown",
        ["Next"] = "PageDown",
        ["Scroll"] = "ScrollLock",
        ["PrtSc"] = "PrintScreen",
        ["Snapshot"] = "PrintScreen",
        ["Back"] = "Backspace",
    };

    /// <summary>Reads a gesture.</summary>
    /// <param name="text">For example <c>F11</c>, <c>ctrl + shift + f9</c> or <c>Control+Alt+X</c>.</param>
    /// <param name="gesture">The gesture when this returns <c>true</c>.</param>
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries);

        if (parts.Any(part => part.Length == 0))
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;

        for (var i = 0; i < parts.Length - 1; i++)
        {
            var modifier = parts[i].ToLowerInvariant() switch
            {
                "ctrl" or "control" or "strg" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" or "super" or "meta" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };

            if (modifier == HotkeyModifiers.None || modifiers.HasFlag(modifier))
            {
                return false;
            }

            modifiers |= modifier;
        }

        if (!TryKey(parts[^1], out var key))
        {
            return false;
        }

        gesture = new HotkeyGesture(modifiers, key);

        return true;
    }

    /// <summary>Reads a gesture and writes it back in its canonical spelling.</summary>
    /// <param name="text">The gesture as somebody typed it.</param>
    /// <param name="normalized">The canonical spelling when this returns <c>true</c>.</param>
    public static bool TryNormalize(string? text, out string normalized)
    {
        normalized = string.Empty;

        if (!TryParse(text, out var gesture))
        {
            return false;
        }

        normalized = gesture.ToString();

        return true;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var parts = new List<string>(5);

        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Win))
        {
            parts.Add("Win");
        }

        parts.Add(Key);

        return string.Join('+', parts);
    }

    private static bool TryKey(string text, out string key)
    {
        key = string.Empty;

        // F1 to F24.
        if (text.Length is 2 or 3 && (text[0] is 'F' or 'f') && int.TryParse(text.AsSpan(1), out var function)
            && function is >= 1 and <= 24 && text[1] != '0')
        {
            key = "F" + function;

            return true;
        }

        if (text.Length == 1 && char.IsAsciiLetterOrDigit(text[0]))
        {
            key = text.ToUpperInvariant();

            return true;
        }

        // The keypad's digits: Num0, NumPad0.
        foreach (var prefix in new[] { "NumPad", "Num" })
        {
            if (text.Length == prefix.Length + 1 && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && char.IsAsciiDigit(text[^1]))
            {
                key = "Num" + text[^1];

                return true;
            }
        }

        if (Aliases.TryGetValue(text, out var alias))
        {
            key = alias;

            return true;
        }

        var named = NamedKeys.FirstOrDefault(name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));

        if (named is not null)
        {
            key = named;

            return true;
        }

        return false;
    }
}
