using System.Text.Json;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Report;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Tests.Report;

/// <summary>The report section of the settings: the columns, their order and the two switches.</summary>
public sealed class ReportSettingsTests
{
    [Fact]
    public void A_new_installation_shows_the_default_columns_without_the_row_of_averages_or_pmd_power()
    {
        var described = new PersistedSettings().Report.Describe();

        Assert.Equal(ReportColumns.Default, described.Columns);
        Assert.False(described.ShowAverageRow);
        Assert.False(described.UsePmdValues);
    }

    [Fact]
    public void A_chosen_order_is_kept_as_chosen()
    {
        var validation = Validate(new ReportSettingsPatch(Columns: ["average", "cpuPower", "date", "p1"], ShowAverageRow: true));

        Assert.True(validation.IsValid);
        Assert.Equal(["average", "cpuPower", "date", "p1"], validation.Result!.Report.Describe().Columns);
        Assert.True(validation.Result.Report.ShowAverageRow);
    }

    [Fact]
    public void No_column_at_all_after_the_game_is_a_choice_too()
    {
        var validation = Validate(new ReportSettingsPatch(Columns: []));

        Assert.True(validation.IsValid);
        Assert.Empty(validation.Result!.Report.Describe().Columns);
    }

    [Theory]
    [InlineData("framerate")]
    [InlineData("game")]
    [InlineData("Average")]
    public void A_column_a_report_does_not_have_is_refused_and_nothing_changes(string key)
    {
        var current = new PersistedSettings();

        var validation = SettingsValidator.Validate(current, new AppSettingsPatch(
            Appearance: new AppearanceSettingsPatch("dark"),
            Report: new ReportSettingsPatch(Columns: ["average", key])));

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, error => error.Contains(key, StringComparison.Ordinal));
        Assert.Null(current.Report.Columns);
        Assert.Equal("system", current.Theme);
    }

    [Fact]
    public void A_column_named_twice_is_refused()
    {
        var validation = Validate(new ReportSettingsPatch(Columns: ["average", "p1", "average"]));

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, error => error.Contains("more than once", StringComparison.Ordinal));
    }

    [Fact]
    public void Resetting_puts_back_the_default_columns_and_follows_them_from_then_on()
    {
        var current = new PersistedSettings { Report = { Columns = ["average"], ShowAverageRow = true } };

        var validation = SettingsValidator.Validate(current, new AppSettingsPatch(Report: new ReportSettingsPatch(ResetColumns: true)));

        Assert.True(validation.IsValid);
        Assert.Null(validation.Result!.Report.Columns);
        Assert.Equal(ReportColumns.Default, validation.Result.Report.Describe().Columns);
        Assert.True(validation.Result.Report.ShowAverageRow);
    }

    [Fact]
    public void A_patch_of_the_report_alone_is_not_empty()
    {
        Assert.False(new AppSettingsPatch(Report: new ReportSettingsPatch(UsePmdValues: true)).IsEmpty);
    }

    [Fact]
    public void A_rejected_patch_leaves_the_live_section_alone()
    {
        var current = new PersistedSettings { Report = { Columns = ["average"] } };
        var copy = SettingsValidator.Copy(current);

        copy.Report.Columns!.Add("p1");
        copy.Report.ShowAverageRow = true;

        Assert.Equal(["average"], current.Report.Columns);
        Assert.False(current.Report.ShowAverageRow);
    }

    [Fact]
    public void A_file_without_the_section_or_with_a_column_a_newer_version_added_still_loads()
    {
        var withoutSection = JsonSerializer.Deserialize<PersistedSettings>("""{ "theme": "dark" }""", Json)!;
        var fromNewer = JsonSerializer.Deserialize<PersistedSettings>(
            """{ "report": { "columns": ["average", "frameGenerationFactor", "p1"], "showAverageRow": true } }""",
            Json)!;

        Assert.Equal(ReportColumns.Default, withoutSection.Report.Describe().Columns);
        Assert.Equal(["average", "p1"], fromNewer.Report.Describe().Columns);
        Assert.True(fromNewer.Report.ShowAverageRow);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static SettingsValidation Validate(ReportSettingsPatch patch) =>
        SettingsValidator.Validate(new PersistedSettings(), new AppSettingsPatch(Report: patch));
}
