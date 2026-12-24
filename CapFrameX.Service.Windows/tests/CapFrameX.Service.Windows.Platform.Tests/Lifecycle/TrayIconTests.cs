using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Lifecycle;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Platform.Tests.Lifecycle;

/// <summary>The icon on a taskbar that is not there: no test shows anybody an icon or a menu.</summary>
public sealed class TrayIconTests : IDisposable
{
    private const uint MouseMove = 0x0200, ContextMenu = 0x007B, Select = 0x0400;

    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private readonly FakeTaskbar _taskbar = new();
    private readonly ServiceWindow _window = new(() => { });
    private readonly List<string> _chosen = [];
    private readonly Lines _log = new();
    private IReadOnlyList<TrayMenuItem> _items =
    [
        new("open", "Open", Enabled: false, IsDefault: true), TrayMenuItem.Divider, new("start", "Start"), new("exit", "Exit"),
    ];

    private string _tip = "CapFrameX - no game";
    private int _read;

    public void Dispose() => _window.Dispose();

    private TrayIcon Show() => new(
        _window,
        new TrayMenu(
            () =>
            {
                _read++;

                return _items;
            },
            () => _tip,
            _chosen.Add),
        _taskbar,
        _log);

    /// <summary>Tells the icon what Explorer does: the event in the low word, the place in the other parameter.</summary>
    private void Tell(uint what, int x = 0, int y = 0) =>
        ServiceWindowTests.SendMessage(_window.Handle, TrayIcon.Callback, (y << 16) | (x & 0xFFFF), (nint)(1 << 16 | what));

    [Fact]
    public void It_is_shown_and_goes_with_the_service()
    {
        var icon = Show();
        Assert.Equal(["add CapFrameX - no game"], _taskbar.Calls);

        icon.Dispose();

        Assert.Equal(["add CapFrameX - no game", "delete"], _taskbar.Calls);
        Assert.Equal(0, _read);
    }

    [Fact]
    public async Task At_logon_it_waits_for_the_taskbar()
    {
        _taskbar.IsThere = false;
        using var icon = Show();
        Assert.False(icon.Shown);

        _taskbar.IsThere = true;

        // The first pause is a second.
        await ServiceWindowTests.Until(() => icon.Shown);
        Assert.Equal(2, _taskbar.Calls.Count);
    }

    [Fact]
    public void A_new_taskbar_gets_the_icon_again()
    {
        using var icon = Show();
        _tip = "CapFrameX - capturing Game";
        _taskbar.Calls.Clear();

        ServiceWindowTests.SendMessage(_window.Handle, TaskbarCreated, 0, 0);

        Assert.True(icon.Shown);
        Assert.Equal(["delete", "add CapFrameX - capturing Game"], _taskbar.Calls);
    }

    [Fact]
    public void Explorer_without_administrator_rights_gets_through_to_it()
    {
        // The filter is per message: what the window did not ask for is not in it. Windows says so of its own windows only.
        using var icon = Show();

        foreach (var message in new[] { TaskbarCreated, TrayIcon.Callback })
        {
            var state = new FilterState { Size = Marshal.SizeOf<FilterState>() };

            Assert.True(ChangeWindowMessageFilterEx(_window.Handle, message, 1, ref state));

            // MSGFLTINFO_ALREADYALLOWED_FORWND
            Assert.Equal(1, state.Information);
        }
    }

    [Fact]
    public void The_menu_is_read_when_it_is_opened_and_does_what_was_chosen()
    {
        using var icon = Show();
        _taskbar.Choice = 2;

        // On a display left of the main one the place is negative.
        Tell(ContextMenu, x: -300, y: 1000);

        Assert.Equal(1, _read);
        Assert.Equal((-300, 1000), _taskbar.Place);
        Assert.Equal(["start"], _chosen);

        // Nothing chosen, and a line that cannot be.
        _taskbar.Choice = -1;
        Tell(ContextMenu);
        _taskbar.Choice = 0;
        Tell(ContextMenu);
        Assert.Equal(["start"], _chosen);
    }

