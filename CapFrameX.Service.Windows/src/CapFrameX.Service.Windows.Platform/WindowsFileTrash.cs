using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Files;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// The Windows recycle bin.
/// </summary>
/// <remarks>
/// Through <c>SHFileOperation</c> rather than a delete, because that is what puts the file where
/// the user can restore it from Explorer. The shell API is the only one that does this; there is no
/// managed equivalent outside the Visual Basic compatibility assembly, which would pull a whole
/// framework in for one call.
/// <para>
/// The shell goes by names and does its work with the rights of the service, an administrator's. So what it is given has been made sure of
/// first: the folder is held where it really is (<see cref="HeldFolder"/>), and the user himself may delete the file. Handing the shell
/// the user's rights instead is no good: it might load what the user's own part of the registry names, into this process.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsFileTrash : IFileTrash
{
    private const uint Delete = 0x0003;

    private const ushort AllowUndo = 0x0040;
    private const ushort NoConfirmation = 0x0010;
    private const ushort NoErrorUi = 0x0400;
    private const ushort Silent = 0x0004;
    private const ushort NoConfirmMakeDir = 0x0200;

    private readonly Func<string, (int Code, bool Aborted)> _shell;

    /// <summary>The recycle bin of this PC.</summary>
    public WindowsFileTrash()
        : this(AskShell)
    {
    }

    /// <summary>The same with a shell of a test's own, which hears what it would be given.</summary>
    internal WindowsFileTrash(Func<string, (int Code, bool Aborted)> shell) => _shell = shell;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public Task<TrashResult> MoveAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        if (!UserFiles.Exists(path))
        {
            return Task.FromResult(new TrashResult(TrashOutcome.NotFound));
        }

        try
        {
            using var held = HeldFolder.Hold(Path.GetDirectoryName(Path.GetFullPath(path))!);

            return Task.FromResult(Recycle(Path.Combine(held.Folder, Path.GetFileName(path)), path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(new TrashResult(TrashOutcome.Failed, $"'{path}' cannot be removed: {exception.Message}"));
        }
    }

    /// <summary>Recycles a file.</summary>
    /// <param name="file">Where it really is, in a folder that is held.</param>
    /// <param name="path">What it is called to the user.</param>
    private TrashResult Recycle(string file, string path)
    {
        using var mayBeDeleted = UserFiles.Access.Use(file, () => RealPath.OpenToDelete(file));

        if (mayBeDeleted.IsInvalid)
        {
            return new TrashResult(TrashOutcome.Failed, $"'{path}' cannot be removed: it is open elsewhere, or you may not delete it.");
        }

        var (code, aborted) = _shell(file);

        if (code != 0)
        {
            return new TrashResult(TrashOutcome.Failed, $"The shell refused to recycle '{path}' (0x{code:X}).");
        }

        if (aborted)
        {
            return new TrashResult(TrashOutcome.Failed, $"Recycling '{path}' was aborted.");
        }

        // A recycle bin that is switched off, or a file too large for it, makes the shell delete
        // outright - and it reports success for that. Saying it went to the trash would be a
        // promise the user cannot act on, but the file is gone either way.
        return new TrashResult(TrashOutcome.MovedToTrash);
    }

    private static (int Code, bool Aborted) AskShell(string file)
    {
        // The shell takes a list of paths terminated by a second null, not one string.
        var operation = new ShellFileOperation
        {
            Function = Delete,
            From = file + '\0' + '\0',
            Flags = AllowUndo | NoConfirmation | NoErrorUi | Silent | NoConfirmMakeDir,
        };

        return (SHFileOperationW(ref operation), operation.Aborted);
    }

    /// <remarks>
    /// Default alignment, not packed. The shell reads the fields at the offsets its own compiler
    /// chose, and a packed layout puts the path pointer somewhere it never looks - which fails as
    /// an access violation inside <c>shell32</c> rather than as an error code.
    /// </remarks>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileOperation
    {
        public nint Window;
        public uint Function;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string From;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? To;

        public ushort Flags;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Aborted;

        public nint NameMappings;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHFileOperationW(ref ShellFileOperation operation);
}
