#nullable enable

using System;
using System.IO;
using System.Threading;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The CapFrameX 1.x application beside this service. Both reach the game by the same names, which exist once per PC, so only
/// one of them may draw an overlay, and 1.x knows nothing of the service.
/// </summary>
internal static class LegacyApplication
{
    /// <summary>The mutex by which 1.x finds out that it runs already (<c>App.OnStartup</c>).</summary>
    internal const string MutexName = "CapFrameX";

    /// <summary>What to say while it runs.</summary>
    internal const string Reason = "CapFrameX 1.x is running, and its overlay uses the same way into the game. Close it to use this one.";

    /// <summary>Whether it runs in this user's session.</summary>
    /// <remarks>It lets go of the mutex early when it ends, a moment before its overlay is gone.</remarks>
    public static bool IsRunning(string mutexName = MutexName)
    {
        try
        {
            if (!Mutex.TryOpenExisting(mutexName, out var mutex))
            {
                return false;
            }

            mutex.Dispose();

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // it is there, and belongs to a process with more rights than this one
        }
        catch (IOException)
        {
            return false;
        }
    }
}
