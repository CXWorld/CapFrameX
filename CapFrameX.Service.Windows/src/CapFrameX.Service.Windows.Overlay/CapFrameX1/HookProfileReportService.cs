namespace CapFrameX.OSD.Integration;

/// <summary>
/// In place of 1.9's upload of what a game taught the hook: 2.0 uploads none. The manager gets no instance of it and only
/// names its members, so that its file compiles as it is.
/// </summary>
public sealed class HookProfileReportService
{
    private HookProfileReportService()
    {
    }

    internal bool IsEnabled => false;

    internal static object Profile(params object[] profile) => null;

    internal void Begin(params object[] report) { }

    internal void End(params object[] report) { }

    internal void Action(params object[] report) { }

    internal void Injection(params object[] report) { }

    internal void Observe(params object[] report) { }

    internal void ObserveHost(params object[] report) { }

    internal void ObserveVulkan(params object[] report) { }

    internal void ProfileOutcome(params object[] report) { }
}
