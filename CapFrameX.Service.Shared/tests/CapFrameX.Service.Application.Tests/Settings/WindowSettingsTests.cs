using System.Text.Json;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Tests.Settings;

/// <summary>
/// The window section: which app mode the frontend opens with (UI plan 4a).
/// </summary>
public sealed class WindowSettingsTests
{
    [Fact]
    public void The_full_window_is_the_mode_until_the_user_switches()
    {
        Assert.Equal(AppModes.Full, new PersistedSettings().Window.Mode);
    }

    [Theory]
    [InlineData("capture", "capture")]
    [InlineData("Overlay", "overlay")]
    [InlineData("FULL", "full")]
    public void A_known_mode_is_kept_in_the_spelling_the_frontend_uses(string asked, string kept)
    {
        var validation = SettingsValidator.Validate(
            new PersistedSettings(),
            new AppSettingsPatch(Window: new WindowSettingsPatch(asked)));

        Assert.True(validation.IsValid);
        Assert.Equal(kept, validation.Result!.Window.Mode);
    }

    [Fact]
    public void A_mode_the_frontend_has_no_window_for_is_refused_and_nothing_changes()
    {
        var current = new PersistedSettings { Window = { Mode = AppModes.Capture } };

        var validation = SettingsValidator.Validate(
            current,
            new AppSettingsPatch(
                Appearance: new AppearanceSettingsPatch("dark"),
                Window: new WindowSettingsPatch("kiosk")));

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, error => error.Contains("'kiosk' is not an app mode"));
        Assert.Equal(AppModes.Capture, current.Window.Mode);
        Assert.Equal("system", current.Theme);
    }

    [Fact]
    public void Another_section_leaves_the_mode_alone()
    {
        var current = new PersistedSettings { Window = { Mode = AppModes.Overlay } };

        var result = SettingsValidator.Validate(
            current,
            new AppSettingsPatch(Appearance: new AppearanceSettingsPatch("light"))).Result!;

        Assert.Equal(AppModes.Overlay, result.Window.Mode);
    }

    [Fact]
    public void A_patch_works_on_a_copy_of_the_section()
    {
        var current = new PersistedSettings();

        var result = SettingsValidator.Validate(
            current,
            new AppSettingsPatch(Window: new WindowSettingsPatch(AppModes.Capture))).Result!;

        Assert.NotSame(current.Window, result.Window);
        Assert.Equal(AppModes.Full, current.Window.Mode);
    }

    [Fact]
    public void The_window_opens_where_it_was_left_until_the_user_says_otherwise()
    {
        var current = new PersistedSettings { Window = { Mode = AppModes.Capture } };

        var off = SettingsValidator.Validate(current, new AppSettingsPatch(Window: new WindowSettingsPatch(RememberPlacement: false))).Result!;
        var after = SettingsValidator.Validate(off, new AppSettingsPatch(Window: new WindowSettingsPatch(AppModes.Overlay))).Result!;

        Assert.True(current.Window.Describe().RememberPlacement);
        Assert.False(off.Window.Describe().RememberPlacement);
        Assert.Equal(AppModes.Capture, off.Window.Mode);
        Assert.False(after.Window.RememberPlacement);
        Assert.False(SettingsValidator.Copy(after).Window.RememberPlacement);
    }

    [Fact]
    public void A_window_section_from_before_the_setting_remembers()
    {
        var read = JsonSerializer.Deserialize<PersistedSettings>(
            """{ "window": { "mode": "capture" } }""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.True(read.Window.Describe().RememberPlacement);
    }

    [Fact]
    public void A_settings_file_from_before_the_section_opens_in_the_full_window()
    {
        var read = JsonSerializer.Deserialize<PersistedSettings>(
            """{ "theme": "dark", "adaptToDesktop": false }""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Equal(AppModes.Full, read.Window.Mode);
        Assert.Equal(AppModes.Full, read.Window.Describe().Mode);
    }

    [Fact]
    public void A_section_written_as_null_still_copies_as_the_full_window()
    {
        var read = JsonSerializer.Deserialize<PersistedSettings>(
            """{ "window": null }""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Equal(AppModes.Full, SettingsValidator.Copy(read).Window.Mode);
    }
}
