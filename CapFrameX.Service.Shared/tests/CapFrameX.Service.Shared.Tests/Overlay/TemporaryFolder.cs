using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>A configuration directory that goes with the test.</summary>
internal sealed class TemporaryFolder : IAppPaths, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-overlay-" + Guid.NewGuid().ToString("N"));

    public string ConfigurationDirectory => Path.Combine(_root, "Configuration");

    public string DataDirectory => _root;

    public string CaptureDirectory => Path.Combine(_root, "Captures");

    public string LogDirectory => Path.Combine(_root, "Logs");

    public string RuntimeDirectory => Path.Combine(_root, "run");

    public bool IsPortable => true;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Never created, or a temp folder that outlives the run.
        }
    }
}
