using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Hotkeys;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Tests.Hotkeys;

/// <summary>
/// The keys of a gesture as Linux names them. The expected numbers are those of
/// <c>X11/keysymdef.h</c> and <c>linux/input-event-codes.h</c>.
/// </summary>
public sealed class LinuxKeysTests
{
    [Theory]
    [InlineData("F1", 0xffbe, 59)]
    [InlineData("F10", 0xffc7, 68)]
    [InlineData("F11", 0xffc8, 87)]
    [InlineData("F12", 0xffc9, 88)]
    [InlineData("F13", 0xffca, 183)]
    [InlineData("F24", 0xffd5, 194)]
    [InlineData("1", '1', 2)]
    [InlineData("0", '0', 11)]
    [InlineData("Q", 'q', 16)]
    [InlineData("P", 'p', 25)]
    [InlineData("A", 'a', 30)]
    [InlineData("L", 'l', 38)]
    [InlineData("Z", 'z', 44)]
    [InlineData("M", 'm', 50)]
    [InlineData("R", 'r', 19)]
    [InlineData("Num0", 0xffb0, 82)]
    [InlineData("Num7", 0xffb7, 71)]
    [InlineData("Num5", 0xffb5, 76)]
    [InlineData("PageUp", 0xff55, 104)]
    [InlineData("Pause", 0xff13, 119)]
    [InlineData("PrintScreen", 0xff61, 99)]
    [InlineData("Divide", 0xffaf, 98)]
    public void A_key_has_its_keysym_and_its_place(string key, int keysym, int keyCode)
    {
        Assert.True(HotkeyGesture.TryParse(key, out var gesture));
        Assert.True(LinuxKeys.TryTranslate(gesture, 9, out var hotkey));
        Assert.Equal(new LayerHotkey(9, 0, (uint)keysym, (uint)keyCode), hotkey);
    }

    [Fact]
    public void Every_modifier_is_a_bit_of_its_own()
    {
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+Shift+Win+F9", out var gesture));
        Assert.True(LinuxKeys.TryTranslate(gesture, 1, out var hotkey));
        Assert.Equal(15u, hotkey.Modifiers);

        Assert.True(HotkeyGesture.TryParse("Shift+F9", out gesture));
        Assert.True(LinuxKeys.TryTranslate(gesture, 1, out hotkey));
        Assert.Equal(LayerProtocol.ModifierShift, hotkey.Modifiers);
    }

    /// <summary>A gesture the settings take must not be one the backend then refuses.</summary>
    [Fact]
    public void Every_key_a_gesture_can_name_is_there_and_no_two_are_the_same()
    {
        string[] named =
        [
            "Space", "Enter", "Tab", "Escape", "Backspace", "Insert", "Delete", "Home", "End", "PageUp", "PageDown",
            "Up", "Down", "Left", "Right", "Pause", "ScrollLock", "PrintScreen", "NumLock", "CapsLock",
            "Multiply", "Add", "Subtract", "Decimal", "Divide",
        ];
        var keys = named
            .Concat(Enumerable.Range(1, 24).Select(number => $"F{number}"))
            .Concat(Enumerable.Range(0, 10).SelectMany(digit => new[] { $"{digit}", $"Num{digit}" }))
            .Concat(Enumerable.Range('A', 26).Select(letter => $"{(char)letter}"))
            .ToList();

        var hotkeys = keys.Select(key =>
        {
            Assert.True(HotkeyGesture.TryParse(key, out var gesture), key);
            Assert.True(LinuxKeys.TryTranslate(gesture, 0, out var hotkey), key);

            return hotkey;
        }).ToList();

        Assert.Equal(keys.Count, hotkeys.Select(hotkey => hotkey.Keysym).Distinct().Count());
        Assert.Equal(keys.Count, hotkeys.Select(hotkey => hotkey.KeyCode).Distinct().Count());
        Assert.All(hotkeys, hotkey => Assert.InRange(hotkey.KeyCode, 1u, 247u));
    }

    [Fact]
    public void Nothing_is_no_key() => Assert.False(LinuxKeys.TryTranslate(default, 0, out _));
}
