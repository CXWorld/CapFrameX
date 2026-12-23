using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Capture;

/// <summary>What a finished capture asks to be written.</summary>
/// <param name="ProcessName">The executable it recorded, without extension.</param>
/// <param name="GameName">The game's name, when CapFrameX knows one.</param>
/// <param name="Runs">The runs: one for a capture, several for an aggregated history.</param>
/// <param name="CapturedAt">When the (last) run was recorded.</param>
/// <param name="Comment">A comment for the record, if any.</param>
/// <param name="System">
/// The machine the record describes - processor, graphics card, memory, driver and the like - when
/// the runs come from records that already say it, as an aggregate of saved captures does; else
/// <paramref name="Machine"/> fills them.
/// </param>
/// <param name="Machine">The PC the runs were captured on, for a new capture; what nobody could say stays empty.</param>
public sealed record CaptureRecordRequest(
    string ProcessName,
    string? GameName,
    IReadOnlyList<ISessionRun> Runs,
    DateTimeOffset CapturedAt,
    string? Comment = null,
    ISessionInfo? System = null,
    SystemDescription? Machine = null);

/// <summary>Writes a finished capture as a record the library and CapFrameX 1.x read.</summary>
public interface ICaptureRecordWriter
{
    /// <summary>Writes the record.</summary>
    /// <param name="request">What to write.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The file it was written to, or <c>null</c> where nothing was written.</returns>
    Task<string?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default);
}
