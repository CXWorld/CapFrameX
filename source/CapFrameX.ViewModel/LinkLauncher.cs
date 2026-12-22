using Serilog;
using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace CapFrameX.ViewModel
{
    /// <summary>
    /// Opens a web page in the user's browser. The app runs elevated, and so would whatever the shell
    /// starts for a link: the browser, or the program a value under HKCU\Software\Classes names, which any
    /// program of the user can write. So the desktop's own Explorer, which is not elevated, opens it.
    /// </summary>
    public static class LinkLauncher
    {
        private const int CSIDL_DESKTOP = 0;
        private const int SWC_DESKTOP = 8;
        private const int SWFO_NEEDDISPATCH = 1;
        private const uint SVGIO_BACKGROUND = 0;
        private const int SW_SHOWNORMAL = 1;
        private const int ASFW_ANY = -1;

        /// <summary>Opens an https address; false for any other one, or when the desktop's Explorer cannot be reached.</summary>
        public static bool Open(string url)
        {
            if (!TryGetWebAddress(url, out string address))
                return false;

            try
            {
                if (OpenInExplorer(address))
                    return true;

                Log.Logger.Warning("The link could not be opened: Explorer does not run the desktop.");
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "The link could not be opened through Explorer.");
            }

            return false;
        }

        internal static bool TryGetWebAddress(string url, out string address)
        {
            bool isWebAddress = Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
            address = isWebAddress ? uri.AbsoluteUri : null;
            return isWebAddress;
        }

        private static bool OpenInExplorer(string url)
        {
            var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
            object location = CSIDL_DESKTOP;
            object root = null;
            windows.FindWindowSW(ref location, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH, out object desktop);
            if (desktop == null)
                return false;

            var topLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            var shellBrowser = typeof(IShellBrowser).GUID;
            ((IServiceProviderCom)desktop).QueryService(ref topLevelBrowser, ref shellBrowser, out object browser);
            ((IShellBrowser)browser).QueryActiveShellView(out IShellView view);

            var dispatch = new Guid("00020400-0000-0000-C000-000000000046");
            view.GetItemObject(SVGIO_BACKGROUND, ref dispatch, out object folderView);
            object shell = folderView.GetType().InvokeMember("Application", BindingFlags.GetProperty, null, folderView, null);

            // Without it the browser opens behind this window.
            AllowSetForegroundWindow(ASFW_ANY);
            shell.GetType().InvokeMember("ShellExecute", BindingFlags.InvokeMethod, null, shell,
                new object[] { url, string.Empty, string.Empty, "open", SW_SHOWNORMAL });
            return true;
        }

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);

        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IShellWindows
        {
            int Count { get; }
            [return: MarshalAs(UnmanagedType.IDispatch)] object Item([MarshalAs(UnmanagedType.Struct)] object index);
            [return: MarshalAs(UnmanagedType.IUnknown)] object NewEnum();
            int Register([MarshalAs(UnmanagedType.IDispatch)] object window, int hwnd, int windowClass);
            int RegisterPending(int threadId, ref object location, ref object locationRoot, int windowClass);
            void Revoke(int cookie);
            void OnNavigate(int cookie, ref object location);
            void OnActivated(int cookie, [MarshalAs(UnmanagedType.VariantBool)] bool active);
            [PreserveSig]
            int FindWindowSW(ref object location, ref object locationRoot, int windowClass, out int hwnd, int options,
                [MarshalAs(UnmanagedType.IDispatch)] out object window);
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProviderCom
        {
            void QueryService(ref Guid service, ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        // Only the last method of these two is called; the ones before it keep its place in the vtable.
        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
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

        [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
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
}
