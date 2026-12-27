using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Tests.Records;
using CapFrameX.Service.Contracts.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Application.Tests.Settings;

/// <summary>That nothing the user has set is lost by way of the file.</summary>
public sealed class SettingsFileTests
{
    [Fact]
    public async Task Changes_made_at_once_are_all_there_after_a_restart()
    {
        await using var library = await Library.CreateAsync();

        for (var round = 0; round < 25; round++)
        {
            var (theme, window, factor) = (round % 2 == 0 ? "dark" : "light", 500 + round, 2 + round / 10d);

            await Task.WhenAll(
                Task.Run(() => library.Settings.ApplyAsync(new AppSettingsPatch(Appearance: new AppearanceSettingsPatch(theme)))),
                Task.Run(() => library.Settings.ApplyAsync(new AppSettingsPatch(Analysis: new AnalysisSettingsPatch(MovingAverageWindowSize: window)))),
                Task.Run(() => library.Settings.ApplyAsync(new AppSettingsPatch(Analysis: new AnalysisSettingsPatch(StutteringFactor: factor)))));

            var after = AfterARestart(library);
            Assert.Equal((theme, window, factor), (after.Appearance.Theme, after.Analysis.MovingAverageWindowSize, after.Analysis.StutteringFactor));
        }
    }

    [Fact]
    public async Task A_damaged_file_is_kept_when_the_first_change_replaces_it()
    {
        await using var library = await Library.CreateAsync();
        Directory.CreateDirectory(library.ConfigurationDirectory);
        const string cutOff = """{ "theme": "dark", "stutteringFac""";
        File.WriteAllText(library.Settings.Path, cutOff);

        Assert.Equal(library.Settings.Defaults.Appearance, library.Settings.Current.Appearance);
        Assert.Equal(cutOff, File.ReadAllText(library.Settings.Path));

        await library.Settings.ApplyAsync(new AppSettingsPatch(Appearance: new AppearanceSettingsPatch("light")));
        await library.Settings.ApplyAsync(new AppSettingsPatch(Appearance: new AppearanceSettingsPatch("dark")));

        Assert.Equal(cutOff, File.ReadAllText(Path.Combine(library.ConfigurationDirectory, SettingsStore.DamagedFileName)));
        Assert.Equal("dark", AfterARestart(library).Appearance.Theme);
    }

    [Fact]
    public async Task A_file_that_is_held_for_a_moment_is_waited_for()
    {
        // Linux keeps nobody out of an open file, so it is read at once there.
        await using var library = await Library.CreateAsync();
        await library.Settings.ApplyAsync(new AppSettingsPatch(Appearance: new AppearanceSettingsPatch("light")));

        var held = new FileStream(library.Settings.Path, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Delay(400).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);

        Assert.Equal("light", AfterARestart(library).Appearance.Theme);
        await release;
    }

    private static AppSettingsDto AfterARestart(Library library) =>
        ActivatorUtilities.CreateInstance<SettingsStore>(library.Services).Current;
}
