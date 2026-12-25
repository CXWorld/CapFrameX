using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using CapFrameX.Setup.Actions;
using Microsoft.Win32;

namespace CapFrameX.Setup.Actions.Tests;

/// <summary>Into which folder the setup goes. The permissions are made up: a test cannot give a folder to the administrators.</summary>
public sealed class FoldersTests : IDisposable
{
    private const string Admins = "O:BAD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)";

    // As the root of a second drive hands them on: "Authenticated Users" may change everything.
    private const string SecondDrive = "O:BAD:AI(A;OICIID;FA;;;BA)(A;OICIID;FA;;;SY)(A;OICIID;0x1301bf;;;AU)(A;OICIID;0x1200a9;;;BU)";

    private readonly string _own = Path.Combine(Path.GetTempPath(), "cfx-setup-" + Guid.NewGuid().ToString("N"));
    private readonly string _root = Path.GetPathRoot(Path.GetTempPath())!;

    public FoldersTests() => Directory.CreateDirectory(_own);

    public void Dispose() => Directory.Delete(_own, recursive: true);

    [Fact]
    public void The_programs_folder_of_this_pc_will_do()
    {
        // The one real case, with the permissions Windows gave it.
        Assert.Null(Folders.WhyNot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CapFrameX")));
    }

    [Fact]
    public void A_folder_directly_on_the_drive_will_do()
    {
        Assert.Null(Folders.WhyNot(_root + "CapFrameX", _ => throw new InvalidOperationException("Nobody asks about the root.")));
    }

    [Fact]
    public void The_folder_of_the_updates_goes_only_where_it_is_ours()
    {
        var updates = Path.Combine(_own, "CapFrameX Updates");
        var log = new List<string>();
        Folders.RemoveUpdates(_own, log.Add);
        Assert.Empty(log);

        // This one belongs to the user who runs the test, as one that any of his programs has made would.
        Directory.CreateDirectory(updates);
        File.WriteAllText(Path.Combine(updates, "something"), "of somebody");
        Folders.RemoveUpdates(_own, log.Add);

        Assert.Contains("stays", Assert.Single(log));
        Assert.True(File.Exists(Path.Combine(updates, "something")));
    }

    [Theory]
    [InlineData("", null, "--register-task")]
    [InlineData("on", "", "--register-task --autostart=on")]
    [InlineData("off", "0", "--register-task --autostart=off")]
    [InlineData("on", "1", "--register-task --autostart=on --open-window")]
    [InlineData("", "1", "--register-task --open-window")]
    [InlineData("", "1 --remove-task", "--register-task")]
    public void The_service_opens_the_window_only_after_an_update_it_ran_itself(string autostart, string? start, string arguments) =>
        Assert.Equal(arguments, Autostart.RegisterArguments(autostart, start));

    [Fact]
    public void One_below_folders_of_the_administrators_will_do() =>
        Assert.Null(Folders.WhyNot(Path.Combine(_own, "Tools", "CapFrameX"), _ => Of(Admins)));

    [Fact]
    public void One_that_somebody_else_could_replace_will_not()
    {
        var reason = Folders.WhyNot(Path.Combine(_own, "CapFrameX"), folder => Of(folder.FullName == _own ? SecondDrive : Admins));

        Assert.Contains(_own, reason);
        Assert.Contains("replace", reason);
        Assert.Contains(_root + "CapFrameX", reason);
    }

    [Fact]
    public void One_below_a_folder_of_the_user_will_not()
    {
        // With the real permissions: the temporary folder is his.
        Assert.NotNull(Folders.WhyNot(Path.Combine(_own, "CapFrameX")));
    }

    [Theory]
    [InlineData(@"\\server\share\CapFrameX")]
    [InlineData(@"\\?\C:\CapFrameX")]
    [InlineData("")]
    [InlineData("C:\\Cap|FrameX")]
    public void What_is_no_folder_of_a_drive_of_this_pc_will_not(string folder) => Assert.NotNull(Folders.WhyNot(folder, _ => Of(Admins)));

    [Fact]
    public void The_root_of_a_drive_will_not() => Assert.Contains("root", Folders.WhyNot(_root, _ => Of(Admins)));

    [Theory]
    [InlineData(@"C:\Program Files\CapFrameX", @"C:\Program Files\CapFrameX\", true)]
    [InlineData(@"C:\Program Files\CapFrameX\service\a.exe", @"c:\program files\capframex", true)]
    [InlineData(@"C:\Program Files\CapFrameX 1.9\a.exe", @"C:\Program Files\CapFrameX", false)]
    [InlineData(@"C:\Program Files", @"C:\Program Files\CapFrameX", false)]
    public void A_path_lies_in_a_folder_and_not_in_one_whose_name_goes_on(string path, string folder, bool within) =>
        Assert.Equal(within, Folders.IsWithin(path, folder));

    [Fact]
    public void Where_earlier_versions_were_is_what_their_setup_wrote_down()
    {
        using var hives = new Hives();
        hives.Set("one", @"SOFTWARE\CapFrameX", "InstallDir", @"C:\Program Files\CapFrameX\");
        hives.Set("two", @"SOFTWARE\CapFrameX", "InstallDir", @"D:\Games\CapFrameX\");
        hives.Set("three", @"SOFTWARE\CapFrameX", "InstallDir", @"C:\");
        hives.Set("four", @"SOFTWARE\CapFrameX", "InstallDir", "CapFrameX");

        // A root, or no path at all, would have the setup end every program of the PC.
        Assert.Equal(
            [@"C:\Program Files\CapFrameX\", @"D:\Games\CapFrameX\"],
            Folders.OfEarlierVersions(hives.Of("one"), hives.Of("two"), hives.Of("three"), hives.Of("four"), hives.Of("five")));
    }

    [Fact]
    public void A_folder_of_its_own_gets_the_permissions_the_service_asks_for()
    {
        // As the test is no administrator, Windows refuses the owner; what is asked for is what is looked at.
        var folder = Path.Combine(_own, "Mine");
        var refused = Record.Exception(() => Folders.Own(folder));

        if (refused is null)
        {
            var rules = Directory.GetAccessControl(folder).GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();

            Assert.DoesNotContain(rules, rule => rule.IsInherited);
            Assert.Equal(3, rules.Count);
        }
        else
        {
            Assert.IsType<IOException>(refused);
            Assert.False(Directory.Exists(folder));
        }
    }

    private static DirectorySecurity Of(string sddl)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(sddl);

        return security;
    }
}
