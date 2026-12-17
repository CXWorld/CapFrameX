namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>
/// The loader of a source that is not looking at the machine it runs on: it loads nothing.
/// </summary>
internal sealed class AbsentNvmlLoader : INvmlLoader
{
    /// <inheritdoc />
    public INvmlLibrary? TryLoad(out string? failure)
    {
        failure = $"{NativeNvmlLoader.LibraryName} is not loaded for a file system that is not this machine's";
        return null;
    }
}
