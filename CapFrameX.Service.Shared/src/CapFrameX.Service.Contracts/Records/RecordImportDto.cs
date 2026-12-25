namespace CapFrameX.Service.Contracts.Records;

/// <summary>A folder the service offers to import from.</summary>
/// <param name="Path">The folder.</param>
/// <param name="Origin">Where the suggestion came from, so the user can tell them apart.</param>
/// <param name="CaptureCount">How many captures in it and its subfolders are not in the database yet.</param>
/// <param name="Bytes">How large their files are together.</param>
/// <param name="DatabaseBytes">About how much they take in the database, where they are packed.</param>
/// <param name="Listed">
/// Whether they are in the record list already, because the service watches the folder. Then an import changes where the captures are
/// kept, and not which ones there are.
/// </param>
public sealed record ImportSourceDto(string Path, string Origin, int CaptureCount, long Bytes, long DatabaseBytes, bool Listed = false);

/// <summary>What an import could offer.</summary>
/// <param name="Sources">Folders worth importing from, each holding at least one capture that is not in the database.</param>
/// <param name="Offered">
/// Whether the user has already been asked, or is being asked on the page of the first start. The frontend asks once and never
/// again, whichever way they answered.
/// </param>
/// <param name="FreeBytes">What is free on the drive of the database; <c>null</c> where that cannot be found out.</param>
public sealed record ImportSourcesResponse(IReadOnlyList<ImportSourceDto> Sources, bool Offered, long? FreeBytes = null);

/// <summary>Where to import from.</summary>
/// <param name="Path">A folder, or a single capture file.</param>
/// <param name="Recursive">Whether to look in the folder's subfolders too.</param>
public sealed record ImportRequest(string Path, bool Recursive = true);

/// <summary>What an import did.</summary>
/// <param name="Imported">Captures that entered the database.</param>
/// <param name="AlreadyKnown">Captures the database already held.</param>
/// <param name="Failed">Files that could not be read.</param>
/// <param name="Total">Files the import looked at.</param>
/// <param name="Errors">Why the failures failed, for the user to act on; capped in length.</param>
public sealed record ImportResultDto(
    int Imported,
    int AlreadyKnown,
    int Failed,
    int Total,
    IReadOnlyList<string> Errors);

/// <summary>What an import in the background reads.</summary>
/// <param name="Path">
/// A folder with its subfolders, or a single capture file, that the user named. Left out: every folder the service suggests, which is
/// how the first start asks for it.
/// </param>
public sealed record ImportRunRequest(string? Path = null);

/// <summary>A file an import could not use.</summary>
/// <param name="File">The file.</param>
/// <param name="Reason">Why, in a sentence for the user.</param>
public sealed record ImportFailureDto(string File, string Reason);

/// <summary>
/// The import in the background: how far it is, or what came of it.
/// </summary>
/// <remarks>Sent on <c>import.changed</c> a few times a second while it runs, then without <see cref="Failures"/>.</remarks>
/// <param name="State">One of <see cref="ImportRunStates"/>.</param>
/// <param name="Total">Files it reads; 0 while it looks for them.</param>
/// <param name="Done">Files it is through with.</param>
/// <param name="Imported">Captures that entered the database.</param>
/// <param name="AlreadyKnown">Captures the database already held.</param>
/// <param name="Failed">Files it could not use.</param>
/// <param name="TotalBytes">How large the files are together.</param>
/// <param name="DoneBytes">How large those are that it is through with.</param>
/// <param name="Waiting">Whether it waits for a capture that runs to end.</param>
/// <param name="Failures">The files it could not use, and why; the first few hundred.</param>
/// <param name="Error">Why the import ended before its time; <c>null</c> where it did not.</param>
public sealed record ImportRunDto(
    string State,
    int Total,
    int Done,
    int Imported,
    int AlreadyKnown,
    int Failed,
    long TotalBytes,
    long DoneBytes,
    bool Waiting,
    IReadOnlyList<ImportFailureDto> Failures,
    string? Error)
{
    /// <summary>No import since the service started, or none anybody still wants to hear of.</summary>
    public static ImportRunDto None { get; } = new(ImportRunStates.None, 0, 0, 0, 0, 0, 0, 0, Waiting: false, [], Error: null);
}

/// <summary>The states of an import in the background.</summary>
public static class ImportRunStates
{
    /// <summary>There is none.</summary>
    public const string None = "none";

    /// <summary>It runs.</summary>
    public const string Running = "running";

    /// <summary>It is through with every file.</summary>
    public const string Finished = "finished";

    /// <summary>The user stopped it. What was imported until then stays.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>It could not go on, for the reason it gives. What was imported until then stays.</summary>
    public const string Failed = "failed";
}
