using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Files;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>These set with whose rights the whole process touches files, so they run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class UserRightsCollection
{
    public const string Name = "With the user's rights";
}

/// <summary>
/// The service and its user one step further down than they are: a test has no administrator rights to give up.
/// </summary>
/// <remarks>
/// The test itself is the service, with the rights of an ordinary program. Its user is somebody of low integrity, to whom Windows gives only what
/// is marked for him: <see cref="Home"/>. <see cref="Admins"/> is an ordinary folder, which is as closed to him as Windows' own is to
/// an ordinary program. All of it lies in a folder of its own below the temporary one.
/// The real folder of Windows is closed by its name too, as it is in the service: everybody may make a folder in its "Temp", so there a
/// service that kept its rights would leave one on the PC the tests run on.
/// </remarks>
internal sealed class LessUser : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("CfxUserRights_");
    private readonly List<string> _links = [];

    public LessUser(string? ownFolder = null)
    {
        Home = _root.CreateSubdirectory("Home").FullName;
        Admins = _root.CreateSubdirectory("Admins").FullName;
        Others = _root.CreateSubdirectory("Others").FullName;
        Run("icacls.exe", $"\"{Home}\" /setintegritylevel (OI)(CI)Low");

        Access = new WindowsUserFileAccess(
            UserToken.Create(UserToken.Low),
            ownFolder is null ? null : Path.Combine(_root.FullName, ownFolder),
            [Home],
            [
                (Admins, "belongs to Windows"),
                (Environment.GetFolderPath(Environment.SpecialFolder.Windows), "belongs to Windows"),
                (Others, "belongs to another user"),
            ]);
        UserFiles.UseAccess(Access);
    }

    /// <summary>What the user may write to.</summary>
    public string Home { get; }

    /// <summary>What only the service may write to.</summary>
    public string Admins { get; }

    /// <summary>Another user's.</summary>
    public string Others { get; }

    public WindowsUserFileAccess Access { get; }

    /// <summary>A folder in <see cref="Home"/>.</summary>
    public string Folder(string name) => Directory.CreateDirectory(Path.Combine(Home, name)).FullName;

    /// <summary>Makes a junction, which needs no rights, and remembers it: it is removed as the link it is.</summary>
    public string Link(string link, string target)
    {
        Junction(link, target);
        _links.Add(link);

        return link;
    }

    /// <summary>Makes a junction. Whoever makes it removes it, as the link it is.</summary>
    public static void Junction(string link, string target)
    {
        Run("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"");
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }

    /// <summary>Makes a junction out of a folder that is there, without a new name anywhere.</summary>
    /// <returns>Windows' error; 0 where it is one now, to be removed as the link it is.</returns>
    public static int TurnIntoLink(string folder, string target)
    {
        const uint write = 0x40000000;
        const uint setReparsePoint = 0x000900A4;

        using var handle = CreateFile(folder, write, 7, 0, 3, 0x02200000, 0);
        Assert.False(handle.IsInvalid);

        var name = System.Text.Encoding.Unicode.GetBytes(@"\??\" + target);
        var shown = System.Text.Encoding.Unicode.GetBytes(target);
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);

        // REPARSE_DATA_BUFFER of a mount point: both names, each with a zero behind it.
        writer.Write(0xA0000003u);
        writer.Write((ushort)(8 + name.Length + 2 + shown.Length + 2));
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)name.Length);
        writer.Write((ushort)(name.Length + 2));
        writer.Write((ushort)shown.Length);
        writer.Write(name);
        writer.Write((ushort)0);
        writer.Write(shown);
        writer.Write((ushort)0);

        return DeviceIoControl(handle, setReparsePoint, data.ToArray(), (int)data.Length, 0, 0, out _, 0) ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary>Everything in a folder, with what is in it: two of the same mean that nothing happened there.</summary>
    public static string[] Contents(string folder) =>
    [
        .. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(entry => $"{entry} {File.GetLastWriteTimeUtc(entry):O} {(File.Exists(entry) ? Hash(entry) : "folder")}"),
    ];

    /// <summary>Lets the user write to a file, wherever it lies.</summary>
    public static void GiveToUser(string file) => Run("icacls.exe", $"\"{file}\" /setintegritylevel Low");

    /// <summary>Closes a file to the user altogether, as one is that only administrators may read.</summary>
    public static void HideFromUser(string file)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor("S:(ML;;NRNWNX;;;ME)", 1, out var descriptor, 0))
        {
            throw new Win32Exception();
        }

        try
        {
            GetSecurityDescriptorSacl(descriptor, out _, out var list, out _);
            Assert.Equal(0, SetNamedSecurityInfo(file, 1, 0x10, 0, 0, 0, list));
        }
        finally
        {
            Marshal.FreeHGlobal(descriptor);
        }
    }

    public void Dispose()
    {
        UserFiles.UseAccess(new OwnFileAccess());

        foreach (var link in _links.Where(link => new DirectoryInfo(link) is { Exists: true, LinkTarget: not null }))
        {
            // Without what is behind it.
            Directory.Delete(link, recursive: false);
        }

        Assert.DoesNotContain(
            Directory.EnumerateDirectories(_root.FullName, "*", SearchOption.AllDirectories), folder => new DirectoryInfo(folder).LinkTarget is not null);

        try
        {
            _root.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A temporary folder that outlives the run is not a test failure.
        }
    }

    private static string Hash(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Run(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var said = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program} {arguments}: {said}");
    }

    [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text, uint revision, out nint descriptor, nint size);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code, byte[] given, int givenLength, nint taken, int takenLength, out int length, nint overlapped);

    [DllImport("advapi32.dll")]
    private static extern bool GetSecurityDescriptorSacl(nint descriptor, out bool present, out nint list, out bool defaulted);

    [DllImport("advapi32.dll", EntryPoint = "SetNamedSecurityInfoW", CharSet = CharSet.Unicode)]
    private static extern int SetNamedSecurityInfo(string name, int type, uint what, nint owner, nint group, nint access, nint system);
}
