namespace CapFrameX.Service.Input.Tests;

/// <summary>
/// The Windows sound player reads the announcements the service ships. Nothing is played here: a
/// test that speaks through the speakers of whoever runs it is not a test anybody wants.
/// </summary>
public sealed class WindowsSoundPlayerTests
{
    private static string SoundsFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "source", "CapFrameX.PresentMonInterface", "Sounds")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);

        return Path.Combine(directory!.FullName, "source", "CapFrameX.PresentMonInterface", "Sounds");
    }

    [Theory]
    [InlineData("Voice", "CaptureStarted")]
    [InlineData("Voice", "CaptureStopped")]
    [InlineData("Voice", "NoProcess")]
    [InlineData("Voice", "MoreThanOneProcess")]
    [InlineData("Simple", "CaptureStarted")]
    [InlineData("Simple", "CaptureStopped")]
    public void Every_announcement_decodes(string mode, string sound)
    {
        using var player = new WindowsSoundPlayer();

        var duration = player.Duration(Path.Combine(SoundsFolder(), mode, sound + ".mp3"));

        Assert.NotNull(duration);
        Assert.InRange(duration!.Value.TotalSeconds, 0.05, 5);
    }

    [Fact]
    public void A_missing_file_is_logged_rather_than_thrown()
    {
        using var player = new WindowsSoundPlayer();

        player.Play(Path.Combine(SoundsFolder(), "Voice", "Missing.mp3"), 0.5);

        Assert.Null(player.Duration(Path.Combine(SoundsFolder(), "Voice", "Missing.mp3")));
    }
}
