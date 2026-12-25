using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>How a request about the user's overlay profiles ended.</summary>
public enum OverlayProfileStatus
{
    /// <summary>Done.</summary>
    Ok,

    /// <summary>There is no such profile.</summary>
    NotFound,

    /// <summary>What was sent cannot be a profile; the error says why.</summary>
    Invalid,

    /// <summary>Another profile has the name, or the profile was saved meanwhile.</summary>
    Conflict,

    /// <summary>The file could not be read or written.</summary>
    Failed,
}

/// <summary>The answer to a request about the user's overlay profiles.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="Profile">The profile, on success; <c>null</c> after a deletion.</param>
/// <param name="Error">Why it did not succeed, in a sentence the user can read.</param>
public readonly record struct OverlayProfileOutcome(OverlayProfileStatus Status, OverlayProfileDto? Profile = null, string? Error = null)
{
    /// <summary>Whether it succeeded.</summary>
    public bool IsSuccess => Status == OverlayProfileStatus.Ok;

    internal static OverlayProfileOutcome NotFound { get; } = new(OverlayProfileStatus.NotFound, Error: "There is no overlay profile with this id.");
}

/// <summary>
/// The user's overlay designs: a folder with a file for each.
/// </summary>
/// <remarks>
/// <para>
/// A file is the design and nothing else, as CapFrameX 1.x's designer exports it: 1.x refuses a file with
/// a member it did not write, so a profile carries none of ours, and the text of a design is kept as it came.
/// A file copied into the folder is a profile, and a profile's file can be handed on and opened in 1.x.
/// </para>
/// <para>
/// The profiles of 1.x itself (<c>OverlayDesigns/profiles.json</c>) are another thing in another place. They are
/// neither read nor written.
/// </para>
/// <para>Thread-safe. The folder is looked at whenever somebody asks; a file is read again when it changed.</para>
/// </remarks>
/// <param name="paths">Where the folder lives.</param>
/// <param name="presets">The shipped designs, which a profile may be copied from.</param>
/// <param name="events">Where changes are announced.</param>
/// <param name="logger">Records files that are no design or cannot be read.</param>
public sealed class OverlayProfiles(
    IAppPaths paths,
    OverlayPresets presets,
    IBridgeEventPublisher events,
    ILogger<OverlayProfiles>? logger = null)
{
    /// <summary>The folder's name inside the configuration directory.</summary>
    public const string FolderName = "OverlayProfiles";

    /// <summary>The largest design, as in CapFrameX 1.x.</summary>
    public const int MaximumDesignBytes = 1024 * 1024;

    /// <summary>The longest name a design has in CapFrameX 1.x.</summary>
    public const int NameLength = 100;

    private const int IdLength = 60;

    // As 1.x writes a design, with the line ends of Windows on every platform: it is then as large here as there.
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        NewLine = "\r\n",
    };

    // Windows gives these names to devices, with any extension.
    private static readonly HashSet<string> DeviceNames = new(
        [
            "con", "prn", "aux", "nul",
            .. Enumerable.Range(1, 9).SelectMany(number => new[] { $"com{number}", $"lpt{number}" }),
        ],
        StringComparer.OrdinalIgnoreCase);

    private readonly ILogger _logger = logger ?? NullLogger<OverlayProfiles>.Instance;
    private readonly Lock _gate = new();
    private Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// How old a file has to be when it is read, for its size and time to tell of the next change. The clock of the file system has ticks
    /// of up to two seconds, and a write within the same one leaves the time as it was.
    /// </summary>
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(2);

    private sealed record Entry(long Length, DateTime ModifiedUtc, bool IsSettled, OverlayProfileSummaryDto? Profile);

    /// <summary>Where the files are.</summary>
    public string Folder => Path.Combine(paths.ConfigurationDirectory, FolderName);

    /// <summary>The profiles, by name.</summary>
    public IReadOnlyList<OverlayProfileSummaryDto> All
    {
        get
        {
            lock (_gate)
            {
                return
                [
                    .. Look().Values
                        .OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(profile => profile.Id, StringComparer.Ordinal),
                ];
            }
        }
    }

    /// <summary>Reads a profile with its design.</summary>
    /// <param name="id">The profile.</param>
    public OverlayProfileOutcome Get(string id)
    {
        lock (_gate)
        {
            return Guarded(() => Look().ContainsKey(id) ? Describe(id) : OverlayProfileOutcome.NotFound);
        }
    }

    /// <summary>Reads a profile for the overlay.</summary>
    /// <param name="id">The profile; a name out of the folder's list, never a path.</param>
    /// <returns>The design, or <c>null</c> when there is none of that id.</returns>
    /// <exception cref="OverlaySceneException">The file is damaged or cannot be read.</exception>
    public OverlayDesign? Find(string id)
    {
        lock (_gate)
        {
            if (!Look().TryGetValue(id, out var profile))
            {
                return null;
            }

            try
            {
                return OverlayDesign.Parse(id, UserFiles.ReadText(FileOf(id)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new OverlaySceneException($"The profile {profile.Name} cannot be read: {exception.Message}", exception);
            }
        }
    }

    /// <summary>Saves a design as a new profile.</summary>
    /// <param name="request">The design, or the design to copy, and the name.</param>
    public OverlayProfileOutcome Create(CreateOverlayProfileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            return Guarded(() =>
            {
                if ((request.Design is null) == (request.CopyOf is null) || request.Template is not null)
                {
                    return Invalid("A new profile needs a design, the id of one to copy or a template, and only one of them.");
                }

                var profiles = Look();
                string text;

                if (request.Design is { } design)
                {
                    text = design.GetRawText();
                }
                else if (profiles.ContainsKey(request.CopyOf!))
                {
                    text = UserFiles.ReadText(FileOf(request.CopyOf!));
                }
                else if (presets.Read(request.CopyOf!) is { } shipped)
                {
                    text = shipped;
                }
                else
                {
                    return new OverlayProfileOutcome(OverlayProfileStatus.NotFound, Error: $"There is no overlay design '{request.CopyOf}'.");
                }

                // Without a name the design keeps its own, made unique: nobody chose it, so nobody has to
                // be told that it is taken.
                var name = request.Name ?? Unused(NameIn(text), profiles.Values);

                if (Check(name, text, profiles, except: null) is { } refused)
                {
                    return refused;
                }

                name = name.Trim();
                text = Named(text, name);

                if (TooLarge(text) is { } tooLarge)
                {
                    return tooLarge;
                }

                var id = NewId(name, profiles);

                Write(id, text);

                return Announced(Describe(id), id, "created");
            });
        }
    }

    /// <summary>Changes a profile: what the request names, nothing else. Its id stays.</summary>
    /// <param name="id">The profile.</param>
    /// <param name="request">What to change.</param>
    public OverlayProfileOutcome Update(string id, UpdateOverlayProfileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            return Guarded(() =>
            {
                var profiles = Look();

                if (!profiles.TryGetValue(id, out var profile))
                {
                    return OverlayProfileOutcome.NotFound;
                }

                // The file itself is asked and not the list, which goes by its size and time.
                if (request.ExpectedRevision is { } expected && expected != Revision(UserFiles.ReadBytes(FileOf(id))))
                {
                    return new OverlayProfileOutcome(
                        OverlayProfileStatus.Conflict,
                        Error: $"The profile {profile.Name} was changed meanwhile. Load it again before saving.");
                }

                if (request.Name is null && request.Design is null)
                {
                    return Describe(id);
                }

                var text = request.Design?.GetRawText() ?? UserFiles.ReadText(FileOf(id));
                var name = request.Name ?? NameIn(text);

                if (Check(name, text, profiles, except: id) is { } refused)
                {
                    return refused;
                }

                text = Named(text, name.Trim());

                if (TooLarge(text) is { } tooLarge)
                {
                    return tooLarge;
                }

                Write(id, text);

                return Announced(Describe(id), id, "updated");
            });
        }
    }

    /// <summary>Deletes a profile.</summary>
    /// <param name="id">The profile.</param>
    public OverlayProfileOutcome Delete(string id)
    {
        lock (_gate)
        {
            return Guarded(() =>
            {
                if (!Look().ContainsKey(id))
                {
                    return OverlayProfileOutcome.NotFound;
                }

                UserFiles.Delete(FileOf(id));
                _entries.Remove(id);

                return Announced(new OverlayProfileOutcome(OverlayProfileStatus.Ok), id, "deleted");
            });
        }
    }

    private static OverlayProfileOutcome Invalid(string error) => new(OverlayProfileStatus.Invalid, Error: error);

    /// <summary>Why a design cannot be a profile under a name; <c>null</c> when it can.</summary>
    private static OverlayProfileOutcome? Check(
        string name,
        string text,
        IReadOnlyDictionary<string, OverlayProfileSummaryDto> profiles,
        string? except)
    {
        var trimmed = name.Trim();

        if (trimmed.Length == 0)
        {
            return Invalid("A profile needs a name.");
        }

        // 1.x's rules, so that it takes the file.
        if (trimmed.Length > NameLength || trimmed.Any(char.IsControl) || trimmed.AsSpan().IndexOfAny('/', '\\') >= 0)
        {
            return Invalid($"A profile's name has at most {NameLength} characters and no slash or line break.");
        }

        if (TooLarge(text) is { } tooLarge)
        {
            return tooLarge;
        }

        try
        {
            OverlayDesign.Parse(trimmed, text);
        }
        catch (OverlaySceneException exception)
        {
            return Invalid(exception.Message);
        }

        return profiles.Values.Any(other => other.Id != except && string.Equals(other.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ? new OverlayProfileOutcome(OverlayProfileStatus.Conflict, Error: $"There is already a profile named {trimmed}.")
            : null;
    }

    /// <summary>Asked once more for the text under its name, which may have been written anew, with line breaks.</summary>
    private static OverlayProfileOutcome? TooLarge(string text) =>
        Encoding.UTF8.GetByteCount(text) > MaximumDesignBytes ? Invalid("The design is larger than 1 MB.") : null;

    private static string NameIn(string text)
    {
        try
        {
            return OverlayDesign.Parse("Overlay", text).Name;
        }
        catch (OverlaySceneException)
        {
            // The check says what is wrong with it.
            return "Overlay";
        }
    }

    private static string Unused(string name, IEnumerable<OverlayProfileSummaryDto> profiles)
    {
        var taken = profiles.Select(profile => profile.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = name.Trim();

        for (var number = 2; taken.Contains(candidate); number++)
        {
            var suffix = $" ({number})";
            candidate = name.Trim()[..Math.Min(name.Trim().Length, NameLength - suffix.Length)] + suffix;
        }

        return candidate;
    }

    /// <summary>The design under a name: the text as it came where it has that name already.</summary>
    private static string Named(string text, string name)
    {
        var document = JsonNode.Parse(text)!.AsObject();

        if (document["name"] is JsonValue value && value.TryGetValue<string>(out var current) && current == name)
        {
            return text;
        }

        document["name"] = name;

        return document.ToJsonString(Indented);
    }

    /// <summary>A file name out of a profile's name, one no other design answers to.</summary>
    private string NewId(string name, IReadOnlyDictionary<string, OverlayProfileSummaryDto> profiles)
    {
        var words = string.Concat(name.Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '-'))
            .Split('-', StringSplitOptions.RemoveEmptyEntries);
        var id = string.Join('-', words);

        id = id.Length == 0 || DeviceNames.Contains(id) ? "Overlay" : id[..Math.Min(id.Length, IdLength)].TrimEnd('-');

        // Case aside, as Windows tells files apart, and past every file that is there, also one that is no design.
        var taken = profiles.Keys
            .Concat(presets.All.Select(preset => preset.Id))
            .Concat(_entries.Keys)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = id;

        for (var number = 2; taken.Contains(candidate); number++)
        {
            candidate = $"{id}-{number}";
        }

        return candidate;
    }

    private string FileOf(string id) => Path.Combine(Folder, id + ".json");

    /// <summary>Written beside the file and moved into place, so an interrupted write leaves the old design.</summary>
    private void Write(string id, string text)
    {
        UserFiles.CreateFolder(Folder);

        var file = FileOf(id);
        var temporary = file + ".tmp";

        try
        {
            UserFiles.WriteText(temporary, text);
            UserFiles.Move(temporary, file);
            _entries.Remove(id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try
            {
                UserFiles.Delete(temporary);
            }
            catch (Exception leftover) when (leftover is IOException or UnauthorizedAccessException)
            {
                // The first failure is the one to report.
            }

            throw;
        }
    }

    private OverlayProfileOutcome Describe(string id)
    {
        var bytes = UserFiles.ReadBytes(FileOf(id));
        using var document = JsonDocument.Parse(WithoutMark(bytes));
        var name = OverlayDesign.Parse(id, Encoding.UTF8.GetString(WithoutMark(bytes).Span)).Name;

        return new OverlayProfileOutcome(
            OverlayProfileStatus.Ok,
            new OverlayProfileDto(id, name, UserFiles.Look(FileOf(id))?.ModifiedUtc ?? default, Revision(bytes), document.RootElement.Clone()));
    }

    private OverlayProfileOutcome Announced(OverlayProfileOutcome outcome, string id, string change)
    {
        events.Publish(BridgeEventTypes.OverlayProfilesChanged, new OverlayProfilesChangedDto(id, change));

        return outcome;
    }

    private OverlayProfileOutcome Guarded(Func<OverlayProfileOutcome> command)
    {
        try
        {
            return command();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OverlaySceneException or JsonException)
        {
            _logger.LogWarning(exception, "Overlay: the profiles in '{Folder}' could not be read or written.", Folder);

            return new OverlayProfileOutcome(OverlayProfileStatus.Failed, Error: $"The profile's file could not be read or written: {exception.Message}");
        }
    }

    /// <summary>The folder as it is. Under the lock.</summary>
    private Dictionary<string, OverlayProfileSummaryDto> Look()
    {
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        if (UserFiles.FolderExists(Folder))
        {
            foreach (var path in UserFiles.List(Folder, "*.json"))
            {
                // Deleted between the list and the look.
                if (UserFiles.Look(path) is not { } file)
                {
                    continue;
                }

                var id = Path.GetFileNameWithoutExtension(path);

                entries[id] = _entries.TryGetValue(id, out var known) && known.IsSettled && known.Length == file.Length && known.ModifiedUtc == file.ModifiedUtc
                    ? known
                    : Read(id, path, file);
            }
        }

        _entries = entries;

        return entries
            .Where(entry => entry.Value.Profile is not null)
            .ToDictionary(entry => entry.Key, entry => entry.Value.Profile!, StringComparer.Ordinal);
    }

    private Entry Read(string id, string path, UserFile file)
    {
        OverlayProfileSummaryDto? profile = null;
        var isSettled = DateTime.UtcNow - file.ModifiedUtc > Settled;

        try
        {
            if (file.Length > MaximumDesignBytes)
            {
                throw new OverlaySceneException("It is larger than 1 MB.");
            }

            var bytes = UserFiles.ReadBytes(path);
            var design = OverlayDesign.Parse(id, Encoding.UTF8.GetString(WithoutMark(bytes).Span));

            profile = new OverlayProfileSummaryDto(id, design.Name, file.ModifiedUtc, Revision(bytes));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OverlaySceneException)
        {
            _logger.LogWarning("Overlay: '{File}' is no design that can be read: {Reason}", path, exception.Message);
        }

        return new Entry(file.Length, file.ModifiedUtc, isSettled, profile);
    }

    /// <summary>An editor may have put a byte order mark before the text.</summary>
    private static ReadOnlyMemory<byte> WithoutMark(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsMemory(Encoding.UTF8.Preamble.Length) : bytes;

    private static string Revision(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 8));
}
