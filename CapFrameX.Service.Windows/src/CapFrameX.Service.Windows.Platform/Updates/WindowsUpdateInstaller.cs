using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Lifecycle;
using CapFrameX.Updater;

namespace CapFrameX.Service.Windows.Platform.Updates;

/// <summary>
/// Replaces an installed CapFrameX by running another version's setup (<see cref="IUpdateInstaller"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Where it waits.</b> In a folder below <c>%ProgramData%</c> that only administrators can write to, so what was checked is what runs: 1.9 has its
/// packages in a folder of the user's, where any of his programs could put another one, or a note that asks for an old version. This folder is made
/// with its permissions, and one that somebody else made before is refused.
/// </para>
/// <para>
/// <b>What runs.</b> A setup with the checksum the update server announced, with the signature of CapFrameX' publisher (1.9's check,
/// <see cref="PackageSignature"/>), and with the announced version in its version resource, which the signature covers. All of it is looked at again
/// right before the start, by the handle that keeps the file as it is.
/// </para>
/// <para>
/// <b>With whose rights.</b> A newer version is run by the service, without a prompt, as 1.9 does: a program of the user that asks for it gets nothing
/// it could not have had. An older one is another matter, since it brings back what was wrong with it. The desktop's Explorer starts that one with
/// the user's rights, so Windows asks before anything is replaced, and no program can answer for the user.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsUpdateInstaller : IUpdateInstaller
{
    /// <summary>The folder's name below <c>%ProgramData%</c>. The setup takes it away with CapFrameX (<c>RemoveUpdates</c>).</summary>
    public const string FolderName = "CapFrameX Updates";

    /// <summary>
    /// How a setup is run: with its progress and without a question, and it opens CapFrameX at the end (<c>Bundle.wxs</c>). Which folder it is in is
    /// said as well (<see cref="ArgumentsFor"/>).
    /// </summary>
    public const string Arguments = "/passive /norestart CFXSTART=1";

    private static readonly TimeSpan UntilItIsThere = TimeSpan.FromMinutes(1);

    private readonly string _folder;
    private readonly IDesktopShell _shell;
    private readonly Func<string, string?> _whoElse;
    private readonly Func<FileStream, string?> _notGenuine;
    private readonly Func<ProcessStartInfo, Process?> _start;
    private readonly string _arguments;

    /// <summary>Creates it for an installation.</summary>
    /// <param name="installation">Who installed CapFrameX: only the setup's own installation is replaced by a setup.</param>
    public WindowsUpdateInstaller(IInstallation installation)
        : this(
            installation,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), FolderName),
            new DesktopExplorer(),
            folder => ProgramFolder.Locate(folder) is { } real && string.Equals(real, folder, StringComparison.OrdinalIgnoreCase)
                ? ProgramFolder.WhoElseCanChange(folder)
                : "it is a link to another place",
            NotGenuine,
            Process.Start)
    {
    }

    /// <summary>The same with a folder, a signature and a start of a test's own.</summary>
    internal WindowsUpdateInstaller(
        IInstallation installation, string folder, IDesktopShell shell, Func<string, string?> whoElse, Func<FileStream, string?> notGenuine,
        Func<ProcessStartInfo, Process?> start)
    {
        ArgumentNullException.ThrowIfNull(installation);

        Availability = installation is { Kind: InstallationKind.System, Packaging: "msi" }
            ? PlatformAvailability.Available
            : PlatformAvailability.Unavailable(NoUpdateInstaller.Reason(installation));
        (_folder, _shell, _whoElse, _notGenuine, _start) = (folder, shell, whoElse, notGenuine, start);
        _arguments = ArgumentsFor(installation.ProgramDirectory);
    }

    /// <inheritdoc />
    public PlatformAvailability Availability { get; }

    /// <inheritdoc />
    public Stream Create(Version version)
    {
        MakeFolder();
        Clear();

        return new FileStream(FileOf(version), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 17, useAsync: true);
    }

    /// <inheritdoc />
    public string? Check(Version version, string sha256)
    {
        if (!File.Exists(FileOf(version)))
        {
            return "It has not been downloaded.";
        }

        try
        {
            using var package = Open(version);

            return Check(package, version, sha256);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
    }

    /// <inheritdoc />
    public Task<string> InstallAsync(Version version, string sha256, bool older)
    {
        FileStream package;

        try
        {
            package = Open(version);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }

        // Open until it runs: nobody can write to it meanwhile, not even an administrator.
        using (package)
        {
            if (Check(package, version, sha256) is { } problem)
            {
                throw new InvalidOperationException(problem);
            }

            if (older)
            {
                _shell.Start(package.Name, _arguments);

                return UntilGoneAsync(Path.GetFileNameWithoutExtension(package.Name));
            }

            return RunAsync(package.Name);
        }
    }

    /// <inheritdoc />
    public void Clear(Version? only = null)
    {
        // Never in a folder that is not ours: with these rights a link in it would lead anywhere.
        if (!Directory.Exists(_folder) || _whoElse(_folder) is not null)
        {
            return;
        }

        if (Directory.Exists(Temporary))
        {
            Directory.Delete(Temporary, recursive: true);
        }

        foreach (var file in only is null ? Directory.GetFiles(_folder) : [FileOf(only)])
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// The arguments with the folder this CapFrameX is in, which is the one above the service. The setup does not remember it: without it, whoever chose
    /// a folder of his own would find CapFrameX in Program Files after an update.
    /// </summary>
    internal static string ArgumentsFor(string service) => $"{Arguments} InstallFolder=\"{Path.GetDirectoryName(service)}\"";

    /// <summary>Where a setup unpacks itself.</summary>
    private string Temporary => Path.Combine(_folder, "temp");

    private Task<string> RunAsync(string package)
    {
        // What the setup unpacks is run as an administrator too, so it does not go where the user's programs can write.
        Process? setup;

        try
        {
            Directory.CreateDirectory(Temporary);
            var start = new ProcessStartInfo(package, _arguments) { UseShellExecute = false, WorkingDirectory = _folder };
            start.Environment["TEMP"] = Temporary;
            start.Environment["TMP"] = Temporary;
            setup = _start(start);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The setup could not be started: {exception.Message}", exception);
        }

        return setup is null ? throw new InvalidOperationException("The setup could not be started.") : UntilEndedAsync(setup);
    }

    private static async Task<string> UntilEndedAsync(Process setup)
    {
        using (setup)
        {
            await setup.WaitForExitAsync();

            return setup.ExitCode switch
            {
                0 => "The setup is through, and this CapFrameX still runs. Please end it and start it anew.",
                1602 => "The setup was cancelled. Nothing was changed.",
                1618 => "Another setup is running. Nothing was changed; try again when it has ended.",
                var code => $"The setup ended with error {code}. Nothing was changed.",
            };
        }
    }

    /// <summary>One the Explorer started is no process of ours, so it is known by its name. Windows' question may stand there for a while.</summary>
    private static async Task<string> UntilGoneAsync(string name)
    {
        var watch = Stopwatch.StartNew();
        var seen = false;

        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            var running = Process.GetProcessesByName(name);

            foreach (var process in running)
            {
                process.Dispose();
            }

            if (running.Length == 0 && (seen || watch.Elapsed > UntilItIsThere))
            {
                return "The setup has ended. Nothing was changed.";
            }

            seen |= running.Length > 0;
        }
    }

    private FileStream Open(Version version) => new(FileOf(version), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 17);

    private string? Check(FileStream package, Version version, string sha256)
    {
        if (_whoElse(_folder) is { } finding)
        {
            return Foreign(finding);
        }

        if (!Convert.ToHexString(SHA256.HashData(package)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            return "What was downloaded is not what the update server announced.";
        }

        package.Position = 0;

        if (_notGenuine(package) is { } reason)
        {
            return reason;
        }

        var said = FileVersionInfo.GetVersionInfo(package.Name);

        return new Version(said.FileMajorPart, said.FileMinorPart, said.FileBuildPart, said.FilePrivatePart) == version
            ? null
            : $"What was downloaded is not version {version}.";
    }

    private void MakeFolder()
    {
        if (!Directory.Exists(_folder))
        {
            var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var permissions = new DirectorySecurity();
            permissions.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            permissions.SetOwner(administrators);
            Allow(permissions, administrators, FileSystemRights.FullControl);
            Allow(permissions, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);

            // Whoever runs an older version's setup does it with his own rights.
            Allow(permissions, new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute);

            // With them from the beginning: there is no moment in which somebody else could get in.
            new DirectoryInfo(_folder).Create(permissions);
        }

        if (_whoElse(_folder) is { } finding)
        {
            throw new IOException(Foreign(finding));
        }
    }

    private static void Allow(DirectorySecurity permissions, SecurityIdentifier account, FileSystemRights rights) =>
        permissions.AddAccessRule(new FileSystemAccessRule(
            account, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));

    private string Foreign(string finding) => $"'{_folder}' cannot be used for updates: {finding}. Please remove that folder and try again.";

    // The version is ours, so it is a name and nothing else.
    private string FileOf(Version version) => Path.Combine(_folder, $"CapFrameXSetup-{version.ToString(4)}.exe");

    internal static string? NotGenuine(FileStream package) =>
        PackageSignature.Verify(package) is { IsTrusted: false } signature
            ? $"The update is not signed by the publisher of CapFrameX. {signature.Reason}"
            : null;
}
