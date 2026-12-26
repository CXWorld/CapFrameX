using System.Diagnostics;
using System.Security.Cryptography;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Lifecycle;
using CapFrameX.Service.Windows.Platform.Tests.Files;
using CapFrameX.Service.Windows.Platform.Updates;

namespace CapFrameX.Service.Windows.Platform.Tests.Updates;

/// <summary>Which setup runs, and with whose rights.</summary>
public sealed class WindowsUpdateInstallerTests : IDisposable
{
    /// <summary>A program with the signature of CapFrameX' publisher, and its version.</summary>
    private static readonly string Genuine = Path.Combine(FindRepository(), "benchlab-service", "BL_Service.exe");

    private static readonly Version Its = new(2, 4, 0, 0);

    /// <summary>The setup is told where CapFrameX is, since it would move it to Program Files otherwise.</summary>
    private const string Expected = "/passive /norestart CFXSTART=1 InstallFolder=\"D:\\Games and tools\\CapFrameX\"";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cfx-updates-" + Guid.NewGuid().ToString("N"));
    private readonly Shell _shell = new();
    private readonly List<ProcessStartInfo> _started = [];
    private string? _whoElse;
    private string _ends = "0";

    public WindowsUpdateInstallerTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_genuine_setup_is_taken_and_run_by_the_service()
    {
        var installer = Create();
        var sha256 = await WriteAsync(installer, Its, File.ReadAllBytes(Genuine));

        Assert.Null(installer.Check(Its, sha256));
        Assert.Null(installer.Check(Its, sha256.ToUpperInvariant()));

        Assert.Contains("still runs", await installer.InstallAsync(Its, sha256, older: false));

        var start = Assert.Single(_started);
        Assert.Equal(Path.Combine(_folder, "CapFrameXSetup-2.4.0.0.exe"), start.FileName);
        Assert.Equal(Expected, start.Arguments);
        Assert.False(start.UseShellExecute);

        // What it unpacks lies where the package does, not in the user's folder for temporary files.
        Assert.Equal([Path.Combine(_folder, "temp"), Path.Combine(_folder, "temp"), _folder], [start.Environment["TEMP"], start.Environment["TMP"], start.WorkingDirectory]);
        Assert.True(Directory.Exists(Path.Combine(_folder, "temp")));
        Assert.Empty(_shell.Started);
    }

