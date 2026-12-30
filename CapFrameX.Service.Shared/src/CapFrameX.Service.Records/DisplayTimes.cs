using CapFrameX.Data.Session.Contracts;

namespace CapFrameX.Service.Records;

/// <summary>Whether a capture says when the display showed its frames.</summary>
/// <remarks>
/// The column alone does not say it: a source without display times writes zeros, and so does a frame that was never shown. As in 1.x
/// (<c>ComparisonMetricSourceResolver</c>) one valid time is what counts, in every run.
/// </remarks>
public static class DisplayTimes
{
    /// <summary>Whether every run of a capture has display times.</summary>
    /// <param name="session">The parsed capture.</param>
    public static bool In(ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return session.Runs is { Count: > 0 } runs && runs.All(run => In(run?.CaptureData));
    }

    /// <summary>Whether a run has display times.</summary>
    /// <param name="data">Its frames.</param>
    public static bool In(ISessionCaptureData? data) =>
        data?.MsBetweenDisplayChange is { } times && times.Any(time => time > 0 && double.IsFinite(time));
}
