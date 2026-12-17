namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>
/// The NVAPI loader of a source that is not looking at the machine it runs on: it loads nothing.
/// </summary>
internal sealed class AbsentNvapiLoader : INvapiLoader
{
    /// <inheritdoc />
    public INvapiLibrary? TryLoad(out string? failure)
    {
        failure = $"{NativeNvapiLoader.LibraryName} is not loaded for a file system that is not this machine's";
        return null;
    }
}