    [Fact]
    public async Task An_older_one_is_started_with_the_rights_of_the_user_so_that_Windows_asks()
    {
        var installer = Create();
        var sha256 = await WriteAsync(installer, Its, File.ReadAllBytes(Genuine));

        _ = installer.InstallAsync(Its, sha256, older: true);

        Assert.Equal([(Path.Combine(_folder, "CapFrameXSetup-2.4.0.0.exe"), Expected)], _shell.Started);
        Assert.Empty(_started);

        _shell.Refuses = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(Its, sha256, older: true));
        Assert.Empty(_started);
    }

    [Fact]
    public async Task Nothing_else_is_run_whatever_the_server_says_about_it()
    {
        var installer = Create();
        var genuine = File.ReadAllBytes(Genuine);

        // Another version than announced: an old one, say, under a new name.
        var sha256 = await WriteAsync(installer, new Version(2, 9, 0, 0), genuine);
        await RefusedAsync(new Version(2, 9, 0, 0), sha256, "What was downloaded is not version 2.9.0.0.");

        // Changed after it was signed, with a checksum that is right.
        var changed = (byte[])genuine.Clone();
        changed[changed.Length / 2] ^= 1;
        sha256 = await WriteAsync(installer, Its, changed);
        await RefusedAsync(Its, sha256, "The update is not signed by the publisher of CapFrameX.");

        // Without a signature.
        sha256 = await WriteAsync(installer, Its, File.ReadAllBytes(typeof(WindowsUpdateInstallerTests).Assembly.Location));
        await RefusedAsync(Its, sha256, "The update is not signed by the publisher of CapFrameX.");

        // Signed by somebody else: Microsoft, as the program that runs the tests is.
        var dotnet = Environment.ProcessPath!;
        var others = FileVersionInfo.GetVersionInfo(dotnet);
        var version = new Version(others.FileMajorPart, others.FileMinorPart, others.FileBuildPart, others.FilePrivatePart);
        sha256 = await WriteAsync(installer, version, File.ReadAllBytes(dotnet));
        await RefusedAsync(version, sha256, "The update is not signed by the publisher of CapFrameX. The package is signed by 'CN=");

        // Not what was announced.
        await WriteAsync(installer, Its, genuine);
        await RefusedAsync(Its, new string('0', 64), "What was downloaded is not what the update server announced.");
        await RefusedAsync(new Version(2, 4, 0, 1), new string('0', 64), null);

        Assert.Empty(_started);
        Assert.Empty(_shell.Started);

        async Task RefusedAsync(Version announced, string checksum, string? reason)
        {
            var said = installer.Check(announced, checksum);
            Assert.StartsWith(reason ?? "It has not been downloaded.", said);
            await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(announced, checksum, older: false));
            await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(announced, checksum, older: true));
        }
    }

    [Fact]
    public async Task A_folder_somebody_else_can_change_is_not_used_and_not_touched()
    {
        var installer = Create();
        var sha256 = await WriteAsync(installer, Its, File.ReadAllBytes(Genuine));
        _whoElse = "PC\\somebody can change it";

        Assert.Contains("somebody can change it", installer.Check(Its, sha256));
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(Its, sha256, older: false));
        Assert.Contains("somebody can change it", Assert.Throws<IOException>(() => installer.Create(new Version(2, 9, 0, 0))).Message);
        installer.Clear();

        Assert.Single(Directory.GetFiles(_folder));
        Assert.Empty(_started);
    }

    [Fact]
    public async Task There_is_one_package_at_most_and_none_when_it_has_done_its_work()
    {
        var installer = Create();
        await WriteAsync(installer, new Version(2, 1, 0, 0), [1]);
        await WriteAsync(installer, new Version(2, 2, 0, 0), [2]);
        Directory.CreateDirectory(Path.Combine(_folder, "temp", "below"));
        Assert.Equal([Path.Combine(_folder, "CapFrameXSetup-2.2.0.0.exe")], Directory.GetFiles(_folder));

        installer.Clear(new Version(2, 1, 0, 0));
        Assert.Equal([Path.Combine(_folder, "CapFrameXSetup-2.2.0.0.exe")], Directory.GetFileSystemEntries(_folder));

        installer.Clear(new Version(2, 2, 0, 0));
        Assert.Empty(Directory.GetFileSystemEntries(_folder));

        Directory.Delete(_folder);
        installer.Clear();
        Directory.CreateDirectory(_folder);
    }

    [Theory]
    [InlineData("1602", "The setup was cancelled. Nothing was changed.")]
    [InlineData("1618", "Another setup is running. Nothing was changed; try again when it has ended.")]
    [InlineData("1603", "The setup ended with error 1603. Nothing was changed.")]
    public async Task What_a_setup_says_at_its_end_is_told(string code, string told)
    {
        _ends = code;
        var installer = Create();
        var sha256 = await WriteAsync(installer, Its, File.ReadAllBytes(Genuine));

        Assert.Equal(told, await installer.InstallAsync(Its, sha256, older: false));
    }

    [Fact]
    public void Only_what_the_setup_installed_is_updated_by_one()
    {
        Assert.True(new WindowsUpdateInstaller(Installed()).Availability.IsAvailable);

        foreach (var other in new[]
        {
            Installation.Describe(AppContext.BaseDirectory),
            Installation.Describe(AppContext.BaseDirectory, isPortable: true),
            Installation.Describe(AppContext.BaseDirectory, manifest: new InstallationManifest(InstallationKind.User, "msi")),
            Installation.Describe(AppContext.BaseDirectory, manifest: new InstallationManifest(InstallationKind.System, "scoop")),
        })
        {
            var availability = new WindowsUpdateInstaller(other).Availability;
            Assert.False(availability.IsAvailable);
            Assert.False(string.IsNullOrEmpty(availability.Reason));
        }
    }

    [ElevatedFact]
    public void The_folder_is_made_for_administrators_and_a_foreign_one_is_refused()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CapFrameX Updates Test " + Guid.NewGuid().ToString("N"));
        var installer = new WindowsUpdateInstaller(Installed(), folder, _shell, ProgramFolder.WhoElseCanChange, WindowsUpdateInstaller.NotGenuine, _ => null);

        try
        {
            installer.Create(Its).Dispose();
            Assert.Null(ProgramFolder.WhoElseCanChange(folder));
            Assert.Single(Directory.GetFiles(folder));

            // As any program of the user can make one before.
            Directory.Delete(folder, recursive: true);
            Directory.CreateDirectory(folder);
            Assert.Throws<IOException>(() => installer.Create(Its));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static IInstallation Installed() =>
        Installation.Describe("D:\\Games and tools\\CapFrameX\\service\\", manifest: new InstallationManifest(InstallationKind.System, "msi"));

    private WindowsUpdateInstaller Create() => new(
        Installed(),
        _folder,
        _shell,
        _ => _whoElse,
        WindowsUpdateInstaller.NotGenuine,
        start =>
        {
            _started.Add(start);

            return Process.Start(new ProcessStartInfo("cmd.exe", $"/c exit {_ends}") { CreateNoWindow = true, UseShellExecute = false });
        });

    private static async Task<string> WriteAsync(WindowsUpdateInstaller installer, Version version, byte[] content)
    {
        await using var package = installer.Create(version);
        await package.WriteAsync(content);

        return Convert.ToHexStringLower(SHA256.HashData(content));
    }

    private static string FindRepository()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (Directory.Exists(Path.Combine(folder.FullName, "benchlab-service")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The repository was not found.");
    }

    private sealed class Shell : IDesktopShell
    {
        public List<(string Program, string Arguments)> Started { get; } = [];

        public bool Refuses { get; set; }

        public void Start(string program, string arguments = "")
        {
            if (Refuses)
            {
                throw new InvalidOperationException("No Explorer.");
            }

            Started.Add((program, arguments));
        }
    }
}
