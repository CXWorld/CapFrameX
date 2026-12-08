using System.Text;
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
/// </remarks>
public sealed class CaptureIgnoreList
{
    /// <summary>Name of the file inside the configuration directory.</summary>
    public const string FileName = "CaptureIgnoreList.json";

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly ProcessCatalog _catalog;
    private readonly string? _path;
    private readonly ILogger? _logger;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _added = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removed = new(StringComparer.OrdinalIgnoreCase);
    private long _version;

    /// <summary>Creates the list.</summary>
    /// <param name="catalog">Where the defaults come from.</param>
    /// <param name="paths">Where the user's changes are kept; <c>null</c> keeps them in memory only.</param>
    /// <param name="logger">Records a file that could not be read or written.</param>
    public CaptureIgnoreList(ProcessCatalog catalog, IAppPaths? paths = null, ILogger<CaptureIgnoreList>? logger = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _path = paths is null ? null : Path.Combine(paths.ConfigurationDirectory, FileName);
        _logger = logger;
        Load();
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
            return _added.Contains(name) || (_catalog.IsIgnoredByDefault(name) && !_removed.Contains(name));
        }
    }

    /// <summary>Every ignored name, sorted.</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_gate)
            {
                return [.. _catalog.IgnoredByDefault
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

    private bool Change(string processName, bool ignore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);

        var name = ProcessCatalog.Normalize(processName);

        lock (_gate)
        {
            var isIgnored = _added.Contains(name) || (_catalog.IsIgnoredByDefault(name) && !_removed.Contains(name));

            if (isIgnored == ignore)
            {
                return false;
            }

            if (ignore)
            {
                _removed.Remove(name);

                if (!_catalog.IsIgnoredByDefault(name))
                {
                    _added.Add(name);
                }
            }
            else
            {
                _added.Remove(name);

                if (_catalog.IsIgnoredByDefault(name))
                {
                    _removed.Add(name);
                }
            }

            Interlocked.Increment(ref _version);
            Save();
        }

        return true;
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
        {
            return;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path), Format);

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
        if (_path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            var temporary = _path + ".tmp";
            var stored = new Stored([.. _added.Order(StringComparer.OrdinalIgnoreCase)], [.. _removed.Order(StringComparer.OrdinalIgnoreCase)]);

            File.WriteAllText(temporary, JsonSerializer.Serialize(stored, Format), new UTF8Encoding(false));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // In effect either way; it just does not survive a restart.
            _logger?.LogWarning(exception, "The ignore list could not be written to '{Path}'.", _path);
        }
    }

    private sealed record Stored(List<string> Added, List<string> Removed);
}
