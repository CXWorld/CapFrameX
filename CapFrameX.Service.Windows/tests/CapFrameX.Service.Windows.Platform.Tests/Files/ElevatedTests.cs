using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Windows.Platform.Files;
using ProgramFolder = CapFrameX.Service.Windows.Platform.Lifecycle.ProgramFolder;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>A test that needs administrator rights: <c>tools/Test-UserRights.ps1</c> runs them, with one prompt.</summary>
public sealed class ElevatedFactAttribute : FactAttribute
{
    public ElevatedFactAttribute()
    {
        if (!new WindowsPrivilegeInfo().IsElevated)
        {
            Skip = "Needs administrator rights: tools/Test-UserRights.ps1.";
        }
    }
}

/// <summary>
/// The same with real rights: the test is an administrator, as the service is, and gives that up. The other tests play it one step
/// further down (<see cref="LessUser"/>).
/// </summary>
/// <remarks>
/// Everything lies in a folder of its own below the temporary one. The administrators' part of it is closed by its permissions and lies there too, so
/// nothing of Windows is touched even where a test fails.
/// </remarks>
[Collection(UserRightsCollection.Name)]
public sealed class ElevatedTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("CfxUserRights_");
    private readonly List<string> _links = [];
    private readonly string _home;
    private readonly string _admins;

    public ElevatedTests()
    {
        _home = _root.CreateSubdirectory("Home").FullName;
        _admins = Path.Combine(_root.FullName, "Admins");
        UserFiles.UseAccess(WindowsUserFileAccess.Create(new WindowsAppPaths(portableRoot: _home)));

        var closed = new DirectorySecurity();
        closed.SetSecurityDescriptorSddlForm("O:BAG:BAD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)");

        // Without the rights there is no such folder to make, and these tests are skipped.
        if (new WindowsPrivilegeInfo().IsElevated)
        {
            new DirectoryInfo(_admins).Create(closed);
            File.WriteAllText(Path.Combine(_admins, "there.txt"), "of an administrator");
            File.WriteAllText(Path.Combine(_admins, "other.txt"), "of an administrator as well");
        }
    }

    public void Dispose()
    {
        UserFiles.UseAccess(new OwnFileAccess());

        foreach (var link in _links.Where(link => new DirectoryInfo(link) is { Exists: true, LinkTarget: not null }))
        {
            Directory.Delete(link, recursive: false);
        }

        _root.Delete(recursive: true);
    }

    private string Link(string name)
    {
        var link = Path.Combine(_home, name);
        LessUser.Junction(link, _admins);
        _links.Add(link);

        return link;
    }

    [ElevatedFact]
    public void The_token_is_what_the_users_other_programs_have()
    {
        using var self = WindowsIdentity.GetCurrent();
        using var token = UserToken.Create();
        using var user = new WindowsIdentity(token.DangerousGetHandle());

        Assert.True(new WindowsPrincipal(self).IsInRole(WindowsBuiltInRole.Administrator));
        Assert.False(new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator));
        Assert.Equal(self.User, user.User);
        Assert.Equal(self.User, user.Owner);
        Assert.Equal("S-1-16-8192", Integrity(token.DangerousGetHandle()));

        // All that is left is to go through folders, which everybody may.
        Assert.Equal(["SeChangeNotifyPrivilege"], Privileges(token.DangerousGetHandle()));
    }

    [ElevatedFact]
    public void Nothing_happens_behind_a_link_where_only_administrators_may()
    {
        var link = Link("Configuration");
        var before = LessUser.Contents(_admins);
        var there = Path.Combine(link, "there.txt");

        foreach (var work in new Action[]
        {
            () => UserFiles.WriteText(Path.Combine(link, "new.txt"), "x"),
            () => UserFiles.WriteText(there, "x"),
            () => UserFiles.Delete(there),
            () => UserFiles.Move(Path.Combine(link, "other.txt"), there),
            () => UserFiles.CreateFolder(Path.Combine(link, "deep")),
            () => UserFiles.RequireWritableFolder(link),
            () => HeldFolder.Hold(link).Dispose(),
            () => new WindowsSecretFileWriter().Write(there, "x"),
        })
        {
            Assert.ThrowsAny<UnauthorizedAccessException>(work);
        }

        Assert.Equal(before, LessUser.Contents(_admins));

        // The administrator could have, and is one again.
        File.WriteAllText(there, "changed");
        Assert.NotEqual(before, LessUser.Contents(_admins));
    }

    [ElevatedFact]
    public void What_it_makes_is_the_users_as_if_he_had_made_it()
    {
        var paths = new WindowsAppPaths(portableRoot: _home);
        using var self = WindowsIdentity.GetCurrent();

        new SessionTokenStore(paths, new WindowsSecretFileWriter()).Publish(SessionToken.Generate());
        ServiceEndpointFile.Publish(paths, 17337);
        UserFiles.CreateFolder(paths.ConfigurationDirectory);
        UserFiles.WriteText(Path.Combine(paths.ConfigurationDirectory, "ServiceSettings.json"), "{}");

        foreach (var made in Directory.GetFileSystemEntries(_home, "*", SearchOption.AllDirectories))
        {
            FileSystemSecurity security = Directory.Exists(made) ? new DirectoryInfo(made).GetAccessControl() : new FileInfo(made).GetAccessControl();

            Assert.Equal(self.User, security.GetOwner(typeof(SecurityIdentifier)));
        }
    }

    [ElevatedFact]
    public async Task A_capture_of_the_users_is_recycled_and_no_other_file()
    {
        var captures = Directory.CreateDirectory(Path.Combine(_home, "Captures")).FullName;
        UserFiles.WriteText(Path.Combine(captures, "cfx-recycle-test.json"), "{}");
        var before = LessUser.Contents(_admins);

        foreach (var name in new[] { Path.Combine(_admins, "there.txt"), Path.Combine(Link("more"), "there.txt") })
        {
            Assert.Equal(TrashOutcome.Failed, (await new WindowsFileTrash().MoveAsync(name)).Outcome);
        }

        Assert.Equal(before, LessUser.Contents(_admins));

        var result = await new WindowsFileTrash().MoveAsync(Path.Combine(captures, "cfx-recycle-test.json"));
        Assert.Equal((TrashOutcome.MovedToTrash, null), (result.Outcome, result.Error));
        Assert.Empty(Directory.GetFileSystemEntries(captures));
    }

    [ElevatedFact]
    public void A_folder_only_administrators_can_change_is_one_without_links()
    {
        // Below a folder of the user's it can be replaced as a whole, which is the finding here.
        Assert.Contains("can replace folders in", WhoElseCanPutALink(_admins));
        Assert.Null(WhoElseCanPutALink(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "etc")));
    }

    private static string? WhoElseCanPutALink(string folder) => ProgramFolder.WhoElseCanPutALink(folder);

    private static string Integrity(nint token)
    {
        var buffer = Ask(token, 25);

        return new SecurityIdentifier(Marshal.ReadIntPtr(Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0))).Value;
    }

    private static string[] Privileges(nint token)
    {
        var buffer = Ask(token, 3);

        return
        [
            .. Enumerable.Range(0, BitConverter.ToInt32(buffer, 0)).Select(index =>
            {
                var luid = BitConverter.ToInt64(buffer, 4 + (index * 12));
                var name = new System.Text.StringBuilder(100);
                var length = name.Capacity;
                Assert.True(LookupPrivilegeName(null, ref luid, name, ref length));

                return name.ToString();
            }),
        ];
    }

    private static byte[] Ask(nint token, int what)
    {
        GetTokenInformation(token, what, null, 0, out var length);

        // Pinned, since there are pointers into it.
        var buffer = GC.AllocateArray<byte>(length, pinned: true);
        Assert.True(GetTokenInformation(token, what, buffer, length, out _));

        return buffer;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(nint token, int what, byte[]? value, int size, out int length);

    [DllImport("advapi32.dll", EntryPoint = "LookupPrivilegeNameW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeName(string? system, ref long luid, System.Text.StringBuilder name, ref int length);
}
