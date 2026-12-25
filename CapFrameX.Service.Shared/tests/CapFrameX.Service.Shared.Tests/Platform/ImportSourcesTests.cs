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

        Assert.Equal((folder, "captures", 2, 4L), (source.Path, source.Origin, source.CaptureCount, source.Bytes));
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
    public void Only_what_is_still_to_be_imported_counts()
    {
        var folder = Folder("Captures", "a.json", "b.json", "c.json");
        var done = Folder("Done", "d.json");

        var sources = ImportSources.Suggest(
            [new LegacyCaptureFolder(folder, "captures"), new LegacyCaptureFolder(done, "done")],
            file => Path.GetFileName(file.Path) is "a.json" or "d.json");

        Assert.Equal(2, Assert.Single(sources).CaptureCount);
    }

    [Fact]
    public void A_file_counts_in_the_first_folder_that_has_it()
    {
        // 1.x often shows a folder inside the one it writes to.
        var root = Folder("Captures", "a.json", Path.Combine("Doom", "b.json"));

        var sources = ImportSources.Suggest([new LegacyCaptureFolder(Path.Combine(root, "Doom"), "observed"), new LegacyCaptureFolder(root, "captures")]);

        Assert.Equal([("observed", 1), ("captures", 1)], sources.Select(source => (source.Origin, source.CaptureCount)));
    }

    [Fact]
    public void Whether_two_spellings_are_one_file_is_the_platforms_decision()
    {
        // The second spelling is only another one where the file system says so: on Windows it finds the same files again, and the
        // comparer the host hands in is what keeps them from being counted twice.
        var folder = Folder("Captures", "a.json");
        LegacyCaptureFolder[] folders = [new(folder, "captures"), new(Path.Combine(_root, "CAPTURES"), "observed folder")];

        Assert.Single(ImportSources.Suggest(folders, pathComparer: StringComparer.OrdinalIgnoreCase));
        Assert.Equal(OperatingSystem.IsWindows() ? 2 : 1, ImportSources.Suggest(folders, pathComparer: StringComparer.Ordinal).Count);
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
