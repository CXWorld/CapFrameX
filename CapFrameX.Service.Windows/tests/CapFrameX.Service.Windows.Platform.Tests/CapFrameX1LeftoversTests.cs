using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Tests.Files;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>
/// What is tidied up after 1.x, and above all what is not. In a profile of the test's own; nothing here looks into that of whoever runs it.
/// </summary>
[Collection(UserRightsCollection.Name)]
public sealed class CapFrameX1LeftoversTests : IDisposable
{
    private readonly LessUser _user = new();

    private string Home => Path.Combine(_user.Home, "CapFrameX");

    private string Updates => Path.Combine(Home, "Updates");

    public void Dispose() => _user.Dispose();

    [Fact]
    public void The_updates_and_the_index_of_1x_go_and_nothing_else()
    {
        string[] stay =
        [
            Write(@"Configuration\AppSettings.json"),
            Write(@"Configuration\ServiceSettings.json"),
            Write(@"Configuration\OverlayEntryConfiguration_0.json"),
            Write(@"Configuration\SensorEntryConfiguration.json"),
            Write(@"Configuration\RecordInfoIndex.json.bak"),
            Write(@"Configuration\OverlayDesigns\profiles.json"),
            Write(@"Configuration\OverlayDesigns\Mine.exe"),
            Write(@"Logs\CapFrameX.log"),
            Write("RecordInfoIndex.json"),
        ];
        string[] go =
        [
            Write(@"Configuration\RecordInfoIndex.json"),
            Write(@"Updates\CapFrameXBootstrapper.exe"),
            Write(@"Updates\CapFrameX.msi"),
            Write(@"Updates\CapFrameXBootstrapper.exe.part"),
            Write(@"Updates\pending-update.json"),
        ];

        Assert.Equal(go.Length, Leftovers().TidyUp());

        Assert.Equal(stay.Order(), Directory.GetFiles(Home, "*", SearchOption.AllDirectories).Order());
        Assert.False(Directory.Exists(Updates));
        Assert.Equal(0, Leftovers().TidyUp());
    }

    [Fact]
    public void What_somebody_else_put_among_the_updates_stays_and_the_folder_with_it()
    {
        Write(@"Updates\CapFrameXBootstrapper.exe");
        var own = new[] { Write(@"Updates\notes.txt"), Write(@"Updates\kept\CapFrameXBootstrapper.exe") };

        Assert.Equal(1, Leftovers().TidyUp());

        Assert.Equal(own.Order(), Directory.GetFiles(Updates, "*", SearchOption.AllDirectories).Order());
    }

    [Fact]
    public void An_empty_folder_of_updates_goes_too()
    {
        Directory.CreateDirectory(Updates);

        Leftovers().TidyUp();

        Assert.False(Directory.Exists(Updates));
        Assert.True(Directory.Exists(Home));
    }

    [Fact]
    public void Nothing_goes_while_a_1x_is_installed()
    {
        Write(@"Updates\CapFrameXBootstrapper.exe");
        Write(@"Configuration\RecordInfoIndex.json");
        var before = LessUser.Contents(Home);

        Assert.Equal(0, Leftovers(isInstalled: true).TidyUp());

        Assert.Equal(before, LessUser.Contents(Home));
    }

    [Theory]
    [InlineData(InstallationKind.Unmanaged)]
    [InlineData(InstallationKind.Portable)]
    [InlineData(InstallationKind.User)]
    public void A_2_0_that_took_nobodys_place_tidies_up_nothing(InstallationKind kind)
    {
        Write(@"Updates\CapFrameXBootstrapper.exe");
        Write(@"Configuration\RecordInfoIndex.json");
        var before = LessUser.Contents(Home);

        Assert.Equal(0, Leftovers(kind).TidyUp());

        Assert.Equal(before, LessUser.Contents(Home));
    }

    [Fact]
    public void Windows_is_asked_only_where_there_is_something()
    {
        var asked = 0;
        var leftovers = new CapFrameX1Leftovers(new Installed(InstallationKind.System), NullLogger<CapFrameX1Leftovers>.Instance, _user.Home, () => ++asked < 0);

        Assert.Equal(0, leftovers.TidyUp());
        Assert.Equal(0, asked);

        Write(@"Configuration\RecordInfoIndex.json");
        Assert.Equal(1, leftovers.TidyUp());
        Assert.Equal(1, asked);
    }

