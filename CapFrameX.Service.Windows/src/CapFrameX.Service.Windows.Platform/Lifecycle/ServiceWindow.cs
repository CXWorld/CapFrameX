using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>
/// A window nobody sees, on a thread of its own. Windows tells a window what it does not tell a console application: that the
/// session ends, that the taskbar is there again, that somebody clicked the icon.
/// </summary>
/// <remarks>
/// <para>
/// It is a top-level window that is never shown, not a message-only one. "TaskbarCreated" and the end of the session go to all
/// top-level windows, and a message-only window is none.
/// </para>
/// <para>
/// The console's own signal for the end of the session never comes: Windows leaves it out for a process that has loaded
/// <c>user32.dll</c>, which hotkeys, the icon and the overlay do. The process may be ended as soon as the last window has answered
/// <c>WM_ENDSESSION</c>, so the answer waits for the service.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed partial class ServiceWindow : IDisposable
{
    /// <summary>The first message number the window leaves to those who use it.</summary>
    internal const uint FirstFreeMessage = 0x8000 + 0x100;

    private const uint WmDestroy = 0x0002;
    private const uint WmQueryEndSession = 0x0011;
    private const uint WmEndSession = 0x0016;
    private const uint WmWork = 0x8000 + 0x31;
    private const uint WmLeave = 0x8000 + 0x32;

    private static int _count;

    private readonly Action _sessionEnds;
    private readonly ILogger _logger;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly TaskCompletionSource<nint> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _class = $"CapFrameX.Service.{Environment.ProcessId}.{Interlocked.Increment(ref _count)}";
    private readonly WindowProcedure _procedure;
    private readonly Thread _thread;
    private volatile bool _ending;
    private int _disposed;

    /// <summary>Creates the window.</summary>
    /// <param name="sessionEnds">
    /// Called when the user logs off or the PC shuts down. Windows ends the process some time after it has returned, and five
    /// seconds after the message at the latest.
    /// </param>
    /// <param name="logger">Records the end of the session.</param>
    public ServiceWindow(Action sessionEnds, ILogger<ServiceWindow>? logger = null)
    {
        _sessionEnds = sessionEnds ?? throw new ArgumentNullException(nameof(sessionEnds));
        _logger = logger ?? NullLogger<ServiceWindow>.Instance;
        _procedure = Receive;
        _thread = new Thread(Loop) { IsBackground = true, Name = "CX Window" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        Handle = _ready.Task.GetAwaiter().GetResult();
    }

    /// <summary>The window.</summary>
    internal nint Handle { get; }

    /// <summary>Takes the messages the window itself does not know. Set and called on the window's thread.</summary>
    internal Func<uint, nuint, nint, bool>? OnMessage { get; set; }

    /// <summary>Runs something on the window's thread and waits for it.</summary>
    /// <returns>Whether it ran; not where the window is gone or its thread answers the end of the session.</returns>
    internal bool Invoke(Action action)
    {
        if (_ending || _disposed != 0)
        {
            return false;
        }

        if (Thread.CurrentThread == _thread)
        {
            action();

            return true;
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _work.Enqueue(() =>
        {
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });

        if (!PostMessage(Handle, WmWork, 0, 0))
        {
            return false;
        }

        // The session may begin to end before the thread gets to it; its thread then waits for the service, and so for us.
        while (!done.Task.Wait(TimeSpan.FromMilliseconds(100)))
        {
            if (_ending)
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        PostMessage(Handle, WmLeave, 0, 0);

        // At the end of the session the thread waits for the service, which this belongs to: the process takes it along.
        while (!_ending && !_thread.Join(TimeSpan.FromMilliseconds(100)))
        {
        }
    }

    private void Loop()
    {
        var instance = GetModuleHandle(null);

        var description = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Procedure = Marshal.GetFunctionPointerForDelegate(_procedure),
            Instance = instance,
            ClassName = Marshal.StringToHGlobalUni(_class),
        };

        try
        {
            // WS_POPUP without WS_VISIBLE and without a parent: a top-level window that is not there to be seen.
            var window = RegisterClassEx(ref description) == 0
                ? 0
                : CreateWindowEx(0, _class, "CapFrameX Service", 0x80000000, 0, 0, 0, 0, 0, 0, instance, 0);

            if (window == 0)
            {
                _ready.SetException(new Win32Exception(Marshal.GetLastPInvokeError(), "The service's window could not be created."));

                return;
            }

            _ready.SetResult(window);

            while (GetMessage(out var message, 0, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }
        finally
        {
            UnregisterClass(_class, instance);
            Marshal.FreeHGlobal(description.ClassName);
        }
    }

    private nint Receive(nint window, uint message, nuint wParam, nint lParam)
    {
        try
        {
            switch (message)
            {
                case WmWork:
                    while (_work.TryDequeue(out var work))
                    {
                        work();
                    }

                    return 0;

                case WmLeave:
                    DestroyWindow(window);

                    return 0;

                case WmDestroy:
                    PostQuitMessage(0);

                    return 0;

                case WmQueryEndSession:
                    // Nobody is held up here: somebody else may still say no, and then the service goes on.
                    return 1;

                case WmEndSession when wParam != 0:
                    _ending = true;
                    _logger.LogInformation("The session ends.");
                    _sessionEnds();

                    return 0;

                default:
                    if (OnMessage?.Invoke(message, wParam, lParam) == true)
                    {
                        return 0;
                    }

                    break;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // It must not get into the code of Windows that called this.
            _logger.LogWarning(exception, "Message 0x{Message:X} of the service's window failed.", message);
        }

        return DefWindowProc(window, message, wParam, lParam);
    }

    /// <summary>
    /// Has Windows tell this process of the end of the session before others: before the PresentMon it started, and before the
    /// console host it may run under. Both would be ended by themselves then, while the service still needs or stops them.
    /// </summary>
    public static void HearOfTheEndFirst() => SetProcessShutdownParameters(0x300, 0);

    private delegate nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public int Size;
        public uint Style;
        public nint Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public nint MenuName;
        public nint ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessShutdownParameters(uint level, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    private static partial ushort RegisterClassEx(ref WindowClass description);

    [LibraryImport("user32.dll", EntryPoint = "UnregisterClassW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterClass(string name, nint instance);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(
        uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static partial nint DefWindowProc(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out NativeMessage message, nint window, uint filterMin, uint filterMax);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(ref NativeMessage message);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(ref NativeMessage message);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int exitCode);
}
