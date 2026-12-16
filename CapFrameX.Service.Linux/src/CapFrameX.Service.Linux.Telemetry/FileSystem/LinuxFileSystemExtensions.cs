using System.Globalization;

namespace CapFrameX.Service.Linux.Telemetry.FileSystem;

/// <summary>What the readers ask of a file system beyond its four primitives.</summary>
public static class LinuxFileSystemExtensions
{
    /// <summary>How many links one path may lead through, as the kernel's own limit.</summary>
    private const int MaximumLinks = 40;

    /// <summary>
    /// A file's content without the line break the kernel ends its attributes with, or <c>null</c>
    /// when it could not be read.
    /// </summary>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="path">The file.</param>
    public static string? ReadTrimmed(this ILinuxFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return fileSystem.ReadText(path) is { IsOk: true } read ? read.Text.Trim() : null;
    }

    /// <summary>A file's content as a whole number, or <c>null</c> when it is none or could not be read.</summary>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="path">The file.</param>
    public static long? ReadInteger(this ILinuxFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return fileSystem.ReadText(path) is { IsOk: true } read
            && long.TryParse(read.Text.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
    }

    /// <summary>
    /// The path with every symbolic link on it followed, as <c>realpath</c> gives it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is how a device is told from its number. <c>/sys/class/hwmon/hwmon3</c> is a link to
    /// <c>../../devices/pci0000:00/0000:00:18.3/hwmon/hwmon3</c>, and the <c>device</c> link inside
    /// leads back to <c>../../../0000:00:18.3</c>: the number changes from boot to boot, the path
    /// it resolves to does not.
    /// </para>
    /// <para>
    /// Resolved one component at a time, because a relative link is relative to the real
    /// directory it sits in. Joining it to the path it was reached by - which is what
    /// <see cref="FileSystemInfo.ResolveLinkTarget(bool)"/> does - turns the example above into
    /// <c>/sys/0000:00:18.3</c>. A component that does not exist is kept as it is, so the result
    /// says nothing about existence.
    /// </para>
    /// </remarks>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="path">An absolute path.</param>
    public static string Canonicalize(this ILinuxFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(path);

        var pending = new Stack<string>();
        var resolved = new List<string>();
        var followed = 0;

        Push(pending, path);

        while (pending.TryPop(out var component))
        {
            if (component.Length == 0 || component == ".")
            {
                continue;
            }

            if (component == "..")
            {
                if (resolved.Count > 0)
                {
                    resolved.RemoveAt(resolved.Count - 1);
                }

                continue;
            }

            var candidate = Join(resolved, component);
            var target = followed < MaximumLinks ? fileSystem.ReadLink(candidate) : null;

            if (string.IsNullOrEmpty(target))
            {
                resolved.Add(component);

                continue;
            }

            followed++;

            if (target.StartsWith('/'))
            {
                resolved.Clear();
            }

            Push(pending, target);
        }

        return Join(resolved, null);
    }

    private static void Push(Stack<string> pending, string path)
    {
        var components = path.Split('/');

        for (var index = components.Length - 1; index >= 0; index--)
        {
            pending.Push(components[index]);
        }
    }

    private static string Join(List<string> resolved, string? last)
    {
        var joined = "/" + string.Join('/', resolved);

        if (last is null)
        {
            return joined;
        }

        return resolved.Count == 0 ? "/" + last : joined + "/" + last;
    }
}
