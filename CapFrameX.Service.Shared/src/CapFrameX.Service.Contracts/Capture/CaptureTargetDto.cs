namespace CapFrameX.Service.Contracts.Capture;

/// <summary>The process a capture records, and why that one.</summary>
/// <param name="ProcessId">Its process id.</param>
/// <param name="ProcessName">Its executable name, without extension.</param>
/// <param name="Pinned">Whether the user chose it; otherwise the service did.</param>
/// <param name="Reason">
/// Why it is the target, as a key: <c>pinned</c>, or a rule of the automatic selection
/// (<c>onlyCandidate</c>, <c>gpuDominant</c>, <c>previousTarget</c>, <c>onlyActive</c>, <c>knownGame</c>, ...).
/// </param>
/// <param name="Detail">What the rule saw, in words.</param>
/// <param name="Candidates">How many processes it was chosen from.</param>
public sealed record CaptureTargetDto(
    int ProcessId,
    string ProcessName,
    bool Pinned,
    string Reason,
    string? Detail,
    int Candidates);

/// <summary>Pins a process as the target.</summary>
/// <param name="ProcessId">One of the listed processes.</param>
public sealed record CaptureTargetRequest(int ProcessId);
