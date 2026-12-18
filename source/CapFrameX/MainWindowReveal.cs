using Serilog;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CapFrameX
{
    /// <summary>
    /// Shows the main window behind the splash screen and lets it appear only once it is drawn. It
    /// used to be shown minimized and restored after the startup: a minimized window is never drawn,
    /// so Windows animated it out of the taskbar empty and black before its first frame came. Now it
    /// is shown in its final state, cloaked by DWM, which still lets WPF draw it.
    /// </summary>
    public static class MainWindowReveal
    {
        public static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromSeconds(3);

        /// <summary>
        /// A startup that fails after <see cref="ShowCloaked(Window, WindowState)"/> never reaches
        /// <see cref="RevealWhenRendered(Window, Action)"/>; without this the app kept running with an
        /// invisible window and its single instance. The reveal normally follows within a second.
        /// </summary>
        public static readonly TimeSpan RevealFailsafe = TimeSpan.FromSeconds(15);

        private const int DWMWA_CLOAK = 13;

        private static readonly ConditionalWeakTable<Window, RevealState> States = new ConditionalWeakTable<Window, RevealState>();

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>
        /// Shows <paramref name="window"/> in <paramref name="state"/> without letting it appear;
        /// <see cref="RevealWhenRendered(Window, Action)"/> lets it appear. A window without a saved
        /// position is centered.
        /// </summary>
        public static void ShowCloaked(Window window, WindowState state)
            => ShowCloaked(window, state, RevealFailsafe);

        public static void ShowCloaked(Window window, WindowState state, TimeSpan failsafe)
        {
            if (double.IsNaN(window.Left) || double.IsNaN(window.Top))
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var revealState = new RevealState(window);
            States.AddOrUpdate(window, revealState);
            window.ContentRendered += revealState.OnContentRendered;
            revealState.Failsafe = new DispatcherTimer(failsafe, DispatcherPriority.Normal, (s, e) =>
            {
                Log.Logger.Warning("The main window was not revealed within {Failsafe}; it appears now.", failsafe);
                revealState.Reveal();
            }, window.Dispatcher);

            IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
            if (!SetCloak(hwnd, true))
                Log.Logger.Warning("The main window could not be cloaked; it appears before its first frame.");

            window.WindowState = state;
            window.Show();
        }

        /// <summary>
        /// Lets a window shown by <see cref="ShowCloaked"/> appear with its first frame, or at once if
        /// it was drawn already, and then calls <paramref name="revealed"/>. A window that draws
        /// nothing within <see cref="FirstFrameTimeout"/> appears anyway.
        /// </summary>
        public static void RevealWhenRendered(Window window, Action revealed)
            => RevealWhenRendered(window, revealed, FirstFrameTimeout);

        public static void RevealWhenRendered(Window window, Action revealed, TimeSpan timeout)
        {
            if (!States.TryGetValue(window, out var state))
            {
                revealed();
                return;
            }

            state.Revealed = revealed;
            // A minimized window draws nothing: there is no frame to wait for.
            if (state.Rendered || window.WindowState == WindowState.Minimized)
            {
                state.Reveal();
                return;
            }

            state.Timer = new DispatcherTimer(timeout, DispatcherPriority.Normal, (s, e) =>
            {
                Log.Logger.Warning("The main window drew no frame within {Timeout}; it appears anyway.", timeout);
                state.Reveal();
            }, window.Dispatcher);
        }

        private static bool SetCloak(IntPtr hwnd, bool cloak)
        {
            int value = cloak ? 1 : 0;
            return DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int)) == 0;
        }

        private sealed class RevealState
        {
            private readonly Window _window;

            public RevealState(Window window) => _window = window;

            public bool Rendered { get; private set; }

            public Action Revealed { get; set; }

            public DispatcherTimer Timer { get; set; }

            public DispatcherTimer Failsafe { get; set; }

            public void OnContentRendered(object sender, EventArgs e)
            {
                Rendered = true;
                if (Revealed != null)
                    Reveal();
            }

            public void Reveal()
            {
                Timer?.Stop();
                Failsafe?.Stop();
                _window.ContentRendered -= OnContentRendered;
                States.Remove(_window);
                SetCloak(new WindowInteropHelper(_window).Handle, false);

                Action revealed = Revealed;
                Revealed = null;
                revealed?.Invoke();
            }
        }
    }
}
