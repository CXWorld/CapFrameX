using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace CapFrameX
{
    /// <summary>
    /// Lets a second start ask the running CapFrameX to show its main window. Looked up from outside,
    /// the main window is not found in the tray, and the overlay window is taken for it.
    /// </summary>
    public sealed class InstanceActivation : IDisposable
    {
        private const int ASFW_ANY = -1;

        private readonly EventWaitHandle _requested;
        private RegisteredWaitHandle _registration;

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);

        /// <summary>
        /// Requests are kept from here on and answered once <see cref="Listen"/> was called.
        /// </summary>
        public InstanceActivation(string name)
            => _requested = new EventWaitHandle(false, EventResetMode.AutoReset, name);

        /// <summary>
        /// Calls <paramref name="requested"/> on a thread pool thread for every request.
        /// </summary>
        public void Listen(Action requested)
            => _registration = ThreadPool.RegisterWaitForSingleObject(_requested, (_, _) => requested(), null, Timeout.Infinite, false);

        /// <summary>
        /// False when no running CapFrameX takes requests under this name.
        /// </summary>
        public static bool RequestFromRunningInstance(string name)
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var requested))
                return false;

            using (requested)
            {
                // Windows lets only the program the user just started put a window in front.
                AllowSetForegroundWindow(ASFW_ANY);
                return requested.Set();
            }
        }

        public void Dispose()
        {
            // The registration keeps the event alive until it has ended.
            using var unregistered = new ManualResetEvent(false);
            if (_registration?.Unregister(unregistered) == true)
                unregistered.WaitOne();
            _requested.Dispose();
        }
    }
}
