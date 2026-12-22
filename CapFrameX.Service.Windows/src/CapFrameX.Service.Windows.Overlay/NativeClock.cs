#nullable enable

using System.Runtime.InteropServices;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The clock hook and layer stamp with. <c>Environment.TickCount64</c> is not it: since .NET 11 it leaves out the time the
/// PC was asleep.
/// </summary>
internal static class NativeClock
{
    [DllImport("kernel32.dll")]
    internal static extern ulong GetTickCount64();
}
