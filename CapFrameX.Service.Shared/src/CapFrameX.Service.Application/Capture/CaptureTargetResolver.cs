using System.Globalization;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Application.Capture;

/// <summary>One listed process as the automatic target selection sees it.</summary>
/// <param name="Name">Its executable name.</param>
/// <param name="ProcessId">Its process id.</param>
public sealed record CaptureTargetCandidate(string Name, int ProcessId)
{
    /// <summary>What the frame source counted of it; <c>null</c> when it measured nothing.</summary>
    public ProcessActivity? Activity { get; init; }

    /// <summary>
    /// Seconds since it owned the foreground window; <c>null</c> when it never did while listed, or
    /// where nothing tells the service which window is in front.
    /// </summary>
    public double? SecondsSinceForeground { get; init; }

    /// <summary>Whether it owns the foreground window at a capture request.</summary>
    public bool IsForegroundNow { get; init; }

    /// <summary>Whether CapFrameX knows it as a game (<see cref="ProcessCatalog"/>).</summary>
    public bool IsKnownGame { get; init; }

    /// <summary>Whether its executable lies in a game library (<see cref="CaptureTargetResolver.IsGameLibraryPath"/>).</summary>
    public bool IsInGameLibrary { get; init; }
}

/// <summary>Which rule chose the target.</summary>
public enum CaptureTargetReason
{
    /// <summary>Nothing is listed.</summary>
    NoCandidate,

    /// <summary>One process is listed.</summary>
    OnlyCandidate,

    /// <summary>A capture request took the process in the foreground.</summary>
    ForegroundAtCapture,

    /// <summary>It keeps the GPU far busier than every other.</summary>
    GpuDominant,

    /// <summary>It was the target before.</summary>
    PreviousTarget,

    /// <summary>It owned the foreground window last.</summary>
    LastForeground,

    /// <summary>It is the only one that presented lately.</summary>
    OnlyActive,

    /// <summary>It is the only known game.</summary>
    KnownGame,

    /// <summary>It is the only one that presents like a game.</summary>
    PresentsLikeAGame,

    /// <summary>All candidates run the same executable.</summary>
    SameExecutable,

    /// <summary>No rule tells them apart; the user has to choose.</summary>
    Ambiguous,
}

/// <summary>The outcome of the selection.</summary>
/// <param name="Target">The chosen process; <c>null</c> when nothing is listed or no rule decides.</param>
/// <param name="Reason">Which rule decided.</param>
/// <param name="Detail">Why, for the log and the view.</param>
public sealed record CaptureTargetResolution(CaptureTargetCandidate? Target, CaptureTargetReason Reason, string Detail);

/// <summary>
/// Chooses the capture target among several presenting processes, as CapFrameX 1.x does
/// (<c>CapFrameX.Data/CaptureTarget/CaptureTargetResolver</c>, ported rule for rule).
/// </summary>
/// <remarks>
/// The rules apply in order and the first that names exactly one process decides; none decides
/// when nothing tells the processes apart, for example two games at once. A process the user pinned
/// is not part of it: it always wins.
/// <list type="number">
/// <item>A capture request takes the process in the foreground, unless it is idle.</item>
/// <item>A process that keeps the GPU busy far longer than every other one.</item>
/// <item>The previous target, while it is listed: a paused or minimized game keeps it.</item>
/// <item>The process that owned the foreground window last, unless idle.</item>
/// <item>The only process that presented during the last seconds.</item>
/// <item>The only known game: a game name in the process list, or a game library folder.</item>
/// <item>The only process that presents like a game: hardware present modes, generated frames.</item>
/// <item>Processes of one executable: the first.</item>
/// </list>
/// The thresholds are 1.x's, which it calls preliminary.
/// </remarks>
public static class CaptureTargetResolver
{
    /// <summary>A process that presented within this many seconds is active.</summary>
    public const int ActiveIdleSeconds = 2;

    /// <summary>Minimum GPU busy share of a dominant process.</summary>
    public const double MinimumDominantGpuShare = 0.10;

    /// <summary>A dominant process keeps the GPU busy at least this many times as long as any other.</summary>
    public const double GpuDominanceRatio = 3.0;

