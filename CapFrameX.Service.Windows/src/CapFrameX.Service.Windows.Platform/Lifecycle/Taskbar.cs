using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>The real one.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class Taskbar : ITaskbar
{
    private const uint IconId = 1;
    private const int TipLength = 128;

    private nint _icon;

    /// <inheritdoc />
    public bool Add(nint window, uint callback, string tip)
    {
        Forget();
        _icon = TrayIconImage.Create(TrayIconImage.SizeOfMainDisplay());

        var data = Describe(window);
        data.Flags = FlagMessage | FlagIcon | FlagTip | FlagShowTip;
        data.CallbackMessage = callback;
        data.Icon = _icon;
        SetTip(ref data, tip);

        // A busy Explorer answers too late, and has added it all the same.
        if (!Shell_NotifyIcon(CommandAdd, ref data) && !Shell_NotifyIcon(CommandModify, ref data))
        {
            return false;
        }

        data.VersionOrTimeout = 4;

        return Shell_NotifyIcon(CommandSetVersion, ref data);
    }

    /// <inheritdoc />
    public void Tell(nint window, string tip)
    {
        var data = Describe(window);
        data.Flags = FlagTip | FlagShowTip;
        SetTip(ref data, tip);
        Shell_NotifyIcon(CommandModify, ref data);
    }

    /// <inheritdoc />
    public void Delete(nint window)
    {
        var data = Describe(window);
        Shell_NotifyIcon(CommandDelete, ref data);
        Forget();
    }

    /// <inheritdoc />
    public bool TakeClick(nint window)
    {
        SetForegroundWindow(window);

        return AllowSetForegroundWindow(-1);
    }

    /// <inheritdoc />
    public int Open(nint window, IReadOnlyList<TrayMenuItem> items, int x, int y)
    {
        var menu = CreatePopupMenu();

        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var flags = item.IsDivider ? MenuSeparator : (item.Enabled ? 0u : MenuGrayed) | (item.Checked ? MenuChecked : 0u);

                AppendMenu(menu, flags, (nuint)(i + 1), item.IsDivider ? null : item.Text.Replace("&", "&&", StringComparison.Ordinal));

                if (item.IsDefault)
                {
                    SetMenuDefaultItem(menu, (uint)(i + 1), 0);
                }
            }

            // Without the first the menu stays open when the user clicks elsewhere, without the last the next one closes at once:
            // both are Windows' own words on TrackPopupMenu.
            SetForegroundWindow(window);

            var alignment = GetSystemMetrics(MenuDropAlignment) != 0 ? TrackRightAlign : 0u;
            var chosen = TrackPopupMenuEx(menu, TrackReturnCommand | TrackNoNotify | TrackRightButton | alignment, x, y, window, 0);

            PostMessage(window, 0, 0, 0);

            return chosen - 1;
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void Forget()
    {
        if (Interlocked.Exchange(ref _icon, 0) is not 0 and var icon)
        {
            DestroyIcon(icon);
        }
    }

    private static NotifyIconData Describe(nint window) =>
        new() { Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = window, Id = IconId };

    private static unsafe void SetTip(ref NotifyIconData data, string tip)
    {
        fixed (char* target = data.Tip)
        {
            tip.AsSpan(0, Math.Min(tip.Length, TipLength - 1)).CopyTo(new Span<char>(target, TipLength));
        }
    }

    private const uint CommandAdd = 0, CommandModify = 1, CommandDelete = 2, CommandSetVersion = 4;
    private const uint FlagMessage = 0x1, FlagIcon = 0x2, FlagTip = 0x4, FlagShowTip = 0x80;
    private const uint MenuGrayed = 0x1, MenuChecked = 0x8, MenuSeparator = 0x800;
    private const uint TrackRightButton = 0x2, TrackRightAlign = 0x8, TrackNoNotify = 0x80, TrackReturnCommand = 0x100;
    private const int MenuDropAlignment = 40;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        public fixed char Tip[TipLength];
        public uint State;
        public uint StateMask;
        public fixed char Info[256];
        public uint VersionOrTimeout;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Shell_NotifyIcon(uint command, ref NotifyIconData data);

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(nint menu, uint flags, nuint id, string? text);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(nint menu);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nuint wParam, nint lParam);
}
