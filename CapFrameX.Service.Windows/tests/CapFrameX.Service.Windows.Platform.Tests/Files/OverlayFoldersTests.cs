using CapFrameX.Service.Windows.Platform.Files;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>
/// The folders 1.9's overlay code writes into with administrator rights. What it is told about them goes through the environment, which the
/// tests put back.
/// </summary>
[Collection(UserRightsCollection.Name)]
public sealed class OverlayFoldersTests : IDisposable
{
    private static readonly string[] Variables = ["TMP", "TEMP", "APPDATA"];

    private readonly LessUser _user = new();
    private readonly Dictionary<string, string?> _before = Variables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
    private readonly List<string> _said = [];
    private readonly string _local;
    private readonly string _roaming;
    private readonly string _temporary;

    public OverlayFoldersTests()
    {
        _local = _user.Folder("Local");
        _roaming = _user.Folder("Roaming");
        _temporary = _user.Folder("Temp");
        _user.Folder(@"Roaming\CapFrameX\Configuration");
        Environment.SetEnvironmentVariable("TMP", _temporary);
        Environment.SetEnvironmentVariable("TEMP", _temporary);
        Environment.SetEnvironmentVariable("APPDATA", _roaming);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _before)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        _user.Dispose();
    }

    private WindowsAppPaths Paths => new(folder => folder == Environment.SpecialFolder.ApplicationData ? _roaming : _local);

    private OverlayFolders Hold() => OverlayFolders.Hold(Paths, _local, _said.Add);

    private static string? Now(string variable) => Environment.GetEnvironmentVariable(variable);

    [Fact]
    public void As_a_rule_everything_stays_where_it_is_and_nobody_can_replace_it()
    {
        using (var folders = Hold())
        {
            Assert.Empty(_said);
            Assert.Null(folders.HookProblem);
            Assert.Equal(Paths.ConfigurationDirectory, folders.Configuration, ignoreCase: true);
            Assert.Equal((_temporary, _temporary, _roaming), (Now("TMP"), Now("TEMP"), Now("APPDATA")));

            foreach (var held in new[]
            {
                Path.Combine(_roaming, "CapFrameX", "Configuration", "OverlayHook"), Path.Combine(_roaming, "CapFrameX", "Configuration"),
                Path.Combine(_roaming, "CapFrameX"), Path.Combine(_local, "CapFrameX", "hook", "x64"), Path.Combine(_local, "CapFrameX", "hook", "x86"),
                Path.Combine(_local, "CapFrameX", "hook"), Path.Combine(_local, "CapFrameX"), Path.Combine(_temporary, "cfx-osd-logs"), _temporary,
            })
            {
                Assert.True(Directory.Exists(held));
                Assert.ThrowsAny<IOException>(() => Directory.Move(held, held + " aside"));
            }
        }

        Assert.Empty(Directory.GetFiles(_user.Home, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Behind_a_link_of_the_users_that_code_is_told_the_real_place()
    {
        var temporary = _user.Folder("RAM disk");
        var settings = _user.Folder("Synchronised");
        _user.Folder(@"Synchronised\CapFrameX\Configuration");
        Environment.SetEnvironmentVariable("TMP", _user.Link(Path.Combine(_user.Home, "tmp"), temporary));
        Environment.SetEnvironmentVariable("APPDATA", _user.Link(Path.Combine(_user.Home, "appdata"), settings));

        using var folders = Hold();

        Assert.Empty(_said);
        Assert.Equal((temporary, temporary, settings), (Now("TMP"), Now("TEMP"), Now("APPDATA")));
    }

    [Fact]
    public void A_log_folder_that_is_a_link_gets_no_log()
    {
        _user.Link(Path.Combine(_temporary, "cfx-osd-logs"), _user.Folder("elsewhere"));

        using var folders = Hold();

        // Of Windows, and closed to everybody but administrators.
        var closed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemTemp");
        Assert.Equal((closed, closed), (Now("TMP"), Now("TEMP")));
        Assert.Contains("is a link to", Assert.Single(_said));
    }

    [Theory]
    [InlineData("CapFrameX", false)]
    [InlineData("CapFrameX", true)]
    [InlineData(@"CapFrameX\hook", false)]
    [InlineData(@"CapFrameX\hook", true)]
    [InlineData(@"CapFrameX\hook\x64", false)]
    [InlineData(@"CapFrameX\hook\x64", true)]
    [InlineData(@"CapFrameX\hook\x86", true)]
    public void No_hook_goes_into_a_game_out_of_a_folder_that_is_a_link(string link, bool sameName)
    {
        // Also to one that is called the same.
        var elsewhere = _user.Folder(sameName ? Path.Combine("elsewhere", link) : "elsewhere");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_local, link))!);
        _user.Link(Path.Combine(_local, link), elsewhere);

        using var folders = Hold();

        Assert.Contains("brings nothing into games", folders.HookProblem);
        Assert.Contains(folders.HookProblem, _said);
    }

    [Fact]
    public void What_the_user_may_not_write_to_is_gone_without()
    {
        Directory.Delete(Path.Combine(_roaming, "CapFrameX"), recursive: true);
        _user.Link(Path.Combine(_roaming, "CapFrameX"), _user.Admins);
        Directory.CreateDirectory(Path.Combine(_user.Admins, "Configuration"));
        _user.Link(Path.Combine(_local, "CapFrameX"), _user.Admins);
        var before = LessUser.Contents(_user.Admins);

        using var folders = Hold();

        Assert.Null(folders.Configuration);
        Assert.NotNull(folders.HookProblem);
        Assert.Null(Now("APPDATA"));
        Assert.Equal(before, LessUser.Contents(_user.Admins));
    }

    [Fact]
    public void A_portable_copy_leaves_no_settings_in_the_profile()
    {
        Directory.Delete(Path.Combine(_roaming, "CapFrameX"), recursive: true);

        using var folders = OverlayFolders.Hold(new WindowsAppPaths(portableRoot: _user.Folder("Portable")), _local, _said.Add);

        Assert.False(Directory.Exists(Path.Combine(_roaming, "CapFrameX")));
        Assert.Null(Now("APPDATA"));
        Assert.NotNull(folders.Configuration);
    }
}
