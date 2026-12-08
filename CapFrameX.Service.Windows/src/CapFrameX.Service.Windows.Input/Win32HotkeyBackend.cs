using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Input;

/// <summary>
/// Global hotkeys on Windows: <c>RegisterHotKey</c> on a thread of its own with a message loop, so
/// they work with no window and no frontend - the service is a console application started headless.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Registered without a window: Windows posts <c>WM_HOTKEY</c> to the registering thread,
/// which is why every registration runs on the loop's thread.</item>
/// <item><c>MOD_NOREPEAT</c>: holding the key is one press, not a stream of them; presses closer than
/// <see cref="Debounce"/> count once, as 1.x's hotkey manager debounced them.</item>
/// <item>A press is handed to the thread pool, never run on the loop: a capture start must not hold
/// back the next message, and the port promises the callback runs on no caller's thread.</item>
/// <item>A gesture another program has registered is refused by Windows; the registration then fails
/// with that reason instead of silently doing nothing.</item>
/// </list>
/// Unlike 1.x's low-level keyboard hook this sees no key it did not register, and a stalled thread
/// cannot hold back the user's typing.
/// </remarks>
public sealed partial class Win32HotkeyBackend : IHotkeyBackend
{
    /// <summary>Presses of one hotkey closer than this count once.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private const uint WmHotkey = 0x0312;
    private const uint WmQuit = 0x0012;
    private const uint WmWork = 0x8000 + 0x21;
    private const uint ModAlt = 0x1;
    private const uint ModControl = 0x2;
    private const uint ModShift = 0x4;
    private const uint ModWin = 0x8;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private readonly ILogger _logger;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly ConcurrentDictionary<int, Registration> _registrations = new();
    private readonly TaskCompletionSource<uint> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private int _nextId;
    private int _disposed;

    /// <summary>Starts the message thread.</summary>
    /// <param name="logger">Records registrations and presses.</param>
    public Win32HotkeyBackend(ILogger<Win32HotkeyBackend>? logger = null)
    {
        _logger = logger ?? NullLogger<Win32HotkeyBackend>.Instance;
        _thread = new Thread(Loop) { IsBackground = true, Name = "CX Hotkeys" };
        _thread.Start();
    }

    /// <inheritdoc />
    public PlatformAvailability Availability => PlatformAvailability.Available;

    /// <inheritdoc />
    public string Describe(string gesture) => HotkeyGesture.TryNormalize(gesture, out var normalized) ? normalized : gesture;

    /// <summary>The modifiers and virtual key Windows registers for a gesture.</summary>
    /// <param name="gesture">The gesture.</param>
    /// <param name="modifiers">The <c>MOD_*</c> flags, <c>MOD_NOREPEAT</c> included.</param>
    /// <param name="virtualKey">The virtual key code.</param>
    public static bool TryTranslate(HotkeyGesture gesture, out uint modifiers, out uint virtualKey)
    {
        modifiers = ModNoRepeat;
        modifiers |= gesture.Modifiers.HasFlag(HotkeyModifiers.Ctrl) ? ModControl : 0;
        modifiers |= gesture.Modifiers.HasFlag(HotkeyModifiers.Alt) ? ModAlt : 0;
        modifiers |= gesture.Modifiers.HasFlag(HotkeyModifiers.Shift) ? ModShift : 0;
        modifiers |= gesture.Modifiers.HasFlag(HotkeyModifiers.Win) ? ModWin : 0;
        virtualKey = VirtualKey(gesture.Key);

        return virtualKey != 0;
    }

