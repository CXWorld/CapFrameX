namespace CapFrameX.Service.Contracts.Updates;

/// <summary>What the updates are at (<see cref="UpdatesDto.State"/>).</summary>
public static class UpdateStates
{
    /// <summary>CapFrameX does not update itself here: a package manager does, or nobody installed it.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>Nobody has asked yet.</summary>
    public const string Unknown = "unknown";

    /// <summary>The list of releases is being read.</summary>
    public const string Checking = "checking";

    /// <summary>There is nothing newer.</summary>
    public const string Current = "current";

    /// <summary>There is a release that can be downloaded.</summary>
    public const string Available = "available";

    /// <summary>It is being downloaded.</summary>
    public const string Downloading = "downloading";

    /// <summary>It is here, checked, and can be installed.</summary>
    public const string Ready = "ready";

    /// <summary>Its setup runs and is about to end this service.</summary>
    public const string Installing = "installing";

    /// <summary>The last step did not work out; the detail says why.</summary>
    public const string Failed = "failed";
}

/// <summary>A release of CapFrameX.</summary>
/// <param name="Version">Its version, four numbers.</param>
/// <param name="Beta">Whether it is a beta.</param>
/// <param name="ReleasedAt">When it came out.</param>
/// <param name="Summary">What it is about, in a sentence or two.</param>
/// <param name="Highlights">What is new, one line each.</param>
/// <param name="Size">How much there is to download, in bytes.</param>
/// <param name="Older">Whether it is older than the version that runs.</param>
public sealed record UpdateReleaseDto(
    string Version,
    bool Beta,
    DateTimeOffset? ReleasedAt,
    string? Summary,
    IReadOnlyList<string> Highlights,
    long Size,
    bool Older);

/// <summary>What there is to know about updates.</summary>
/// <param name="State">One of <see cref="UpdateStates"/>.</param>
/// <param name="Installed">The version that runs.</param>
/// <param name="Detail">Why, in a sentence, where the state does not say it all.</param>
/// <param name="Release">The release the state is about.</param>
/// <param name="Percent">While it is downloaded: how much of it is here.</param>
/// <param name="CheckedAt">When the list of releases was read last.</param>
/// <param name="Releases">Every other version that can be installed, the newest first, older ones included.</param>
/// <param name="ServerReachable">
/// Whether the update server answered the last look: <c>null</c> before the first one has ended, and unchanged while the next one runs. A list that came and
/// was refused is an answer; an error in the place of a list is none.
/// </param>
public sealed record UpdatesDto(
    string State,
    string Installed,
    string? Detail = null,
    UpdateReleaseDto? Release = null,
    int? Percent = null,
    DateTimeOffset? CheckedAt = null,
    IReadOnlyList<UpdateReleaseDto>? Releases = null,
    bool? ServerReachable = null);

/// <summary>Names a release.</summary>
/// <param name="Version">Its version, as the list has it.</param>
public sealed record UpdateRequest(string? Version = null);
