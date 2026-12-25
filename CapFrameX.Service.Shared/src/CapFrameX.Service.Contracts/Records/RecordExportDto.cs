namespace CapFrameX.Service.Contracts.Records;

/// <summary>What to put into an archive.</summary>
/// <param name="Ids">The records the user chose. Left out: every record there is.</param>
public sealed record RecordExportRequest(IReadOnlyList<Guid>? Ids = null);
