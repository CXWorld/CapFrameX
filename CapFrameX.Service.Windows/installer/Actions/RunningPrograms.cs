using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CapFrameX.Setup.Actions;

/// <summary>
/// The programs of an installation that run while it is replaced or removed. They are asked to end, in the way each of them wants to be asked.
/// </summary>
internal static class RunningPrograms
{
    /// <summary>The service of 2.0.</summary>
    public const string Service = "CapFrameX.Service.Windows.exe";

    /// <summary>What runs out of some folders.</summary>
    /// <param name="folders">The folders.</param>
    /// <returns>To be disposed of. This process is never among them.</returns>
    public static IReadOnlyList<Process> Of(IReadOnlyList<string> folders)
    {
        var own = Process.GetCurrentProcess().Id;
        var found = new List<Process>();

        foreach (var process in Process.GetProcesses())
        {
            if (process.Id != own && PathOf(process.Id) is { } path && folders.Any(folder => Folders.IsWithin(path, folder)))
            {
                found.Add(process);
            }
            else
            {
                process.Dispose();
            }
        }

        return found;
    }

    /// <summary>
    /// Asks the service of 2.0 to end. Its window goes with it.
    /// </summary>
    /// <remarks>
    /// By its API, as "Exit" in its menu does: a running capture is written, and the overlay leaves the game. To end its task would not end
    /// the service.
    /// </remarks>
    /// <param name="runtimeFolder">Where a running service leaves its port and its token.</param>
    /// <param name="log">Hears what came of it; never the token.</param>
    public static void AskService(string runtimeFolder, Action<string> log)
    {
        try
        {
            var port = int.Parse(File.ReadAllText(Path.Combine(runtimeFolder, "service.port")).Trim(), NumberStyles.None, CultureInfo.InvariantCulture);
            var request = (HttpWebRequest)WebRequest.Create(new UriBuilder("http", "127.0.0.1", port, "api/app/shutdown").Uri);
            request.Method = "POST";
            request.ContentLength = 0;
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            request.Timeout = 5000;
            request.Headers["X-CapFrameX-Token"] = File.ReadAllText(Path.Combine(runtimeFolder, "service.token")).Trim();

            using var answer = (HttpWebResponse)request.GetResponse();
            log($"The service was asked to end and answered {(int)answer.StatusCode}.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or WebException or FormatException or OverflowException or ArgumentException)
        {
            log($"The service could not be asked to end: {exception.Message}");
        }
    }

    /// <summary>
    /// Asks the windows of a program to close, hidden ones as well: 1.x hides its window while it is only an icon.
    /// </summary>
    public static void AskWindows(Process process)
    {
        var windows = new List<IntPtr>();

        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);

            // Not the helpers of a framework, which have no title and would take their program down with them in the wrong order.
            if (owner == process.Id && GetWindow(window, Owner) == IntPtr.Zero && GetWindowTextLength(window) > 0)
            {
                windows.Add(window);
            }

            return true;
        }, IntPtr.Zero);

        foreach (var window in windows)
        {
            PostMessage(window, Close, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Waits until programs have ended.</summary>
    /// <returns>Those that have not.</returns>
    public static IReadOnlyList<Process> StillThere(IReadOnlyList<Process> programs, TimeSpan patience)
    {
        var until = Stopwatch.StartNew();

        while (programs.Any(program => !HasEnded(program)) && until.Elapsed < patience)
        {
            Thread.Sleep(100);
        }

        return programs.Where(program => !HasEnded(program)).ToList();
    }

    /// <summary>Ends programs without asking.</summary>
    public static void End(IReadOnlyList<Process> programs, Action<string> log)
    {
        foreach (var program in programs)
        {
            try
            {
                log($"Ending '{program.ProcessName}' ({program.Id}), which did not end when it was asked.");
                program.Kill();
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                log($"It could not be ended: {exception.Message}");
            }
        }
    }

    /// <summary>The file a process runs; <c>null</c> where Windows does not say.</summary>
    public static string? PathOf(int process)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, process);

        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;

            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool HasEnded(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Win32Exception)
        {
            // Of somebody with more rights: then by whether it is still found.
            return PathOf(process.Id) is null;
        }
    }

    private const int QueryLimitedInformation = 0x1000;
    private const uint Close = 0x0010;
    private const uint Owner = 4;

    private delegate bool WindowSeen(IntPtr window, IntPtr parameter);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int process);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowSeen seen, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr window, out int process);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint which);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
}
