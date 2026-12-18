using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The main window used to be shown minimized while the splash screen was up and restored
    /// afterwards. A minimized window is never drawn, so the restore animated an empty, black window
    /// out of the taskbar before the first frame came (about 100 ms, 150 ms on a first start in the
    /// light theme). Now it is shown in its final state but cloaked, and appears with its first frame.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class MainWindowRevealTest
    {
        private const int DWMWA_CLOAKED = 14;

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

        [TestMethod]
        public void TheWindowIsShownInItsFinalStateButCloaked()
        {
            var window = NewWindow();
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Normal);

                Assert.IsTrue(window.IsVisible);
                Assert.AreEqual(WindowState.Normal, window.WindowState);
                Assert.IsTrue(IsCloaked(window));
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void AMaximizedWindowIsShownMaximizedButCloaked()
        {
            var window = NewWindow();
            // WPF shows a maximized window only activated.
            window.ShowActivated = true;
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Maximized);

                Assert.AreEqual(WindowState.Maximized, window.WindowState);
                Assert.IsTrue(IsCloaked(window));
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void TheWindowAppearsWithItsFirstFrame()
        {
            var window = NewWindow();
            try
            {
                bool rendered = false;
                window.ContentRendered += (s, e) => rendered = true;
                MainWindowReveal.ShowCloaked(window, WindowState.Normal);

                int reveals = 0;
                bool renderedAtReveal = false;
                MainWindowReveal.RevealWhenRendered(window, () =>
                {
                    reveals++;
                    renderedAtReveal = rendered;
                });

                Assert.AreEqual(0, reveals);
                Assert.IsTrue(IsCloaked(window));

                PumpUntil(() => reveals > 0, TimeSpan.FromSeconds(5));

                Assert.AreEqual(1, reveals);
                Assert.IsTrue(renderedAtReveal);
                Assert.IsFalse(IsCloaked(window));
                Assert.AreEqual(WindowState.Normal, window.WindowState);

                Pump(TimeSpan.FromMilliseconds(300));
                Assert.AreEqual(1, reveals);
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void AWindowThatAlreadyRenderedAppearsAtOnce()
        {
            var window = NewWindow();
            try
            {
                bool rendered = false;
                window.ContentRendered += (s, e) => rendered = true;
                MainWindowReveal.ShowCloaked(window, WindowState.Normal);
                PumpUntil(() => rendered, TimeSpan.FromSeconds(5));
                Assert.IsTrue(IsCloaked(window));

                int reveals = 0;
                MainWindowReveal.RevealWhenRendered(window, () => reveals++);

                Assert.AreEqual(1, reveals);
                Assert.IsFalse(IsCloaked(window));
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void AWindowWithoutAFrameAppearsAfterTheTimeout()
        {
            var window = NewWindow();
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Normal);
                // A hidden window draws nothing, so its first frame never comes.
                window.Hide();

                int reveals = 0;
                MainWindowReveal.RevealWhenRendered(window, () => reveals++, TimeSpan.FromMilliseconds(200));
                Assert.AreEqual(0, reveals);

                PumpUntil(() => reveals > 0, TimeSpan.FromSeconds(5));

                Assert.AreEqual(1, reveals);
                Assert.IsFalse(IsCloaked(window));
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void AWindowSavedMinimizedAppearsAtOnce()
        {
            var window = NewWindow();
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Minimized);

                int reveals = 0;
                MainWindowReveal.RevealWhenRendered(window, () => reveals++);

                Assert.AreEqual(1, reveals);
                Assert.IsFalse(IsCloaked(window));
                Assert.AreEqual(WindowState.Minimized, window.WindowState);
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void AWindowNobodyRevealsAppearsAfterTheFailsafe()
        {
            // A startup that fails after the window was shown never reaches RevealWhenRendered; the
            // window must not stay invisible while the app keeps running and holds the single instance.
            var window = NewWindow();
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Normal, TimeSpan.FromMilliseconds(300));
                Assert.IsTrue(IsCloaked(window));

                PumpUntil(() => !IsCloaked(window), TimeSpan.FromSeconds(5));

                Assert.IsFalse(IsCloaked(window));
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void ARevealAfterTheFailsafeStillCallsBack()
        {
            var window = NewWindow();
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Normal, TimeSpan.FromMilliseconds(100));
                PumpUntil(() => !IsCloaked(window), TimeSpan.FromSeconds(5));

                int reveals = 0;
                MainWindowReveal.RevealWhenRendered(window, () => reveals++);

                Assert.AreEqual(1, reveals, "The splash still closes.");
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void AWindowWithoutASavedPositionIsCentered()
        {
            var window = NewWindow();
            window.Left = double.NaN;
            window.Top = double.NaN;
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Normal);

                Assert.AreEqual(WindowStartupLocation.CenterScreen, window.WindowStartupLocation);
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void AWindowWithASavedPositionKeepsIt()
        {
            var window = NewWindow();
            try
            {
                MainWindowReveal.ShowCloaked(window, WindowState.Normal);

                Assert.AreEqual(WindowStartupLocation.Manual, window.WindowStartupLocation);
                Assert.AreEqual(120, window.Left);
                Assert.AreEqual(140, window.Top);
            }
            finally
            {
                window.Close();
            }
        }

        private static Window NewWindow() => new Window
        {
            Width = 400,
            Height = 300,
            Left = 120,
            Top = 140,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = new TextBlock { Text = "CapFrameX" }
        };

        private static bool IsCloaked(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            Assert.AreNotEqual(IntPtr.Zero, hwnd);
            Assert.AreEqual(0, DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)));
            return cloaked != 0;
        }

        private static void PumpUntil(Func<bool> condition, TimeSpan timeout)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.Elapsed < timeout)
                Pump(TimeSpan.FromMilliseconds(10));
        }

        private static void Pump(TimeSpan duration)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