    // Libraries of the stores, with the separator written as a backslash: a path is compared with
    // its slashes turned into backslashes, so the same entries match Linux paths (Steam under
    // ~/.steam/steam/steamapps/common/) too. A launcher that lives inside one is excluded explicitly.
    private static readonly string[] GameLibraryFolders =
    [
        @"\steamapps\common\",
        @"\Epic Games\",
        @"\GOG Galaxy\Games\",
        @"\GOG Games\",
        @"\XboxGames\",
        @"\Ubisoft Game Launcher\games\",
        @"\EA Games\",
        @"\Origin Games\",
        @"\Amazon Games\Library\",
    ];

    private static readonly string[] LauncherFolders = [@"\Epic Games\Launcher\"];

    /// <summary>Chooses the target.</summary>
    /// <param name="candidates">The listed processes, ignored ones left out.</param>
    /// <param name="previousTargetProcessId">The target before; 0 without one.</param>
    /// <param name="captureRequest">Whether a capture was just asked for.</param>
    public static CaptureTargetResolution Resolve(
        IReadOnlyList<CaptureTargetCandidate> candidates,
        int previousTargetProcessId,
        bool captureRequest)
    {
        if (candidates is null || candidates.Count == 0)
        {
            return new CaptureTargetResolution(null, CaptureTargetReason.NoCandidate, "no process listed");
        }

        if (candidates.Count == 1)
        {
            return new CaptureTargetResolution(candidates[0], CaptureTargetReason.OnlyCandidate, "only listed process");
        }

        if (captureRequest && Single(candidates.Where(c => c.IsForegroundNow && !IsKnownIdle(c))) is { } foreground)
        {
            return new CaptureTargetResolution(foreground, CaptureTargetReason.ForegroundAtCapture, "in the foreground at the capture request");
        }

        if (FindGpuDominant(candidates, out var dominanceDetail) is { } dominant)
        {
            return new CaptureTargetResolution(dominant, CaptureTargetReason.GpuDominant, dominanceDetail);
        }

        if (previousTargetProcessId != 0 && candidates.FirstOrDefault(c => c.ProcessId == previousTargetProcessId) is { } previous)
        {
            return new CaptureTargetResolution(previous, CaptureTargetReason.PreviousTarget, "previous target");
        }

        var lastForeground = candidates
            .Where(c => c.SecondsSinceForeground.HasValue && !IsKnownIdle(c))
            .OrderBy(c => c.SecondsSinceForeground!.Value)
            .FirstOrDefault();

        if (lastForeground is not null)
        {
            return new CaptureTargetResolution(
                lastForeground,
                CaptureTargetReason.LastForeground,
                $"in the foreground {FormatSeconds(lastForeground.SecondsSinceForeground!.Value)} ago");
        }

        // A process that stopped presenting is no target while another one presents. Without
        // statistics for every candidate the rule cannot tell.
        IReadOnlyList<CaptureTargetCandidate> pool = candidates;

        if (candidates.All(c => c.Activity is not null))
        {
            var active = candidates.Where(IsActive).ToList();

            if (active.Count == 1)
            {
                return new CaptureTargetResolution(
                    active[0], CaptureTargetReason.OnlyActive, $"only process that presented within {ActiveIdleSeconds} s");
            }

            if (active.Count > 1)
            {
                pool = active;
            }
        }

        if (Single(pool.Where(c => c.IsKnownGame || c.IsInGameLibrary)) is { } knownGame)
        {
            return new CaptureTargetResolution(
                knownGame,
                CaptureTargetReason.KnownGame,
                knownGame.IsKnownGame ? "only known game" : "only process in a game library");
        }

        if (Single(pool.Where(PresentsLikeAGame)) is { } gameLike)
        {
            return new CaptureTargetResolution(
                gameLike,
                CaptureTargetReason.PresentsLikeAGame,
                $"only process that presents like a game ({DescribePresentation(gameLike.Activity!)})");
        }

        if (pool.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
        {
            return new CaptureTargetResolution(pool[0], CaptureTargetReason.SameExecutable, "all candidates run the same executable");
        }

        return new CaptureTargetResolution(null, CaptureTargetReason.Ambiguous, "no rule tells the processes apart");
    }

    /// <summary>
    /// Whether an executable lies in a game library of Steam, Epic, GOG, Xbox, Ubisoft, EA or
    /// Amazon. The Microsoft Store folder (WindowsApps) is no such library: it also holds apps that
    /// present, like media players.
    /// </summary>
    /// <param name="imagePath">The executable's full path.</param>
    public static bool IsGameLibraryPath(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return false;
        }

        var path = imagePath.Replace('/', '\\');

        return GameLibraryFolders.Any(folder => path.Contains(folder, StringComparison.OrdinalIgnoreCase))
               && !LauncherFolders.Any(folder => path.Contains(folder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Independent flip and exclusive fullscreen ("Hardware: ...") present without the compositor,
    /// as games do. Browsers and tools are composed, except in fullscreen.
    /// </summary>
    /// <param name="presentMode">A present mode as the source names it.</param>
    public static bool IsHardwarePresentMode(string? presentMode) =>
        presentMode is not null && presentMode.StartsWith("Hardware", StringComparison.Ordinal);

    /// <summary>What the rules saw of one candidate, for the log.</summary>
    /// <param name="candidate">The candidate.</param>
    public static string Describe(CaptureTargetCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        var parts = new List<string>();

        if (candidate.Activity is not { } activity)
        {
            parts.Add("no statistics");
        }
        else
        {
            parts.Add(activity.PresentsPerSecond.ToString("0.#", CultureInfo.InvariantCulture) + " presents/s");
            parts.Add("GPU " + (activity.GpuBusyShare is { } share ? FormatPercent(share) : "n/a"));
            parts.Add("idle " + activity.IdleSeconds.ToString(CultureInfo.InvariantCulture) + " s");
            parts.Add(DescribePresentation(activity));
        }

        if (candidate.SecondsSinceForeground is { } seconds)
        {
            parts.Add("foreground " + FormatSeconds(seconds) + " ago");
        }

        if (candidate.IsForegroundNow)
        {
            parts.Add("foreground now");
        }

        if (candidate.IsKnownGame)
        {
            parts.Add("known game");
        }

        if (candidate.IsInGameLibrary)
        {
            parts.Add("game library");
        }

        return $"'{candidate.Name}' (PID {candidate.ProcessId}): {string.Join(", ", parts)}";
    }

    private static CaptureTargetCandidate? FindGpuDominant(IReadOnlyList<CaptureTargetCandidate> candidates, out string detail)
    {
        detail = string.Empty;

        // An unmeasured candidate may be the game that has just started.
        if (candidates.Any(c => c.Activity?.GpuBusyShare is null))
        {
            return null;
        }

        var ordered = candidates.OrderByDescending(c => c.Activity!.GpuBusyShare!.Value).ToList();
        var top = ordered[0].Activity!.GpuBusyShare!.Value;
        var second = ordered[1].Activity!.GpuBusyShare!.Value;

        if (top < MinimumDominantGpuShare || top < GpuDominanceRatio * second)
        {
            return null;
        }

        detail = $"GPU busy {FormatPercent(top)}, next '{ordered[1].Name}' {FormatPercent(second)}";

        return ordered[0];
    }

    private static bool PresentsLikeAGame(CaptureTargetCandidate candidate) =>
        candidate.Activity is { } activity && (activity.HasGeneratedFrames || IsHardwarePresentMode(activity.PresentMode));

    private static bool IsActive(CaptureTargetCandidate candidate) =>
        candidate.Activity is { } activity && activity.IdleSeconds <= ActiveIdleSeconds;

    private static bool IsKnownIdle(CaptureTargetCandidate candidate) =>
        candidate.Activity is { } activity && activity.IdleSeconds > ActiveIdleSeconds;

    private static CaptureTargetCandidate? Single(IEnumerable<CaptureTargetCandidate> candidates)
    {
        CaptureTargetCandidate? single = null;

        foreach (var candidate in candidates)
        {
            if (single is not null)
            {
                return null;
            }

            single = candidate;
        }

        return single;
    }

    private static string DescribePresentation(ProcessActivity activity)
    {
        var mode = string.IsNullOrEmpty(activity.PresentMode) ? "present mode unknown" : activity.PresentMode;

        return activity.HasGeneratedFrames ? mode + ", generated frames" : mode;
    }

    private static string FormatPercent(double share) => (share * 100).ToString("0.#", CultureInfo.InvariantCulture) + " %";

    private static string FormatSeconds(double seconds) => seconds.ToString("0", CultureInfo.InvariantCulture) + " s";
}
