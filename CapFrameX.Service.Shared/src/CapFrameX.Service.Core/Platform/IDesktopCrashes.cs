namespace CapFrameX.Service.Core.Platform;

/// <summary>An end with an error of the desktop program, the one with the window.</summary>
/// <param name="At">When it ended.</param>
/// <param name="Version">Its version.</param>
/// <param name="Error">What the platform says about it.</param>
/// <param name="Log">The end of the service's log: the window has none.</param>
public sealed record DesktopCrash(DateTimeOffset At, Version? Version, string Error, string Log);

/// <summary>
/// What the platform has written down about the desktop program. It cannot say anything itself any more, and the service, which goes on without a window, does
/// not see what became of it.
/// </summary>
public interface IDesktopCrashes
{
    /// <summary>The last one after a moment; <c>null</c> where there is none, or nobody knows.</summary>
    /// <param name="moment">The moment. One of that very moment is not after it.</param>
    DesktopCrash? After(DateTimeOffset moment);
}
