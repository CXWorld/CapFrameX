using System.Security.AccessControl;
using CapFrameX.Service.Windows.Platform.Lifecycle;

namespace CapFrameX.Service.Windows.Platform.Tests.Lifecycle;

/// <summary>
/// Who else could put a program in the place of the service, which its task starts as administrator without a question.
/// </summary>
public sealed class ProgramFolderTests
{
    private const string Admins = "O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)";

    // As Program Files gives it to what is installed there.
    private const string Installed = Admins + "(A;OICI;0x1200a9;;;BU)(A;OICIIO;GA;;;CO)(A;OICI;0x1200a9;;;AC)";

    // A user of this PC, whoever that is.
    private const string User = "S-1-5-21-1-2-3-1001";

    private static string? OnTheProgram(string sddl) => ProgramFolder.SomebodyElse(Security(sddl), ProgramFolder.OnTheProgram);

    private static string? OnTheWay(string sddl) => ProgramFolder.SomebodyElse(Security(sddl), ProgramFolder.OnTheWay);

    private static DirectorySecurity Security(string sddl)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(sddl);

        return security;
    }

    [Theory]
    [InlineData(Installed)]
    [InlineData("O:S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464G:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)")]
    [InlineData("O:SYG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;WD)")]
    public void Where_only_administrators_write_nobody_is_named(string sddl)
    {
        Assert.Null(OnTheProgram(sddl));
        Assert.Null(OnTheWay(sddl));
    }

    [Theory]
    [InlineData("(A;;0x2;;;AU)")] // write into a file, or a new file in the folder: a DLL of its own
    [InlineData("(A;;0x4;;;AU)")] // append, or a new folder
    [InlineData("(A;;0x40;;;AU)")] // delete what is in it
    [InlineData("(A;;SD;;;AU)")] // delete it
    [InlineData("(A;;WD;;;AU)")] // change the permissions
    [InlineData("(A;;WO;;;AU)")] // take it over
    [InlineData("(A;OICI;0x1301bf;;;AU)")] // "Modify", as on a second drive
    [InlineData("(A;OICI;GW;;;AU)")]
    [InlineData("(A;OICI;GA;;;WD)")]
    [InlineData("(A;OICIID;FA;;;" + User + ")")] // inherited, as everywhere in the user's profile
    [InlineData("(D;;0x2;;;AU)(A;;0x2;;;AU)")] // one that is denied it all the same is not worked out
    public void Everybody_who_can_change_it_is_named(string rule) => Assert.NotNull(OnTheProgram(Installed + rule));

    [Theory]
    [InlineData("O:" + User + "G:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)")]
    [InlineData("O:AUG:SYD:PAI(A;OICI;FA;;;BA)")]
    public void An_owner_can_give_himself_every_right(string sddl)
    {
        Assert.NotNull(OnTheProgram(sddl));
        Assert.NotNull(OnTheWay(sddl));
    }

    [Fact]
    public void An_open_folder_without_any_rules_is_open()
    {
        Assert.NotNull(OnTheProgram("O:BAG:SYD:NO_ACCESS_CONTROL"));
    }

    [Theory]
    [InlineData("(A;;0x6;;;AU)", false)] // new files and folders beside it, as in the root of C:
    [InlineData("(A;OICIIO;0x1301bf;;;AU)", false)] // for what is made in it later
    [InlineData("(A;;0x40;;;AU)", true)]
    [InlineData("(A;;SD;;;AU)", true)]
    [InlineData("(A;OICI;0x1301bf;;;AU)", true)]
    public void On_the_way_it_counts_who_could_put_another_folder_there(string rule, bool named) =>
        Assert.Equal(named, OnTheWay(Installed + rule) is not null);

    [Theory]
    [InlineData(null, false)]
    [InlineData("portable/run/service.token", false)] // a file of the user's, which the service itself makes there
    [InlineData("above", true)]
    [InlineData("portable", true)]
    [InlineData("portable/run", true)]
    [InlineData("portable/Captures/2026", true)]
    public void Folders_count_where_a_link_would_be_followed(string? open, bool named)
    {
        var root = Directory.CreateTempSubdirectory("CfxProgramFolder_");

        try
        {
            var above = root.CreateSubdirectory("above");
            var portable = above.CreateSubdirectory("portable");
            portable.CreateSubdirectory("run");
            portable.CreateSubdirectory("Captures/2026");
            File.WriteAllText(Path.Combine(portable.FullName, "run", "service.token"), string.Empty);
            var target = open is null ? string.Empty : open == "above" ? above.FullName : Path.GetFullPath(Path.Combine(above.FullName, open));

            var found = ProgramFolder.WhoElseCanPutALink(
                portable.FullName + '\\',
                entry => Security(entry.FullName.TrimEnd('\\') == target ? Installed + "(A;OICI;0x1301bf;;;AU)" : Installed));

            Assert.Equal(named, found is not null);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_folder_of_the_users_is_one_where_he_can_put_a_link()
    {
        var root = Directory.CreateTempSubdirectory("CfxProgramFolder_");

        try
        {
            Assert.NotNull(ProgramFolder.WhoElseCanPutALink(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("root", null)] // the root of a second drive: "Modify" for everybody, and nobody can rename it
    [InlineData("above", "can replace folders in")]
    [InlineData("program", "can change")]
    [InlineData("program/CapFrameX.Service.Windows.exe", "can change")]
    [InlineData("program/deep/down", "can change")]
    [InlineData("program/deep/down/one.dll", "can change")]
    [InlineData("beside/other.dll", null)] // another program's
    public void The_whole_way_and_every_file_count(string? open, string? finding)
    {
        var root = Directory.CreateTempSubdirectory("CfxProgramFolder_");

        try
        {
            var above = root.CreateSubdirectory("above");

            foreach (var file in new[] { "program/CapFrameX.Service.Windows.exe", "program/deep/down/one.dll", "beside/other.dll" })
            {
                var path = Path.Combine(above.FullName, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, string.Empty);
            }

            var target = open switch
            {
                null => string.Empty,
                "root" => Path.GetPathRoot(root.FullName)!,
                "above" => above.FullName,
                _ => Path.GetFullPath(Path.Combine(above.FullName, open)),
            };

            var found = ProgramFolder.WhoElseCanChange(
                Path.Combine(above.FullName, "program"),
                entry => Security(entry.FullName == target ? Installed + "(A;OICI;0x1301bf;;;AU)" : Installed));

            if (finding is null)
            {
                Assert.Null(found);
            }
            else
            {
                Assert.EndsWith($"{finding} '{target}'", found);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_link_in_the_installation_leads_out_of_it()
    {
        var root = Directory.CreateTempSubdirectory("CfxProgramFolder_");

        try
        {
            var program = root.CreateSubdirectory("program");
            var link = Path.Combine(program.FullName, "hook");
            Junction(link, root.CreateSubdirectory("elsewhere").FullName);

            Assert.Contains("is a link", ProgramFolder.WhoElseCanChange(program.FullName, _ => Security(Installed)));
            Directory.Delete(link);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_folder_of_Windows_passes_as_it_is_on_this_PC()
    {
        // The real permissions from the drive down to the files, read only.
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows NT");
        var real = ProgramFolder.Locate(folder);

        Assert.Equal(folder, real, ignoreCase: true);
        Assert.Null(ProgramFolder.WhoElseCanChange(real!));
    }

    [Fact]
    public void A_folder_of_the_user_does_not()
    {
        var folder = Directory.CreateTempSubdirectory("CfxProgramFolder_");

        try
        {
            Assert.NotNull(ProgramFolder.WhoElseCanChange(ProgramFolder.Locate(folder.FullName)!));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_folder_that_is_not_there_or_not_on_this_PC_has_no_place()
    {
        Assert.Null(ProgramFolder.Locate(@"C:\There\Is\No\Such\Folder"));
        Assert.NotNull(ProgramFolder.WhoElseCanChange(@"C:\There\Is\No\Such\Folder"));
    }

    /// <summary>A link between two folders, which needs no rights.</summary>
    private static void Junction(string link, string folder)
    {
        using var command = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c mklink /j \"{link}\" \"{folder}\"") { CreateNoWindow = true })!;

        command.WaitForExit();
        Assert.Equal(0, command.ExitCode);
    }

    [Fact]
    public void A_link_leads_to_the_folder_that_counts()
    {
        var root = Directory.CreateTempSubdirectory("CfxProgramFolder_");

        try
        {
            var real = root.CreateSubdirectory("Real");
            var link = Path.Combine(root.FullName, "Link");

            // The folder looks like another one and is not.
            Junction(link, real.FullName);

            Assert.Equal(ProgramFolder.Locate(real.FullName), ProgramFolder.Locate(link));
            Directory.Delete(link);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