    [Fact]
    public void A_click_opens_CapFrameX_or_the_menu_as_long_as_there_is_nothing_to_open()
    {
        using var icon = Show();

        Tell(Select);
        Assert.Equal(1, _taskbar.Opened);

        Assert.Equal(0, _taskbar.Taken);

        _items = [new("open", "Open", IsDefault: true), new("exit", "Exit")];
        Tell(Select);

        Assert.Equal(1, _taskbar.Opened);
        Assert.Equal(["open"], _chosen);

        // Each click of a double one, since the second takes back what the first allowed.
        Tell(Select);
        Assert.Equal(2, _taskbar.Taken);
    }

    [Fact]
    public void The_log_tells_no_click_no_menu_and_no_choice_apart()
    {
        using var icon = Show();
        Assert.Equal(["Tray icon shown."], _log.Said);

        // Whether nobody chose or the menu never came, the time says. A grey line is no choice.
        foreach (var choice in new[] { -1, 0 })
        {
            _log.Said.Clear();
            _taskbar.Choice = choice;
            _taskbar.StaysOpen = choice == 0 ? TimeSpan.FromMilliseconds(120) : TimeSpan.Zero;
            Tell(ContextMenu);

            Assert.Equal(2, _log.Said.Count);
            Assert.Equal("Tray icon clicked, the menu opens.", _log.Said[0]);
            var closed = Regex.Match(_log.Said[1], "^Tray menu closed after ([0-9]+) ms, nothing chosen\\.$");
            Assert.True(closed.Success, _log.Said[1]);
            Assert.InRange(int.Parse(closed.Groups[1].Value), choice == 0 ? 100 : 0, 10_000);
        }

        // What was chosen says the menu that does it.
        _log.Said.Clear();
        _taskbar.Choice = 3;
        Tell(Select);

        Assert.Equal(["Tray icon clicked, the menu opens."], _log.Said);
        Assert.Equal(["exit"], _chosen);

        // The mouse above it is no click.
        Tell(MouseMove);
        Assert.Single(_log.Said);
    }

    [Fact]
    public void The_tip_is_brought_up_to_date_when_the_mouse_comes()
    {
        using var icon = Show();
        _taskbar.Calls.Clear();

        Tell(MouseMove);
        Assert.Empty(_taskbar.Calls);

        _tip = "CapFrameX - ready to capture Game";
        Tell(MouseMove);
        Tell(MouseMove);

        Assert.Equal(["tip CapFrameX - ready to capture Game"], _taskbar.Calls);
    }

    [Fact]
    public async Task At_the_end_of_the_session_it_goes_although_its_thread_waits()
    {
        TrayIcon? icon = null;
        using var window = new ServiceWindow(() => Task.Run(() => icon!.Dispose()).Wait(TimeSpan.FromSeconds(30)));
        icon = new TrayIcon(window, new TrayMenu(() => _items, () => _tip, _chosen.Add), _taskbar, NullLogger.Instance);

        await Task.Run(() => ServiceWindowTests.SendMessage(window.Handle, 0x0016, 1, 0)).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("delete", _taskbar.Calls[^1]);
    }

    private sealed class FakeTaskbar : ITaskbar
    {
        public List<string> Calls { get; } = [];

        public bool IsThere { get; set; } = true;

        public int Choice { get; set; } = -1;

        public int Opened { get; private set; }

        public TimeSpan StaysOpen { get; set; }

        public (int X, int Y) Place { get; private set; }

        public bool Add(nint window, uint callback, string tip)
        {
            Calls.Add("add " + tip);

            return IsThere;
        }

        public void Tell(nint window, string tip) => Calls.Add("tip " + tip);

        public void Delete(nint window) => Calls.Add("delete");

        public int Taken { get; private set; }

        public bool TakeClick(nint window)
        {
            Taken++;

            return true;
        }

        public int Open(nint window, IReadOnlyList<TrayMenuItem> items, int x, int y)
        {
            Opened++;
            Place = (x, y);
            Thread.Sleep(StaysOpen);

            return Choice;
        }
    }

    private sealed class Lines : ILogger
    {
        public List<string> Said { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Said.Add(formatter(state, exception));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FilterState
    {
        public int Size;
        public int Information;
    }

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(nint window, uint message, uint action, ref FilterState state);
}
