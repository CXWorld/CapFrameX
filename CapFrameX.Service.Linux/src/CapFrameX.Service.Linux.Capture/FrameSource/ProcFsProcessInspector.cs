using System.Globalization;

namespace CapFrameX.Service.Linux.Capture.FrameSource;

/// <summary>Asks the kernel about a process through <c>/proc</c>.</summary>
/// <remarks>
/// <list type="bullet">
/// <item>A process runs while <c>/proc/&lt;pid&gt;/stat</c> exists and does not report it as a
/// zombie: an exited game its launcher has not reaped yet keeps its directory. Only that is
/// conclusive; a file that cannot be read says nothing, and the process counts as running.</item>
/// <item>The executable is the target of <c>/proc/&lt;pid&gt;/exe</c>, as the daemon reads it. For a
/// game under Wine or Proton that is Wine's preloader, not the game's <c>.exe</c>.</item>
/// <item>The process ids are the ones of the service's PID namespace. A layer inside a sandbox with
/// its own namespace (Flatpak) reports ids this class cannot look up.</item>
/// </list>
/// </remarks>
public sealed class ProcFsProcessInspector : IProcessInspector
{
    /// <summary>Where Linux mounts the process file system.</summary>
    public const string DefaultRoot = "/proc";

    // What the kernel appends to the link of an executable that was replaced or removed while it
    // runs, as a game update does.
    private const string DeletedSuffix = " (deleted)";

    private readonly string _root;

    /// <summary>Creates the inspector.</summary>
    /// <param name="root">The process file system; another folder only in tests.</param>
    public ProcFsProcessInspector(string root = DefaultRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        _root = root;
    }

    /// <inheritdoc />
    public bool IsAlive(int processId)
    {
        if (processId <= 0)
        {
            return false;
        }

        string stat;

        try
        {
            stat = File.ReadAllText(PathOf(processId, "stat"));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }

        return !IsDefunct(stat);
    }

    /// <inheritdoc />
    public string? ExecutablePath(int processId)
    {
        if (processId <= 0)
        {
            return null;
        }

        try
        {
            return WithoutDeletedMark(new FileInfo(PathOf(processId, "exe")).LinkTarget);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a <c>stat</c> line reports a process that exited: state <c>Z</c> (zombie) or
    /// <c>X</c> (dead).
    /// </summary>
    /// <remarks>
    /// The line reads <c>pid (comm) state ...</c>. The name may itself contain blanks and
    /// parentheses, so the state is the field after the last closing one.
    /// </remarks>
    /// <param name="stat">Content of <c>/proc/&lt;pid&gt;/stat</c>.</param>
    public static bool IsDefunct(string stat)
    {
        ArgumentNullException.ThrowIfNull(stat);

        var close = stat.LastIndexOf(')');

        return close >= 0 && close + 2 < stat.Length && stat[close + 2] is 'Z' or 'X' or 'x';
    }

    /// <summary>The path of an executable without the mark the kernel puts behind a deleted one.</summary>
    /// <param name="linkTarget">Target of <c>/proc/&lt;pid&gt;/exe</c>.</param>
    public static string? WithoutDeletedMark(string? linkTarget)
    {
        if (string.IsNullOrEmpty(linkTarget))
        {
            return null;
        }

        return linkTarget.EndsWith(DeletedSuffix, StringComparison.Ordinal)
            ? linkTarget[..^DeletedSuffix.Length]
            : linkTarget;
    }

    private string PathOf(int processId, string entry) =>
        Path.Combine(_root, processId.ToString(CultureInfo.InvariantCulture), entry);
}
