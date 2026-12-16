using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Platform;

/// <summary>
/// Which of the folders an earlier version used a first import offers. Where those folders are is
/// the platform's knowledge; what is decided here is the same everywhere.
/// </summary>
public sealed class ImportSourcesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-src-" + Guid.NewGuid().ToString("N"));

    public ImportSourcesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }

    [Fact]
    public void A_folder_is_offered_with_the_captures_it_and_its_subfolders_hold()
    {
        var folder = Folder("Captures", "a.json", Path.Combine("Sub", "b.json"), "notes.txt");

        var source = Assert.Single(ImportSources.Suggest([new LegacyCaptureFolder(folder, "captures")]));

        Assert.Equal(new ImportSource(folder, "captures", 2), source);
    }

    [Fact]
    public void A_folder_without_captures_or_that_is_gone_is_not_offered()
    {
        var empty = Folder("Empty");

        Assert.Empty(ImportSources.Suggest(
        [
            new LegacyCaptureFolder(empty, "empty"),
            new LegacyCaptureFolder(Path.Combine(_root, "Gone"), "gone"),
            new LegacyCaptureFolder("Captures", "relative"),
            new LegacyCaptureFolder(string.Empty, "nothing"),
        ]));
    }

    [Fact]
    public void The_folder_the_service_watches_is_never_offered()
    {
        var watched = Folder("Watched", "a.json");
        var other = Folder("Other", "b.json");

        var sources = ImportSources.Suggest(
            [new LegacyCaptureFolder(watched, "watched"), new LegacyCaptureFolder(other, "other")],
            exclude: watched + Path.DirectorySeparatorChar);

        Assert.Equal("other", Assert.Single(sources).Origin);
    }

    [Fact]
    public void Whether_two_spellings_are_one_folder_is_the_platforms_decision()
    {
        // Named once in lower case; whether that is the watched folder depends on the comparer the
        // host hands in, never on the machine the service - or this test - runs on.
        var watched = Folder("Watched", "a.json");
        var respelled = Path.Combine(_root, "watched");
        LegacyCaptureFolder[] folders = [new(watched, "captures")];

        Assert.Empty(ImportSources.Suggest(folders, exclude: respelled, StringComparer.OrdinalIgnoreCase));
        Assert.Single(ImportSources.Suggest(folders, exclude: respelled, StringComparer.Ordinal));
        Assert.Single(ImportSources.Suggest(folders, exclude: respelled));
    }

    [Fact]
    public void A_folder_named_twice_is_offered_once_under_its_first_name()
    {
        var folder = Folder("Captures", "a.json");

        var sources = ImportSources.Suggest(
        [
            new LegacyCaptureFolder(folder, "captures"),
            new LegacyCaptureFolder(folder + Path.DirectorySeparatorChar, "observed folder"),
        ]);

        Assert.Equal("captures", Assert.Single(sources).Origin);
    }

    private string Folder(string name, params string[] files)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);

        foreach (var file in files)
        {
            var path = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{}");
        }

        return folder;
    }
}
