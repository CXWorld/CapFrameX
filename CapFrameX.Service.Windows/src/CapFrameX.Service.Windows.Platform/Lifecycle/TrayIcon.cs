using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>
/// The service's icon in the notification area.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>It comes when the taskbar does.</b> At logon the service may be there first, and Explorer may be too busy to answer: it is
/// tried again for a minute. A taskbar that is created later, after a crash of Explorer or with another scaling of the main
/// display, says so with "TaskbarCreated", and the icon is added again, in the size of that moment.</item>
/// <item><b>Windows lets the two messages through.</b> The service is elevated and Explorer is not, and Windows drops what a lesser
/// process sends to a window unless the window asks for it.</item>
/// <item><b>Nothing runs for it.</b> The menu is read when it is opened and the tip when the mouse comes over the icon.</item>
/// <item><b>Each click is in the log</b>, and what came of it: the line that was chosen, by the menu itself, or that none was.</item>
/// </list>
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class TrayIcon : IDisposable
{
    internal const uint Callback = ServiceWindow.FirstFreeMessage;

    private const uint WmTimer = 0x0113;
    private const uint WmMouseMove = 0x0200;
    private const uint WmContextMenu = 0x007B;
    private const uint NinSelect = 0x0400;
    private const uint NinKeySelect = 0x0401;
    private const nuint RetryTimer = 1;

    /// <summary>The pauses before the icon is tried again; after them only a new taskbar brings it.</summary>
    internal static readonly IReadOnlyList<TimeSpan> Pauses =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)];

    private readonly ServiceWindow _window;
    private readonly TrayMenu _menu;
    private readonly ITaskbar _taskbar;
    private readonly ILogger _logger;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private int _failures;
    private bool _shown;
    private bool _menuOpen;
    private string? _tip;

    /// <summary>Shows the icon, or begins to try.</summary>
    public TrayIcon(ServiceWindow window, TrayMenu menu, ITaskbar taskbar, ILogger logger)
    {
        _window = window;
        _menu = menu;
        _taskbar = taskbar;
        _logger = logger;

        _window.Invoke(() =>
        {
            ChangeWindowMessageFilterEx(_window.Handle, _taskbarCreated, MessageAllow, 0);
            ChangeWindowMessageFilterEx(_window.Handle, Callback, MessageAllow, 0);
            _window.OnMessage = Receive;
            Add();
        });
    }

    /// <summary>Whether the taskbar has taken it.</summary>
    internal bool Shown => _shown;

    /// <inheritdoc />
    public void Dispose()
    {
        void Remove()
        {
            _window.OnMessage = null;
            KillTimer(_window.Handle, RetryTimer);

            if (_shown)
            {
                _shown = false;
                _taskbar.Delete(_window.Handle);
            }
        }

        // At the end of the session the window's thread waits for the service. The taskbar takes the icon from any thread.
        if (!_window.Invoke(Remove))
        {
            _taskbar.Delete(_window.Handle);
        }
    }

    private bool Receive(uint message, nuint wParam, nint lParam)
    {
        if (message == _taskbarCreated)
        {
            // It knows nothing of the icons of the one before. Where only the scaling changed, the old one goes first.
            _logger.LogInformation("The taskbar is there anew.");
            _taskbar.Delete(_window.Handle);
            _shown = false;
            _failures = 0;
            Add();

            return true;
        }

        if (message == WmTimer && wParam == RetryTimer)
        {
            KillTimer(_window.Handle, RetryTimer);

            if (!_shown)
            {
                Add();
            }

            return true;
        }

        if (message != Callback)
        {
            return false;
        }

        // Version 4 of the notification area: what happened in the low word, and where in wParam.
        switch ((uint)lParam & 0xFFFF)
        {
            case WmMouseMove:
                Tell();
                break;

            case WmContextMenu:
                Open(wParam);
                break;

            case NinSelect or NinKeySelect:
                if (_menu.Items().FirstOrDefault(item => item.IsDefault) is { Enabled: true } main)
                {
                    // At once, and at each click of a double one: the word for others is void with the next.
                    _logger.LogInformation(
                        "Tray icon clicked{Forward}.", _taskbar.TakeClick(_window.Handle) ? "" : ", but Windows lets nobody come to the front for it");
                    _menu.Choose(main.Id);
                }
                else
                {
                    Open(wParam);
                }

                break;
        }

        return true;
    }

    private void Add()
    {
        _tip = _menu.Tip();
        _shown = _taskbar.Add(_window.Handle, Callback, _tip);

        if (_shown)
        {
            _logger.LogInformation("Tray icon shown.");
            _failures = 0;

            return;
        }

        if (_failures < Pauses.Count)
        {
            SetTimer(_window.Handle, RetryTimer, (uint)Pauses[_failures++].TotalMilliseconds, 0);
        }
        else
        {
            _logger.LogInformation("There is no taskbar to show the icon in. It comes when there is one.");
        }
    }

    /// <summary>Brings the tip up to date before Windows shows it, which it does after the mouse has rested for a while.</summary>
    private void Tell()
    {
        if (_menu.Tip() is var tip && tip != _tip)
        {
            _tip = tip;
            _taskbar.Tell(_window.Handle, tip);
        }
    }

    private void Open(nuint place)
    {
        // A second click while it is open comes through the menu's own loop.
        if (_menuOpen)
        {
            return;
        }

        _menuOpen = true;

        try
        {
            // Nobody clicked, the menu did not come, nothing was chosen: to the user all three look the same. The log tells them apart. A
            // menu that did not come has closed at once.
            _logger.LogInformation("Tray icon clicked, the menu opens.");
            var opened = Stopwatch.GetTimestamp();
            var items = _menu.Items();
            var chosen = _taskbar.Open(_window.Handle, items, (short)(place & 0xFFFF), (short)(place >> 16 & 0xFFFF));

            if (chosen >= 0 && chosen < items.Count && items[chosen] is { IsDivider: false, Enabled: true } item)
            {
                _menu.Choose(item.Id);
            }
            else
            {
                _logger.LogInformation("Tray menu closed after {Milliseconds:0} ms, nothing chosen.", Stopwatch.GetElapsedTime(opened).TotalMilliseconds);
            }
        }
        finally
        {
            _menuOpen = false;
        }
    }

    private const uint MessageAllow = 1;

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint result);

    [LibraryImport("user32.dll")]
    private static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint procedure);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool KillTimer(nint window, nuint id);
}
