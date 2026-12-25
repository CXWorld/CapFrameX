namespace CapFrameX.Service.Application.Capture;

/// <summary>A record writer that stores nothing, for a host that registered none.</summary>
public sealed class NoCaptureRecordWriter : ICaptureRecordWriter
{
    /// <inheritdoc />
    public Task<StoredCapture?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult<StoredCapture?>(null);
}
