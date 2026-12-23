using System.Reflection;
using System.Text.Json;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// What CapFrameX knows about executables: the ones it never captures by default, and the ones it
/// knows as games, with the name a capture is filed under.
/// </summary>
/// <remarks>
/// Read from CapFrameX 1.x's own process list (<c>source/CapFrameX.Data/ProcessList/Processes.json</c>),
/// embedded as it is rather than copied, so the two applications ignore the same launchers and
/// browsers and name the same games. Names are compared without the extension and without case, as
/// 1.x compares them.
/// </remarks>
public sealed class ProcessCatalog
{
    /// <summary>Name of the embedded resource.</summary>
    public const string ResourceName = "CapFrameX.Service.Application.Capture.Processes.json";

    /// <summary>
    /// CapFrameX's own programs, which 1.x's list cannot know: the services, whose overlay window presents like any game, and
    /// the frontend as it is called outside an installation. The process list leaves the service's own process out by its id
    /// (<see cref="CaptureProcessList"/>); these are the names of another one beside it.
    /// </summary>
    public static readonly IReadOnlyList<string> OwnPrograms = ["CapFrameX.Service.Windows", "CapFrameX.Service.Linux", "capframex-ui"];

    private readonly HashSet<string> _ignored;
    private readonly Dictionary<string, string?> _games;

    /// <summary>Creates a catalogue from explicit lists, for tests and for a host without the resource.</summary>
    /// <param name="ignoredByDefault">Executables never captured by default.</param>
    /// <param name="games">Executables known as games, with their display name or <c>null</c>.</param>
    public ProcessCatalog(IEnumerable<string> ignoredByDefault, IReadOnlyDictionary<string, string?> games)
    {
        _ignored = new HashSet<string>(ignoredByDefault.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        _games = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, display) in games)
        {
            _games[Normalize(name)] = display;
        }
    }

    /// <summary>The executables never captured unless the user says otherwise.</summary>
    public IReadOnlyCollection<string> IgnoredByDefault => _ignored;

    /// <summary>Whether an executable is ignored by default.</summary>
    /// <param name="processName">The executable name, with or without extension.</param>
    public bool IsIgnoredByDefault(string processName) => _ignored.Contains(Normalize(processName));

    /// <summary>Whether CapFrameX knows the executable as a game.</summary>
    /// <param name="processName">The executable name, with or without extension.</param>
    public bool IsKnownGame(string processName) => _games.ContainsKey(Normalize(processName));

    /// <summary>The name a capture of the executable is filed under, or <c>null</c> where none is known.</summary>
    /// <param name="processName">The executable name, with or without extension.</param>
    public string? GameName(string processName) =>
        _games.TryGetValue(Normalize(processName), out var display) ? display : null;

    /// <summary>The catalogue embedded in this assembly.</summary>
    public static ProcessCatalog LoadEmbedded()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);

        if (stream is null)
        {
            return new ProcessCatalog(OwnPrograms, new Dictionary<string, string?>());
        }

        var entries = JsonSerializer.Deserialize<List<Entry>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        var games = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries.Where(entry => !entry.IsBlacklisted && !string.IsNullOrWhiteSpace(entry.Name)))
        {
            games[entry.Name!] = string.IsNullOrWhiteSpace(entry.DisplayName) ? null : entry.DisplayName;
        }

        return new ProcessCatalog(
            entries.Where(entry => entry.IsBlacklisted && !string.IsNullOrWhiteSpace(entry.Name)).Select(entry => entry.Name!).Concat(OwnPrograms),
            games);
    }

    /// <summary>An executable name without the <c>.exe</c> 1.x leaves off.</summary>
    /// <param name="processName">The name.</param>
    public static string Normalize(string processName)
    {
        var name = processName.Trim();

        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private sealed class Entry
    {
        public string? Name { get; set; }

        public string? DisplayName { get; set; }

        public bool IsBlacklisted { get; set; }
    }
}
