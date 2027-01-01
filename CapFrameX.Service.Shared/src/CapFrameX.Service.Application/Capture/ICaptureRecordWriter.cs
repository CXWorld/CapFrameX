using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Capture;

/// <summary>What a finished capture asks to be stored.</summary>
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
/// <param name="GraphicsApi">What the game drew with, as its frames say it ("DXGI", "Vulkan", "D3D12 (vkd3d)"); <c>null</c> where they do not.</param>
/// <param name="PresentationMode">
/// How its frames were presented where the record format has no number for it: Vulkan's modes ("FIFO"). Else <c>null</c>, and the runs say it.
/// </param>
public sealed record CaptureRecordRequest(
    string ProcessName,
    string? GameName,
    IReadOnlyList<ISessionRun> Runs,
    DateTimeOffset CapturedAt,
    string? Comment = null,
    ISessionInfo? System = null,
    SystemDescription? Machine = null,
    string? GraphicsApi = null,
    string? PresentationMode = null);

/// <summary>Where a finished capture is now.</summary>
/// <param name="RecordId">The record that holds it; <c>null</c> where the database did not take it.</param>
/// <param name="FilePath">The file it was written to instead, in the capture folder. The next scan finds it there.</param>
/// <param name="Problem">Why it is a file, in a sentence for the user.</param>
public sealed record StoredCapture(Guid? RecordId, string? FilePath = null, string? Problem = null);

/// <summary>Stores a finished capture as a record of the library.</summary>
public interface ICaptureRecordWriter
{
    /// <summary>Stores it.</summary>
    /// <param name="request">What to store.</param>
    /// <param name="cancellationToken">Gives up, and nothing is stored.</param>
    /// <returns>Where it is, or <c>null</c> where there was nothing to store.</returns>
    Task<StoredCapture?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default);
}
