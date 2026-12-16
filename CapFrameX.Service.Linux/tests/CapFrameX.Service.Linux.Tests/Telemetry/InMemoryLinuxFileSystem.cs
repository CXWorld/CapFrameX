using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// A Linux file system in memory: files, directories and symbolic links as <c>/proc</c> and
/// <c>/sys</c> hold them, and a record of everything that was read.
/// </summary>
/// <remarks>
/// It is what stands in for the kernel in these tests, which run on Windows too. A tree on disk
/// could not: <c>intel-rapl:0</c> and <c>0000:03:00.0</c> are not file names there. Links are kept
/// as the text the kernel writes into them, relative, and paths are resolved by the product's own
/// <see cref="LinuxFileSystemExtensions.Canonicalize"/>, so every read through
/// <c>/sys/class/...</c> exercises it.
/// </remarks>
internal sealed class InMemoryLinuxFileSystem : ILinuxFileSystem
{
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileReadStatus> _failures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _links = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _directories = new(StringComparer.Ordinal) { ["/"] = [] };

    /// <summary>Every file read, by the path it really has, in the order of the reads.</summary>
    public List<string> Reads { get; } = [];

    /// <summary>Every directory listed.</summary>
    public List<string> Listings { get; } = [];

    /// <summary>Creates a file or replaces its content; the directories above it come into being.</summary>
    public void Write(string path, string content)
    {
        var real = this.Canonicalize(path);

        _failures.Remove(real);
        _files[real] = content;
        Register(real);
    }

    /// <summary>Makes a file answer every read with an error, as a counter only root may read does.</summary>
    public void Fail(string path, FileReadStatus status)
    {
        var real = this.Canonicalize(path);

        _files.Remove(real);
        _failures[real] = status;
        Register(real);
    }

    /// <summary>Creates a symbolic link with the text the kernel would write into it.</summary>
    public void Link(string path, string target)
    {
        var slash = path.LastIndexOf('/');
        var real = Join(this.Canonicalize(path[..slash]), path[(slash + 1)..]);

        _links[real] = target;
        Register(real);
    }

    /// <summary>Creates an empty directory.</summary>
    public void CreateDirectory(string path)
    {
        var real = this.Canonicalize(path);

        Register(real);
        _directories.TryAdd(real, []);
    }

    /// <summary>Removes a file, a link or a directory with everything in it.</summary>
    public void Delete(string path)
    {
        var slash = path.LastIndexOf('/');
        var parent = this.Canonicalize(path[..slash]);
        var real = Join(parent, path[(slash + 1)..]);
        var below = real + "/";

        foreach (var store in new IEnumerable<string>[] { _files.Keys, _failures.Keys, _links.Keys, _directories.Keys })
        {
            foreach (var entry in store.Where(entry => entry == real || entry.StartsWith(below, StringComparison.Ordinal)).ToArray())
            {
                _files.Remove(entry);
                _failures.Remove(entry);
                _links.Remove(entry);
                _directories.Remove(entry);
            }
        }

        if (_directories.TryGetValue(parent, out var siblings))
        {
            siblings.Remove(path[(slash + 1)..]);
        }
    }

    /// <summary>How often a file was read.</summary>
    public int ReadCount(string path)
    {
        var real = this.Canonicalize(path);

        return Reads.Count(read => read == real);
    }

    /// <summary>Forgets what was read and listed so far.</summary>
    public void ForgetAccess()
    {
        Reads.Clear();
        Listings.Clear();
    }

    /// <inheritdoc />
    public FileReadResult ReadText(string path)
    {
        var real = this.Canonicalize(path);

        Reads.Add(real);

        if (_failures.TryGetValue(real, out var status))
        {
            return FileReadResult.Unreadable(status);
        }

        return _files.TryGetValue(real, out var content)
            ? FileReadResult.Ok(content)
            : FileReadResult.Unreadable(FileReadStatus.NotFound);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListDirectory(string path)
    {
        var real = this.Canonicalize(path);

        Listings.Add(real);

        return _directories.TryGetValue(real, out var entries) ? [.. entries] : [];
    }

    /// <inheritdoc />
    public bool Exists(string path)
    {
        var real = this.Canonicalize(path);

        return _files.ContainsKey(real) || _failures.ContainsKey(real) || _directories.ContainsKey(real);
    }

    /// <inheritdoc />
    public string? ReadLink(string path) => _links.TryGetValue(path, out var target) ? target : null;

    private void Register(string real)
    {
        var current = real;

        while (current.Length > 1)
        {
            var slash = current.LastIndexOf('/');
            var parent = slash == 0 ? "/" : current[..slash];
            var name = current[(slash + 1)..];

            if (!_directories.TryGetValue(parent, out var entries))
            {
                entries = [];
                _directories.Add(parent, entries);
            }

            if (entries.Contains(name))
            {
                break;
            }

            entries.Add(name);
            current = parent;
        }
    }

    private static string Join(string directory, string name) => directory == "/" ? "/" + name : directory + "/" + name;
}
