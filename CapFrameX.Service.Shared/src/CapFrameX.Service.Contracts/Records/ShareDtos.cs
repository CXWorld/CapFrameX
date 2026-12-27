using CapFrameX.Service.Contracts.Comparison;

namespace CapFrameX.Service.Contracts.Records;

/// <summary>What to put into a file for somebody else.</summary>
/// <param name="Ids">The records. May be left out with a comparison, which names its own.</param>
/// <param name="Title">What the file is about, in a line.</param>
/// <param name="Note">What there is to say about it.</param>
/// <param name="Comparison">A comparison of these records, as a save would have it: the other side gets it as a saved one.</param>
public sealed record ShareRequest(
    IReadOnlyList<Guid>? Ids = null, string? Title = null, string? Note = null, CreateComparisonSetRequest? Comparison = null);

/// <summary>What is in such a file, before anything of it is taken over.</summary>
/// <param name="Title">What it is about.</param>
/// <param name="Note">What there is to say about it.</param>
/// <param name="CreatedAt">When it was made.</param>
/// <param name="CreatedBy">With which version.</param>
/// <param name="Captures">Its captures.</param>
/// <param name="Comparison">The comparison in it, if there is one.</param>
public sealed record SharedFileDto(
    string? Title,
    string? Note,
    DateTimeOffset? CreatedAt,
    string? CreatedBy,
    IReadOnlyList<SharedCaptureDto> Captures,
    SharedComparisonDto? Comparison);

/// <summary>A capture in the file.</summary>
/// <param name="Index">Its place in the file, by which an import names it.</param>
/// <param name="File">What it is called there.</param>
/// <param name="GameName">The game.</param>
/// <param name="ProcessName">Its program.</param>
/// <param name="CapturedAt">When it was taken.</param>
/// <param name="DurationSeconds">How long it is.</param>
/// <param name="RunCount">Its runs.</param>
/// <param name="FrameCount">Its frames.</param>
/// <param name="Processor">The CPU it was taken on.</param>
/// <param name="Gpu">The GPU.</param>
/// <param name="Comment">What was noted about it.</param>
/// <param name="AverageFps">Its average frame rate.</param>
/// <param name="P1Fps">Its 1st percentile.</param>
/// <param name="Sparkline">Decimated frame times.</param>
/// <param name="RecordId">The record that has this capture already.</param>
/// <param name="Problem">Why it cannot be taken over; then the rest is empty.</param>
public sealed record SharedCaptureDto(
    int Index,
    string File,
    string? GameName = null,
    string? ProcessName = null,
    DateTimeOffset? CapturedAt = null,
    double DurationSeconds = 0,
    int RunCount = 0,
    int FrameCount = 0,
    string? Processor = null,
    string? Gpu = null,
    string? Comment = null,
    double? AverageFps = null,
    double? P1Fps = null,
    IReadOnlyList<double>? Sparkline = null,
    Guid? RecordId = null,
    string? Problem = null);

/// <summary>The comparison in the file.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Description">The note about it.</param>
/// <param name="CaptureCount">How many of the file's captures it compares.</param>
public sealed record SharedComparisonDto(string Name, string? Description, int CaptureCount);

/// <summary>What was taken over.</summary>
/// <param name="Imported">Captures that are new.</param>
/// <param name="AlreadyKnown">Captures that were there before.</param>
/// <param name="Failed">Captures that could not be taken over.</param>
/// <param name="Errors">Why, and why the comparison was not.</param>
/// <param name="RecordIds">The records of all that are there now, in the file's order.</param>
/// <param name="ComparisonId">The saved comparison.</param>
/// <param name="ComparisonName">What it is called here: its own name may have been taken.</param>
public sealed record SharedImportDto(
    int Imported,
    int AlreadyKnown,
    int Failed,
    IReadOnlyList<string> Errors,
    IReadOnlyList<Guid> RecordIds,
    Guid? ComparisonId = null,
    string? ComparisonName = null);