    [Fact]
    public void A_folder_of_updates_that_is_a_link_is_left_alone()
    {
        // Into a folder of the user's own, whose files he may delete, so that his rights alone would not keep them.
        var games = _user.Folder("Games");
        File.WriteAllText(Path.Combine(games, "game.exe"), "a game");
        Directory.CreateDirectory(Home);
        _user.Link(Updates, games);

        Assert.Equal(0, Leftovers().TidyUp());

        Assert.True(File.Exists(Path.Combine(games, "game.exe")));
        Assert.True(Directory.Exists(Updates));
    }

    [Fact]
    public void A_whole_folder_that_the_user_has_moved_elsewhere_is_tidied_up_there()
    {
        // His own link, and all of 1.x's files are behind it.
        var moved = _user.Folder("Moved");
        _user.Link(Home, moved);
        Write(@"Updates\CapFrameXBootstrapper.exe");

        Assert.Equal(1, Leftovers().TidyUp());

        Assert.Empty(Directory.GetFileSystemEntries(moved));
    }

    [Fact]
    public void Behind_a_link_to_an_administrators_folder_nothing_goes()
    {
        Directory.CreateDirectory(Path.Combine(_user.Admins, "Updates"));
        Directory.CreateDirectory(Path.Combine(_user.Admins, "Configuration"));
        File.WriteAllText(Path.Combine(_user.Admins, "Updates", "setup.exe"), "of an administrator");
        File.WriteAllText(Path.Combine(_user.Admins, CapFrameX1Leftovers.RecordIndex), "of an administrator");
        var before = LessUser.Contents(_user.Admins);
        _user.Link(Home, _user.Admins);

        Assert.Equal(0, Leftovers().TidyUp());

        Assert.Equal(before, LessUser.Contents(_user.Admins));
    }

    [Fact]
    public void A_file_that_is_open_waits_for_the_next_start()
    {
        // The setup of 2.0 itself, where 1.9 has fetched and started it.
        var setup = Write(@"Updates\CapFrameXBootstrapper.exe");
        Write(@"Configuration\RecordInfoIndex.json");

        using (new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(1, Leftovers().TidyUp());
        }

        Assert.Equal(1, Leftovers().TidyUp());
        Assert.False(Directory.Exists(Updates));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(false, "2.0.0")]
    [InlineData(false, "2.1.7", "3.0.0")]
    [InlineData(true, "1.9.303")]
    [InlineData(true, "2.0.0", "1.8.6")]
    [InlineData(true, null)]
    [InlineData(true, "unknown")]
    public void A_package_counts_as_1x_unless_its_version_says_otherwise(bool expected, params string?[]? versions) =>
        Assert.Equal(expected, InstalledPackages.HasCapFrameX1(versions ?? [null]));

    [Fact]
    public void Where_the_packages_cannot_be_listed_there_may_be_one() => Assert.True(InstalledPackages.HasCapFrameX1(null));

    [Fact]
    public void What_Windows_Installer_says_is_what_the_list_of_programs_says()
    {
        // Read only, and different from PC to PC: on one without CapFrameX both have to say so.
        var listed = new List<string?>();

        using (var programs = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")!)
        {
            foreach (var name in programs.GetSubKeyNames())
            {
                using var program = programs.OpenSubKey(name);

                if (program?.GetValue("WindowsInstaller") is 1 && program.GetValue("DisplayName") is string title && title.StartsWith("CapFrameX Capture and Analysis Tool", StringComparison.Ordinal))
                {
                    listed.Add(program.GetValue("DisplayVersion") as string);
                }
            }
        }

        Assert.Equal(listed.Order(), InstalledPackages.Versions()!.Order());
    }

    private CapFrameX1Leftovers Leftovers(InstallationKind kind = InstallationKind.System, bool isInstalled = false) =>
        new(new Installed(kind), NullLogger<CapFrameX1Leftovers>.Instance, _user.Home, () => isInstalled);

    private string Write(string name)
    {
        var path = Path.Combine(Home, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name);

        return path;
    }

    private sealed record Installed(InstallationKind Kind) : IInstallation
    {
        public string? Packaging => "msi";

        public string ProgramDirectory => AppContext.BaseDirectory;

        public string ResourceDirectory => AppContext.BaseDirectory;
    }
}
