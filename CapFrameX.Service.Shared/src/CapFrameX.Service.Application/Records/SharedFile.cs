using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Records;

namespace CapFrameX.Service.Application.Records;

/// <summary>What was handed over is no file captures can be taken from. The message is for the user.</summary>
/// <param name="message">Why.</param>
/// <param name="inner">What the reader said.</param>
public sealed class SharedFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What a file for somebody else says about itself.</summary>
/// <param name="Format">The form of this text. One that is higher than <see cref="Current"/> is of a later version.</param>
/// <param name="Title">What the file is about.</param>
/// <param name="Note">What there is to say about it.</param>
/// <param name="CreatedAt">When it was made.</param>
/// <param name="CreatedBy">With which version.</param>
/// <param name="Comparison">The comparison in it.</param>
public sealed record SharedAbout(
    int Format = SharedAbout.Current,
    string? Title = null,
    string? Note = null,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    SharedComparison? Comparison = null)
{
    /// <summary>The form this version writes.</summary>
    public const int Current = 1;

    /// <summary>The longest title.</summary>
    public const int TitleLength = 200;

    /// <summary>The longest note.</summary>
    public const int NoteLength = 4000;
}

/// <summary>A comparison in the file. It names its captures by their files, since the ids are those of another library.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Description">The note about it.</param>
/// <param name="Options">How the view showed it, without its baseline.</param>
/// <param name="Baseline">The file the others are measured against.</param>
/// <param name="Items">Its captures, in their order.</param>
public sealed record SharedComparison(
    string Name, string? Description, ComparisonOptionsDto? Options, string? Baseline, IReadOnlyList<SharedComparisonItem> Items);

/// <summary>A capture of the comparison.</summary>
/// <param name="File">Its file.</param>
/// <param name="Label">What it is named there.</param>
/// <param name="Caption">What it was called when it was compared.</param>
public sealed record SharedComparisonItem(string File, string? Label = null, string? Caption = null);

/// <summary>
/// The file captures are handed over in: a ZIP archive with a file of CapFrameX 1.x for each of them, and a text that says what it is
/// about (<see cref="AboutName"/>).
/// </summary>
/// <remarks>
/// <para>
/// So nobody needs CapFrameX 2.0 to get at the captures: whoever unpacks it has files 1.9 opens. An archive without that text, as the export
/// makes it, and a single file of 1.x are read all the same.
/// </para>
/// <para>
/// It comes from somebody else. Nothing of it is unpacked into a folder, no name in it is taken for a path, and what it says about its own size is
/// not believed: whoever reads counts.
/// </para>
/// </remarks>
public sealed class SharedFile : IDisposable
{
    /// <summary>What such a file ends with.</summary>
    public const string Extension = ".capframex";

    /// <summary>The text about the file. Not one of the captures' ending: whoever unpacks the archive into a folder of captures has no stray one.</summary>
    public const string AboutName = "about.capframexinfo";

    /// <summary>How large the file may be: about 3,000 captures of a minute.</summary>
    public const long LargestFile = 256L * 1024 * 1024;

    /// <summary>How many captures may be in it.</summary>
    public const int MostCaptures = 1000;

