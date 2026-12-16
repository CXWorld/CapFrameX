using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform;

namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>
/// Where CapFrameX 1.x keeps its captures, read from its settings. Only a hint for the first
/// import: settings that are missing or broken are no hint, never an error.
/// </summary>
public sealed class CapFrameX1CaptureLocatorTests : IDisposable
{
    private const string Documents = @"C:\Users\Tester\Documents";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cfx-1x-" + Guid.NewGuid().ToString("N"));

    public CapFrameX1CaptureLocatorTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }

    [Fact]
    public void The_capture_root_and_the_observed_folder_are_found()
    {
        var locator = Locator("""
            {
              "CaptureRootDirectory": "MyDocuments\\CapFrameX\\Captures",
              "ObservedDirectory": "D:\\Benchmarks\\Cyberpunk"
            }
            """);

        Assert.Equal(
        [
            new LegacyCaptureFolder(@"C:\Users\Tester\Documents\CapFrameX\Captures", CapFrameX1CaptureLocator.RootOrigin),
            new LegacyCaptureFolder(@"D:\Benchmarks\Cyberpunk", CapFrameX1CaptureLocator.ObservedOrigin),
        ],
            locator.Locate());
    }

    [Fact]
    public void The_documents_token_is_matched_whatever_its_case()
    {
        var folder = Assert.Single(Locator("""{ "ObservedDirectory": "mydocuments\\CapFrameX\\Captures\\Doom" }""").Locate());

        Assert.Equal(@"C:\Users\Tester\Documents\CapFrameX\Captures\Doom", folder.Path);
    }

    [Theory]
    [InlineData("""{ "CaptureRootDirectory": "Captures" }""")]
    [InlineData("""{ "CaptureRootDirectory": "", "ObservedDirectory": null }""")]
    [InlineData("""{ "CaptureRootDirectory": 42 }""")]
    [InlineData("""{ "Other": "C:\\Captures" }""")]
    [InlineData("""[ "C:\\Captures" ]""")]
    [InlineData("""{ "CaptureRootDirectory": """)]
    public void Settings_that_name_no_folder_are_no_hint(string settings)
    {
        Assert.Empty(Locator(settings).Locate());
    }

    [Fact]
    public void A_machine_without_1_x_has_no_hint()
    {
        var locator = new CapFrameX1CaptureLocator(Path.Combine(_folder, "missing", "AppSettings.json"), Documents);

        Assert.Empty(locator.Locate());
    }

    private CapFrameX1CaptureLocator Locator(string settings)
    {
        var path = Path.Combine(_folder, "AppSettings.json");
        File.WriteAllText(path, settings);

        return new CapFrameX1CaptureLocator(path, Documents);
    }
}
