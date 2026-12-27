using System.Text.Json;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The processes the capture leaves alone: the defaults of <see cref="ProcessCatalog"/> with the
/// user's own changes on top.
/// </summary>
/// <remarks>
/// The changes are stored, not the list: a later version that adds a launcher to the defaults then
/// reaches the users who never touched it, and an entry the user took off stays off. A file of its
/// own beside the settings, as 1.x kept its process list apart, because it is a list of hundreds of
/// names that only grows with the user's games.
/// <para>
/// The defaults are those that came with this version until CapFrameX' server has said others (<see cref="IgnoreListExchange"/>). Its
/// list is kept in a second file and stands in their place, so that a program that was on it by mistake is off it again.
/// </para>
/// </remarks>
public sealed class CaptureIgnoreList
{
    /// <summary>Name of the file inside the configuration directory.</summary>
    public const string FileName = "CaptureIgnoreList.json";

    /// <summary>Name of the file with the server's list, beside it.</summary>
    public const string DefaultsFileName = "IgnoredProcesses.json";

    private const int MostDefaults = 20_000;
    private const int LongestName = 100;

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string? _path;
    private readonly string? _defaultsPath;
    private readonly ILogger? _logger;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _added = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removed = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _defaults;
    private string? _defaultsTag;
    private long _version;

    /// <summary>Creates the list.</summary>
    /// <param name="catalog">Where the defaults come from.</param>
    /// <param name="paths">Where the user's changes are kept; <c>null</c> keeps them in memory only.</param>
    /// <param name="logger">Records a file that could not be read or written.</param>
    public CaptureIgnoreList(ProcessCatalog catalog, IAppPaths? paths = null, ILogger<CaptureIgnoreList>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        _defaults = new(catalog.IgnoredByDefault, StringComparer.OrdinalIgnoreCase);
        _path = paths is null ? null : Path.Combine(paths.ConfigurationDirectory, FileName);
        _defaultsPath = paths is null ? null : Path.Combine(paths.ConfigurationDirectory, DefaultsFileName);
        _logger = logger;
        LoadDefaults();
        Load();
    }

    /// <summary>The user put a program on the list, or took one off: its name, and whether it is on it now. Raised after the change.</summary>
    public event Action<string, bool>? ChangedByUser;

    /// <summary>The server's mark of the defaults in use; <c>null</c> for those that came with this version.</summary>
    public string? DefaultsTag
    {
        get
        {
            lock (_gate)
            {
                return _defaultsTag;
            }
        }
    }

    /// <summary>Counts every change, so a reader can tell whether its copy is current.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Whether a process is ignored.</summary>
    /// <param name="processName">The executable name, with or without extension.</param>
    public bool IsIgnored(string processName)
    {
        var name = ProcessCatalog.Normalize(processName);

        lock (_gate)
        {
            return _added.Contains(name) || (_defaults.Contains(name) && !_removed.Contains(name));
        }
    }

    /// <summary>Every ignored name, sorted.</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_gate)
            {
                return [.. _defaults
                    .Where(name => !_removed.Contains(name))
                    .Concat(_added)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase)];
            }
        }
    }

    /// <summary>Puts a process on the list.</summary>
    /// <param name="processName">The executable name, with or without extension.</param>
    /// <returns>Whether the list changed.</returns>
    public bool Ignore(string processName) => Change(processName, ignore: true);

    /// <summary>Takes a process off the list.</summary>
    /// <param name="processName">The executable name, with or without extension.</param>
    /// <returns>Whether the list changed.</returns>
    public bool Unignore(string processName) => Change(processName, ignore: false);

    /// <summary>Takes the server's list in place of the defaults. The user's own changes stay on top of it.</summary>
    /// <param name="names">The names.</param>
    /// <param name="tag">The server's mark of them.</param>
    /// <returns>Whether it is one; the old defaults stay where it is not.</returns>
    public bool UseDefaults(IReadOnlyCollection<string> names, string? tag)
    {
        ArgumentNullException.ThrowIfNull(names);

        if (!TakeDefaults(names, tag))
        {
            return false;
        }

        if (_defaultsPath is not null)
        {
            Write(_defaultsPath, JsonSerializer.Serialize(new StoredDefaults(tag, [.. names]), Format));
        }

        return true;
    }

    private bool TakeDefaults(IReadOnlyCollection<string> names, string? tag)
    {
        // All or nothing: a list with something else in it is not the server's.
        if (names.Count is 0 or > MostDefaults
            || names.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > LongestName || name.AsSpan().IndexOfAny('/', '\\') >= 0 || name.Any(char.IsControl)))
        {
            return false;
        }

        lock (_gate)
        {
            _defaults = new(names.Select(ProcessCatalog.Normalize).Concat(ProcessCatalog.OwnPrograms), StringComparer.OrdinalIgnoreCase);
            _defaultsTag = tag;
            Interlocked.Increment(ref _version);
        }

        return true;
    }

    private bool Change(string processName, bool ignore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);

        var name = ProcessCatalog.Normalize(processName);

        lock (_gate)
        {
            var isIgnored = _added.Contains(name) || (_defaults.Contains(name) && !_removed.Contains(name));

            if (isIgnored == ignore)
            {
                return false;
            }

            if (ignore)
            {
                _removed.Remove(name);

                if (!_defaults.Contains(name))
                {
                    _added.Add(name);
                }
            }
            else
            {
                _added.Remove(name);

                if (_defaults.Contains(name))
                {
                    _removed.Add(name);
                }
            }

            Interlocked.Increment(ref _version);
            Save();
        }

        ChangedByUser?.Invoke(name, ignore);

        return true;
    }

    private void LoadDefaults()
    {
        if (_defaultsPath is null || !UserFiles.Exists(_defaultsPath))
        {
            return;
        }

        try
        {
            if (JsonSerializer.Deserialize<StoredDefaults>(UserFiles.ReadText(_defaultsPath), Format) is { Names: { } names } stored && TakeDefaults(names, stored.Tag))
            {
                return;
            }

            _logger?.LogWarning("'{Path}' is no list of ignored programs; that of this version is in use.", _defaultsPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger?.LogWarning(exception, "'{Path}' could not be read; the list of this version is in use.", _defaultsPath);
        }
    }

    private void Load()
    {
        if (_path is null || !UserFiles.Exists(_path))
        {
            return;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(UserFiles.ReadText(_path), Format);

            foreach (var name in stored?.Added ?? [])
            {
                _added.Add(ProcessCatalog.Normalize(name));
            }

            foreach (var name in stored?.Removed ?? [])
            {
                _removed.Add(ProcessCatalog.Normalize(name));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger?.LogWarning(exception, "'{Path}' could not be read; the default ignore list is in use.", _path);
        }
    }

    private void Save()
    {
        if (_path is not null)
        {
            Write(_path, JsonSerializer.Serialize(
                new Stored([.. _added.Order(StringComparer.OrdinalIgnoreCase)], [.. _removed.Order(StringComparer.OrdinalIgnoreCase)]), Format));
        }
    }

    private void Write(string path, string text)
    {
        try
        {
            UserFiles.CreateFolder(Path.GetDirectoryName(path)!);

            var temporary = path + ".tmp";

            UserFiles.WriteText(temporary, text);
            UserFiles.Move(temporary, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // In effect either way; it just does not survive a restart.
            _logger?.LogWarning(exception, "The ignore list could not be written to '{Path}'.", path);
        }
    }

    private sealed record Stored(List<string> Added, List<string> Removed);

    private sealed record StoredDefaults(string? Tag, List<string>? Names);
}
