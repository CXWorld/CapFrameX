namespace CapFrameX.Service.Application.Capture;

/// <summary>A record writer that writes nothing, for a host that registered none.</summary>
public sealed class NoCaptureRecordWriter : ICaptureRecordWriter
{
    /// <inheritdoc />
    public Task<string?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(null);
}
