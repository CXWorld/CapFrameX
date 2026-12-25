using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Tests.Records;
using CapFrameX.Service.Contracts.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Application.Tests.Settings;

/// <summary>Who is asked at the first start, and that nobody is asked twice.</summary>
public sealed class WelcomeSettingsTests
{
    [Fact]
    public async Task Somebody_without_settings_is_new()
    {
        await using var library = await Library.CreateAsync();

        Assert.False(library.Settings.Current.Welcome!.Answered);
        Assert.False(File.Exists(library.Settings.Path));
    }

    [Theory]
    [InlineData("""{ "importOffered": true, "theme": "dark" }""")]
    [InlineData("{}")]
    [InlineData("not even settings")]
    public async Task Somebody_whose_settings_are_from_before_the_page_is_not(string settings)
    {
        await using var library = await Library.CreateAsync();
        Directory.CreateDirectory(library.ConfigurationDirectory);
        File.WriteAllText(library.Settings.Path, settings);

        Assert.True(library.Settings.Current.Welcome!.Answered);
    }

    [Fact]
    public async Task A_setting_changed_before_the_answer_does_not_make_an_old_user_of_a_new_one()
    {
        await using var library = await Library.CreateAsync();

        await library.Settings.ApplyAsync(new AppSettingsPatch(Appearance: new AppearanceSettingsPatch("dark")));

        Assert.False(library.Settings.Current.Welcome!.Answered);
        Assert.False(AfterARestart(library).Welcome!.Answered);
    }

    [Fact]
    public async Task The_answer_and_the_mode_are_remembered()
    {
        await using var library = await Library.CreateAsync();

        await library.Settings.ApplyAsync(new AppSettingsPatch(
            Window: new WindowSettingsPatch(AppModes.Capture),
            Welcome: new WelcomeSettingsPatch(Answered: true)));

        var after = AfterARestart(library);
        Assert.Equal((true, AppModes.Capture, false), (after.Welcome!.Answered, after.Window.Mode, after.Import.Offered));
        Assert.False(library.Settings.Defaults.Welcome!.Answered);
    }

    [Fact]
    public async Task What_CapFrameX_1_left_in_the_same_folder_makes_nobody_an_old_user()
    {
        await using var library = await Library.CreateAsync();
        Directory.CreateDirectory(library.ConfigurationDirectory);
        File.WriteAllText(Path.Combine(library.ConfigurationDirectory, "AppSettings.json"), "{}");

        Assert.False(library.Settings.Current.Welcome!.Answered);
    }

    private static AppSettingsDto AfterARestart(Library library) =>
        ActivatorUtilities.CreateInstance<SettingsStore>(library.Services).Current;
}
