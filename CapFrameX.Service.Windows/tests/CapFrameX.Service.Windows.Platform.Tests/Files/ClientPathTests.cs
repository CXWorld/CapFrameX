using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Files;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>Paths a client sends: which are none, what the others mean, and where no data folder may be (rules 2 and 3).</summary>
[Collection(UserRightsCollection.Name)]
public sealed class ClientPathTests : IDisposable
{
    private readonly LessUser _user = new();

    public void Dispose() => _user.Dispose();

    [Theory]
    [InlineData("Captures")]
    [InlineData(@"..\Captures")]
    [InlineData(@"\Captures")] // on whichever drive the service is
    [InlineData("C:Captures")] // in whichever folder it is there
    [InlineData("C:")]
    [InlineData("file:///C:/Captures")]
    [InlineData(@"%APPDATA%\Captures")]
    [InlineData(@"\\?\C:\Captures")]
    [InlineData(@"\\.\C:\Captures")]
    [InlineData(@"\??\C:\Captures")]
    [InlineData("//?/C:/Captures")]
    [InlineData("//./pipe/x")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\\?\GLOBALROOT\Device\PawnIO")]
    [InlineData(@"\\localhost\pipe\x")]
    [InlineData(@"\\localhost\PIPE\x")]
    [InlineData(@"\\localhost\mailslot\x")]
    [InlineData(@"\\localhost\\pipe\x")]
    [InlineData(@"\\;LanmanRedirector\localhost\pipe\x")]
    [InlineData(@"\\localhost")]
    [InlineData(@"\\localhost\")]
    [InlineData(@"\\\localhost\pipe\x")]
    [InlineData(@"\\\pipe\x")]
    [InlineData(@"\\\\.\pipe\x")]
    [InlineData(@"C:\Captures\nul")]
    [InlineData(@"C:\Captures\NUL.json")]
    [InlineData(@"C:\con\Captures")]
    [InlineData(@"C:\Captures\COM1")]
    [InlineData(@"C:\Captures\lpt¹.txt")]
    [InlineData(@"C:\Captures\aux .json")]
    [InlineData(@"C:\Captures\conin$")]
    [InlineData(@"C:\Captures:stream")]
    [InlineData(@"C:\Captures\one.json:stream")]
    [InlineData(@"C:\Captures\one.json::$DATA")]
    [InlineData(@"C:\Captures::$INDEX_ALLOCATION")]
    [InlineData(@"C:\Captures \one")]
    [InlineData(@"C:\Capt?res")]
    [InlineData(@"C:\*")]
    [InlineData("C:\\Capt\0ures")]
    [InlineData("C:\\Capt\nures")]
    [InlineData(@"C:\a|b")]
    public void What_names_no_folder_or_file_alone_is_refused(string text)
    {
        var refused = Assert.Throws<RefusedPathException>(() => _user.Access.Read(text));

        Assert.DoesNotContain('\0', refused.Message);
        Assert.DoesNotContain('\n', refused.Message);
    }

    [Theory]
    [InlineData(@"C:\Captures", @"C:\Captures")]
    [InlineData("C:/Captures/2026", @"C:\Captures\2026")]
    [InlineData(@"C:\Users\me\..\..\Windows", @"C:\Windows")]
    [InlineData(@"C:\Captures\.\one\..", @"C:\Captures\")]
    [InlineData(@"C:\..\..\Captures", @"C:\Captures")]
    [InlineData(@"C:\Captures. .", @"C:\Captures")] // as Windows would call the folder it makes
    [InlineData(@"\\nas\captures\2026", @"\\nas\captures\2026")]
    [InlineData(@"\\nas\captures\2026\..\..\..\pipe\x", @"\\nas\captures\pipe\x")] // not out of the share
    [InlineData(@"D:\Console\Common\null", @"D:\Console\Common\null")]
    public void What_is_left_is_one_way_to_write_it(string text, string means) =>
        Assert.Equal(Path.TrimEndingDirectorySeparator(means), Path.TrimEndingDirectorySeparator(_user.Access.Read(text)));

    [Fact]
    public void A_data_folder_is_neither_among_Windows_and_programs_nor_another_users()
    {
        var access = WindowsUserFileAccess.Create(new WindowsAppPaths());
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var users = Path.GetDirectoryName(profile)!;

        foreach (var closed in new[]
        {
            windows,
            Path.Combine(windows, "Temp", "CapFrameX"), // where everybody may write
            windows.ToUpperInvariant() + @"\System32\spool\drivers\color",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CapFrameX", "Captures"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(users, "somebody else", "Documents"),
            Path.Combine(users, "Public2"),
            users,
            access.Read(Path.Combine(profile, "..", "somebody else", "Documents")),
        })
        {
            Assert.NotNull(access.WhyNoDataFolder(closed));
        }

        foreach (var open in new[]
        {
            Path.Combine(profile, "Documents", "CapFrameX", "Captures"),
            profile + @"\OneDrive\Captures",
            Path.Combine(users, "Public", "Captures"), // everybody's
            @"D:\Captures",
            @"C:\Captures",
            windows + "2",
            @"\\nas\captures",
        })
        {
            Assert.Null(access.WhyNoDataFolder(open));
        }
    }

    [Fact]
    public void Where_a_link_leads_counts_and_not_what_it_is_called()
    {
        Directory.CreateDirectory(Path.Combine(_user.Admins, "Temp"));
        var link = _user.Link(Path.Combine(_user.Home, "Captures"), Path.Combine(_user.Admins, "Temp"));
        var other = _user.Link(Path.Combine(_user.Home, "Other"), _user.Others);

        Assert.Contains("belongs to Windows", _user.Access.WhyNoDataFolder(link));
        Assert.Contains("belongs to Windows", _user.Access.WhyNoDataFolder(Path.Combine(link, "not", "there", "yet")));
        Assert.Contains("belongs to another user", _user.Access.WhyNoDataFolder(other));
        Assert.Null(_user.Access.WhyNoDataFolder(_user.Link(Path.Combine(_user.Home, "Own"), _user.Folder("Another drive"))));
    }
}
