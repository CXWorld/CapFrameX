using CapFrameX.Service.Windows.Overlay.Rtss;

namespace CapFrameX.Service.Windows.Overlay.Tests.Rtss;

/// <summary>RTSS as a test wants it to be on this PC. Nothing is started.</summary>
internal sealed class FakeRtssServer
{
    public RtssInstallation? Installed { get; set; } = new(@"C:\Program Files (x86)\RTSS\RTSS.exe", new Version(7, 3, 7));

    public bool Runs { get; set; } = true;

    public string? Other { get; set; }

    public bool HasVulkan { get; set; }

    public string? Background { get; set; }

    public Exception? Fails { get; set; }

    public List<string> Started { get; } = [];

    public RtssServer Server => new(() => Installed, () => Runs, _ => Other, program =>
    {
        if (Fails is { } exception)
        {
            throw exception;
        }

        lock (Started)
        {
            Started.Add(program);
        }
    }, _ => HasVulkan, _ => Background);
}
