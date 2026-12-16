using System.Text.Json;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Tests.Settings;

/// <summary>
/// The comparison section: which saved set was open last, so the view opens it again after a
/// restart.
/// </summary>
public sealed class ComparisonSettingsTests
{
    private static readonly Guid Set = Guid.Parse("7b0f3f4e-0d55-4a43-9a52-0c7c7c2f5a11");

    [Fact]
    public void No_set_is_remembered_until_one_is_opened()
    {
        Assert.Null(new PersistedSettings().Comparison.LastSetId);
        Assert.Null(new PersistedSettings().Comparison.Describe().LastSetId);
    }

    [Fact]
    public void The_set_that_is_open_is_remembered()
    {
        var validation = SettingsValidator.Validate(
            new PersistedSettings(),
            new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(Set)));

        Assert.True(validation.IsValid);
        Assert.Equal(Set, validation.Result!.Comparison.LastSetId);
    }

    [Fact]
    public void Letting_go_of_the_set_takes_a_word_of_its_own()
    {
        var current = new PersistedSettings { Comparison = { LastSetId = Set } };

        // A field left out is left alone, so a patch that names no set keeps the one remembered.
        var untouched = SettingsValidator.Validate(current, new AppSettingsPatch(Comparison: new ComparisonSettingsPatch())).Result!;
        var forgotten = SettingsValidator.Validate(
            current,
            new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(ForgetLastSet: true))).Result!;

        Assert.Equal(Set, untouched.Comparison.LastSetId);
        Assert.Null(forgotten.Comparison.LastSetId);
    }

    [Fact]
    public void Forgetting_comes_before_remembering_in_one_patch()
    {
        var other = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var current = new PersistedSettings { Comparison = { LastSetId = Set } };

        var result = SettingsValidator.Validate(
            current,
            new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(other, ForgetLastSet: true))).Result!;

        Assert.Equal(other, result.Comparison.LastSetId);
    }

    [Fact]
    public void The_empty_identity_names_no_set_and_is_refused_with_the_whole_patch()
    {
        var current = new PersistedSettings { Comparison = { LastSetId = Set } };

        var validation = SettingsValidator.Validate(
            current,
            new AppSettingsPatch(
                Appearance: new AppearanceSettingsPatch("dark"),
                Comparison: new ComparisonSettingsPatch(Guid.Empty)));

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, error => error.Contains("comparison.lastSetId has to name a set"));
        Assert.Equal(Set, current.Comparison.LastSetId);
        Assert.Equal("system", current.Theme);
    }

    [Fact]
    public void Another_section_leaves_the_remembered_set_alone()
    {
        var current = new PersistedSettings { Comparison = { LastSetId = Set } };

        var result = SettingsValidator.Validate(
            current,
            new AppSettingsPatch(Appearance: new AppearanceSettingsPatch("light"))).Result!;

        Assert.Equal(Set, result.Comparison.LastSetId);
        Assert.NotSame(current.Comparison, result.Comparison);
    }

    [Fact]
    public void A_patch_of_the_section_alone_is_not_an_empty_patch()
    {
        Assert.False(new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(Set)).IsEmpty);
        Assert.True(new AppSettingsPatch().IsEmpty);
    }

    [Fact]
    public void A_settings_file_from_before_the_section_remembers_no_set()
    {
        var read = JsonSerializer.Deserialize<PersistedSettings>(
            """{ "theme": "dark", "adaptToDesktop": false }""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Null(read.Comparison.LastSetId);
    }

    [Fact]
    public void A_section_written_as_null_still_copies_as_none_remembered()
    {
        var read = JsonSerializer.Deserialize<PersistedSettings>(
            """{ "comparison": null }""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Null(SettingsValidator.Copy(read).Comparison.LastSetId);
    }

    [Fact]
    public void The_remembered_set_survives_the_settings_file()
    {
        var format = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var written = JsonSerializer.Serialize(new PersistedSettings { Comparison = { LastSetId = Set } }, format);

        Assert.Equal(Set, JsonSerializer.Deserialize<PersistedSettings>(written, format)!.Comparison.LastSetId);
    }
}