    // An hour at 500 frames a second has about 400 MB as text.
    private const long LargestCapture = 512L * 1024 * 1024;
    private const long LargestOfAll = 4096L * 1024 * 1024;
    private const long LargestAbout = 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 16,
        WriteIndented = true,
    };

    private readonly ZipArchive? _archive;
    private readonly Stream? _single;
    private readonly IReadOnlyList<ZipArchiveEntry> _entries = [];
    private long _unpacked;

    private SharedFile(Stream single) => (_single, Names) = (single, ["capture" + RecordFileReader.Extension]);

    private SharedFile(ZipArchive archive, IReadOnlyList<ZipArchiveEntry> entries, SharedAbout about)
    {
        (_archive, _entries, About) = (archive, entries, about);
        Names = [.. entries.Select(entry => entry.FullName)];
    }

    /// <summary>What it says about itself.</summary>
    public SharedAbout About { get; } = new();

    /// <summary>The captures in it, by the names of their files.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Writes the text about a file.</summary>
    /// <param name="about">What there is to say.</param>
    public static string Write(SharedAbout about) => JsonSerializer.Serialize(about, Json);

    /// <summary>Opens a file.</summary>
    /// <param name="content">Its content, from its beginning; it has to be there as long as this is.</param>
    /// <exception cref="SharedFileException">It is none.</exception>
    public static SharedFile Open(Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);

        Span<byte> begin = stackalloc byte[64];
        var length = content.ReadAtLeast(begin, begin.Length, throwOnEndOfStream: false);
        content.Position = 0;

        // Behind the mark some programs put before a text.
        var first = begin[..length].TrimStart((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF, (byte)' ', (byte)'\t', (byte)'\r', (byte)'\n']);

        if (first.StartsWith("{"u8))
        {
            return new SharedFile(content);
        }

        if (!begin[..length].StartsWith("PK"u8))
        {
            throw new SharedFileException("This is no file of CapFrameX.");
        }

        ZipArchive archive;

        try
        {
            archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);

            // The table of its contents is read with the first question.
            _ = archive.Entries.Count;
        }
        catch (InvalidDataException exception)
        {
            throw new SharedFileException("The file is damaged, or not whole.", exception);
        }

        try
        {
            var captures = archive.Entries
                .Where(entry => entry.Name.EndsWith(RecordFileReader.Extension, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (captures.Length == 0)
            {
                throw new SharedFileException("There are no captures in this file.");
            }

            if (captures.Length > MostCaptures)
            {
                throw new SharedFileException($"There are {captures.Length} captures in this file. CapFrameX takes {MostCaptures} at once.");
            }

            return new SharedFile(archive, captures, AboutOf(archive));
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    /// <summary>The text of a capture.</summary>
    /// <param name="index">Its place in <see cref="Names"/>.</param>
    /// <param name="cancellationToken">Gives up.</param>
    /// <exception cref="SharedFileException">It cannot be read.</exception>
    public async Task<string> ReadAsync(int index, CancellationToken cancellationToken = default)
    {
        if (_single is not null)
        {
            _single.Position = 0;

            return await TextAsync(_single, LargestCapture, cancellationToken);
        }

        var text = await TextAsync(_entries[index], Math.Min(LargestCapture, LargestOfAll - _unpacked), cancellationToken);
        _unpacked += text.Length;

        return text;
    }

    /// <inheritdoc />
    public void Dispose() => _archive?.Dispose();

    private static SharedAbout AboutOf(ZipArchive archive)
    {
        if (archive.GetEntry(AboutName) is not { } entry)
        {
            return new SharedAbout();
        }

        SharedAbout? about;

        try
        {
            about = JsonSerializer.Deserialize<SharedAbout>(TextAsync(entry, LargestAbout, CancellationToken.None).GetAwaiter().GetResult(), Json);
        }
        catch (Exception exception) when (exception is JsonException or SharedFileException)
        {
            // The captures are what counts, and they stand for themselves.
            return new SharedAbout();
        }

        if (about?.Format > SharedAbout.Current)
        {
            throw new SharedFileException("This file was made by a later version of CapFrameX. Update CapFrameX to open it.");
        }

        return about is null ? new SharedAbout() : about with
        {
            Title = Clean(about.Title, SharedAbout.TitleLength, lines: false),
            Note = Clean(about.Note, SharedAbout.NoteLength, lines: true),
            CreatedBy = Clean(about.CreatedBy, 100, lines: false),
            Comparison = about.Comparison is { Name: not null, Items: { Count: > 0 } items } comparison && items.All(item => item?.File is not null) ? comparison : null,
        };
    }

    /// <summary>A text for people: without signs that show nothing, and of a length that has an end. An empty one is none.</summary>
    /// <param name="text">The text.</param>
    /// <param name="longest">How long it may be.</param>
    /// <param name="lines">Whether it may have several lines.</param>
    internal static string? Clean(string? text, int longest, bool lines)
    {
        if (text is null)
        {
            return null;
        }

        var clean = new StringBuilder(Math.Min(text.Length, longest));

        foreach (var sign in text.ReplaceLineEndings("\n"))
        {
            if (clean.Length == longest)
            {
                break;
            }

            if (sign == '\n' ? lines : !char.IsControl(sign))
            {
                clean.Append(sign);
            }
            else if (sign is '\n' or '\t')
            {
                clean.Append(' ');
            }
        }

        return clean.ToString().Trim() is { Length: > 0 } left ? left : null;
    }

    private static async Task<string> TextAsync(ZipArchiveEntry entry, long most, CancellationToken cancellationToken)
    {
        try
        {
            await using var content = await entry.OpenAsync(cancellationToken);

            return await TextAsync(content, most, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IOException)
        {
            throw new SharedFileException("It is damaged.", exception);
        }
    }

    private static async Task<string> TextAsync(Stream content, long most, CancellationToken cancellationToken)
    {
        // Counted while it is unpacked: a few kilobytes of an archive can become as many gigabytes, whatever it says before.
        using var text = new MemoryStream();
        var part = new byte[128 * 1024];

        for (int read; (read = await content.ReadAsync(part, cancellationToken)) > 0;)
        {
            if (text.Length + read > most)
            {
                throw new SharedFileException("It is too large.");
            }

            text.Write(part, 0, read);
        }

        var all = text.GetBuffer().AsSpan(0, (int)text.Length);

        return Encoding.UTF8.GetString(all.StartsWith(Encoding.UTF8.Preamble) ? all[Encoding.UTF8.Preamble.Length..] : all);
    }
}