    /// <inheritdoc />
    public async ValueTask<IAsyncDisposable> RegisterAsync(string gesture, Action onPressed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onPressed);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!HotkeyGesture.TryParse(gesture, out var parsed) || !TryTranslate(parsed, out var modifiers, out var key))
        {
            throw new ArgumentException($"'{gesture}' is not a hotkey Windows can register.", nameof(gesture));
        }

        var id = Interlocked.Increment(ref _nextId);
        var error = await RunOnLoopAsync(() => RegisterHotKey(IntPtr.Zero, id, modifiers, key) ? 0 : Marshal.GetLastPInvokeError());

        if (error != 0)
        {
            throw new InvalidOperationException(error == ErrorHotkeyAlreadyRegistered
                ? $"{parsed} is already taken by another program."
                : $"Windows refused {parsed} (error {error}).");
        }

        var registration = new Registration(this, id, parsed.ToString(), onPressed);
        _registrations[id] = registration;
        _logger.LogInformation("Hotkey {Gesture} registered.", parsed);

        return registration;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var registration in _registrations.Values)
        {
            await registration.DisposeAsync();
        }

        var threadId = await _ready.Task;
        PostThreadMessage(threadId, WmQuit, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private async Task<int> RunOnLoopAsync(Func<int> action)
    {
        var threadId = await _ready.Task;
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        _work.Enqueue(() =>
        {
            try
            {
                done.SetResult(action());
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });

        if (!PostThreadMessage(threadId, WmWork, 0, 0))
        {
            throw new InvalidOperationException("The hotkey thread does not answer.");
        }

        return await done.Task;
    }

    private void Loop()
    {
        // The first call creates the thread's message queue, which PostThreadMessage needs.
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        _ready.SetResult(GetCurrentThreadId());

        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Id == WmHotkey && _registrations.TryGetValue((int)message.WParam, out var registration))
            {
                registration.Pressed();
            }
            else if (message.Id == WmWork)
            {
                while (_work.TryDequeue(out var work))
                {
                    work();
                }
            }
        }
    }

    private static uint VirtualKey(string key)
    {
        if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var function) && function is >= 1 and <= 24)
        {
            return (uint)(0x70 + function - 1);
        }

        if (key.Length == 1 && char.IsAsciiLetterUpper(key[0]))
        {
            return key[0];
        }

        if (key.Length == 1 && char.IsAsciiDigit(key[0]))
        {
            return key[0];
        }

        if (key.Length == 4 && key.StartsWith("Num", StringComparison.Ordinal) && char.IsAsciiDigit(key[3]))
        {
            return (uint)(0x60 + key[3] - '0');
        }

        return key switch
        {
            "Space" => 0x20,
            "Enter" => 0x0D,
            "Tab" => 0x09,
            "Escape" => 0x1B,
            "Backspace" => 0x08,
            "Insert" => 0x2D,
            "Delete" => 0x2E,
            "Home" => 0x24,
            "End" => 0x23,
            "PageUp" => 0x21,
            "PageDown" => 0x22,
            "Up" => 0x26,
            "Down" => 0x28,
            "Left" => 0x25,
            "Right" => 0x27,
            "Pause" => 0x13,
            "ScrollLock" => 0x91,
            "PrintScreen" => 0x2C,
            "NumLock" => 0x90,
            "CapsLock" => 0x14,
            "Multiply" => 0x6A,
            "Add" => 0x6B,
            "Subtract" => 0x6D,
            "Decimal" => 0x6E,
            "Divide" => 0x6F,
            _ => 0,
        };
    }

    private sealed class Registration(Win32HotkeyBackend backend, int id, string gesture, Action onPressed) : IAsyncDisposable
    {
        private long _lastPress = long.MinValue;
        private int _disposed;

        public void Pressed()
        {
            var now = Environment.TickCount64;

            if (now - Interlocked.Read(ref _lastPress) < (long)Debounce.TotalMilliseconds)
            {
                return;
            }

            Interlocked.Exchange(ref _lastPress, now);
            backend._logger.LogInformation("Hotkey {Gesture} pressed.", gesture);

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    onPressed();
                }
                catch (Exception exception)
                {
                    backend._logger.LogError(exception, "The action of hotkey {Gesture} failed.", gesture);
                }
            });
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            backend._registrations.TryRemove(id, out _);
            await backend.RunOnLoopAsync(() => UnregisterHotKey(IntPtr.Zero, id) ? 0 : Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr window, int id);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out NativeMessage message, IntPtr window, uint filterMin, uint filterMax);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out NativeMessage message, IntPtr window, uint filterMin, uint filterMax, uint remove);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint threadId, uint message, nuint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
