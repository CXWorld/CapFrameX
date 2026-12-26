using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>
/// Has the Explorer of the user's desktop start a program, as CapFrameX 1.9 has it open links (<c>LinkLauncher</c>).
/// </summary>
/// <remarks>
/// <para>
/// The service has administrator rights, and whatever it starts itself has them too. The desktop's Explorer has the user's, and passes
/// those on. Where it cannot be asked nothing is started: a browser with administrator rights is worse than none.
/// </para>
/// <para>
/// It is asked on a thread of its own, since an Explorer that hangs does not answer, and since it has to be one of COM's apartments
/// with a single thread.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class DesktopExplorer : IDesktopShell
{
    /// <summary>How long it may take to answer. The program may still come after that.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private const int DesktopFolder = 0;
    private const int DesktopWindowClass = 8;
    private const int NeedDispatch = 1;
    private const int ShowNormal = 1;
    private const int AnyProcess = -1;

    /// <inheritdoc />
    public void Start(string program, string arguments = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);

        if (!Path.IsPathFullyQualified(program))
        {
            throw new ArgumentException("Only a full path says which program is meant.", nameof(program));
        }

        Exception? failure = null;
        var asked = new Thread(() =>
        {
            try
            {
                Ask(program, arguments);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                failure = exception;
            }
        })
        {
            IsBackground = true,
            Name = "Desktop's Explorer",
        };

        asked.SetApartmentState(ApartmentState.STA);
        asked.Start();

        if (!asked.Join(Patience))
        {
            throw new InvalidOperationException("The Explorer does not answer.");
        }

        if (failure is InvalidOperationException)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        if (failure is not null)
        {
            throw new InvalidOperationException("The Explorer could not be asked to start CapFrameX.", failure);
        }
    }

    private static void Ask(string program, string arguments)
    {
        var windows = (IShellWindows)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), throwOnError: true)!)!;
        object location = DesktopFolder;
        object? root = null;

        if (windows.FindWindowSW(ref location, ref root, DesktopWindowClass, out _, NeedDispatch, out var desktop) != 0 || desktop is null)
        {
            throw new InvalidOperationException("No Explorer runs the desktop.");
        }

        var topLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        var shellBrowser = typeof(IShellBrowser).GUID;
        ((IServiceProviderCom)desktop).QueryService(ref topLevelBrowser, ref shellBrowser, out var browser);
        ((IShellBrowser)browser).QueryActiveShellView(out var view);

        var dispatch = new Guid("00020400-0000-0000-C000-000000000046");
        view.GetItemObject(0, ref dispatch, out var folderView);
        var shell = folderView.GetType().InvokeMember("Application", BindingFlags.GetProperty, null, folderView, null)!;

        // After a line of the menu; a click on the icon has said so already (TrayIcon). Without it the window may only blink in the taskbar.
        AllowSetForegroundWindow(AnyProcess);
        shell.GetType().InvokeMember(
            "ShellExecute", BindingFlags.InvokeMethod, null, shell, [program, arguments, Path.GetDirectoryName(program)!, "open", ShowNormal]);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    // The interfaces of the shell as far as they are called, each method at its place.
    [ComImport]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }

        [return: MarshalAs(UnmanagedType.IDispatch)]
        object Item([MarshalAs(UnmanagedType.Struct)] object index);

        [return: MarshalAs(UnmanagedType.IUnknown)]
        object NewEnum();

        int Register([MarshalAs(UnmanagedType.IDispatch)] object window, int hwnd, int windowClass);

        int RegisterPending(int threadId, ref object location, ref object locationRoot, int windowClass);

        void Revoke(int cookie);

        void OnNavigate(int cookie, ref object location);

        void OnActivated(int cookie, [MarshalAs(UnmanagedType.VariantBool)] bool active);

        [PreserveSig]
        int FindWindowSW(
            ref object location, ref object? locationRoot, int windowClass, out int hwnd, int options,
            [MarshalAs(UnmanagedType.IDispatch)] out object? window);
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProviderCom
    {
        void QueryService(ref Guid service, ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow();

        void ContextSensitiveHelp();

        void InsertMenusSB();

        void SetMenuSB();

        void RemoveMenusSB();

        void SetStatusTextSB();

        void EnableModelessSB();

        void TranslateAcceleratorSB();

        void BrowseObject();

        void GetViewStateStream();

        void GetControlWindow();

        void SendControlMsg();

        void QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out IShellView view);
    }

    [ComImport]
    [Guid("000214E3-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void GetWindow();

        void ContextSensitiveHelp();

        void TranslateAccelerator();

        void EnableModeless();

        void UIActivate();

        void Refresh();

        void CreateViewWindow();

        void DestroyViewWindow();

        void GetCurrentInfo();

        void AddPropertySheetPages();

        void SaveViewState();

        void SelectItem();

        void GetItemObject(uint item, ref Guid interfaceId, [MarshalAs(UnmanagedType.IDispatch)] out object result);
    }
}
