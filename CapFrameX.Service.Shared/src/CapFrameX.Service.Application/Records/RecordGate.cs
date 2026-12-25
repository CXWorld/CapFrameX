namespace CapFrameX.Service.Application.Records;

/// <summary>
/// One at a time for whoever changes which records there are: the folder scan, the import, and the user's edits and deletions.
/// </summary>
/// <remarks>
/// On the first start of 2.0 the scan and the import go through the same thousand files together. Each first asks whether a capture is
/// there and then adds it, and between the two the other one could. It is held for one record at a time and never while a capture is
/// read or computed, so nobody waits long for it.
/// </remarks>
public sealed class RecordGate
{
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Waits for the turn; to be disposed of at its end.</summary>
    /// <param name="cancellationToken">Gives up waiting.</param>
    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken);

        return new Turn(_one);
    }

    private sealed class Turn(SemaphoreSlim one) : IDisposable
    {
        private SemaphoreSlim? _one = one;

        public void Dispose() => Interlocked.Exchange(ref _one, null)?.Release();
    }
}
