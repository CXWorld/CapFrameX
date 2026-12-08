using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Input.Tests;

/// <summary>
/// The Windows hotkey backend: how a gesture becomes what <c>RegisterHotKey</c> takes, and
/// registration on the real message thread. No key is pressed here: injecting keys would type into
/// whatever window has the focus.
/// </summary>
public sealed class Win32HotkeyBackendTests
{
    [Theory]
    [InlineData("F11", 0x4000u, 0x7Au)]
    [InlineData("Alt+R", 0x4001u, 0x52u)]
    [InlineData("Ctrl+Shift+F9", 0x4006u, 0x78u)]
    [InlineData("Win+Num5", 0x4008u, 0x65u)]
    [InlineData("Ctrl+PageUp", 0x4002u, 0x21u)]
    [InlineData("F24", 0x4000u, 0x87u)]
    [InlineData("7", 0x4000u, 0x37u)]
    public void Gestures_translate_to_modifiers_with_no_repeat_and_a_virtual_key(string text, uint modifiers, uint key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.True(Win32HotkeyBackend.TryTranslate(gesture, out var actualModifiers, out var actualKey));

        Assert.Equal(modifiers, actualModifiers);
        Assert.Equal(key, actualKey);
    }

    [Fact]
    public async Task A_gesture_registers_once_is_refused_while_taken_and_registers_again_once_released()
    {
        // A combination nobody uses, so the test does not take a hotkey from the user.
        const string Gesture = "Ctrl+Alt+Shift+F24";
        await using var backend = new Win32HotkeyBackend();

        var first = await backend.RegisterAsync(Gesture, () => { });
        var taken = await Assert.ThrowsAsync<InvalidOperationException>(async () => await backend.RegisterAsync(Gesture, () => { }));

        Assert.Contains("already taken", taken.Message);

        await first.DisposeAsync();
        var again = await backend.RegisterAsync(Gesture, () => { });
        await again.DisposeAsync();
    }

    [Fact]
    public async Task Nonsense_is_refused_before_Windows_is_asked()
    {
        await using var backend = new Win32HotkeyBackend();

        await Assert.ThrowsAsync<ArgumentException>(async () => await backend.RegisterAsync("Hyper+F1", () => { }));
    }
}
