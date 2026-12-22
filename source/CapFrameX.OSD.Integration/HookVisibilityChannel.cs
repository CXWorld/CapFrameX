using System;
using System.Runtime.InteropServices;
using Serilog;

namespace CapFrameX.OSD.Integration
{
    /// <summary>
    /// Publishes the overlay show/hide state (the ALT+O toggle = <c>IAppConfiguration.IsOverlayActive</c>)
    /// to the in-game hook via a named manual-reset event, <c>Global\CfxOsdOverlayVisible</c>.
    /// CapFrameX (elevated) owns the event and sets/resets it; the injected hook — running in the
    /// game at medium/low integrity — merely opens it for SYNCHRONIZE and skips drawing while it is
    /// reset. Signaled == visible. If the channel can't be created the hook defaults to visible, so
    /// the toggle degrades gracefully rather than hiding the overlay.
    ///
    /// The event gets a permissive security descriptor: a DACL granting Everyone access plus a LOW
    /// mandatory-integrity label (no-write-up), so a sandboxed/low-integrity game can still open it.
    /// Raw P/Invoke (not <c>EventWaitHandleSecurity</c>) keeps the implementation independent of
    /// target-framework-specific ACL APIs.
    ///
    /// The same state lies in 16 bytes of shared memory (<see cref="StateSuffix"/>): the hook reads it
    /// in every Present, where polling the event is a system call of about 1 µs. The mapping is
    /// created before the event, because the hook looks for it once, right after it opened the event.
    /// Hooks from before it, and this hook with an older CapFrameX, keep using the event.
    /// </summary>
    internal sealed class HookVisibilityChannel : IDisposable
    {
        internal const string EventName = @"Global\CfxOsdOverlayVisible";
        internal const string StateSuffix = "_State";

        // { magic, version, visible, reserved }, 32-bit each; VisibleState in the hook's overlay.cpp.
        internal const int StateBytes = 16;
        internal const int StateMagic = 0x31565343; // 'C','S','V','1'
        private const int StateVersion = 1;
        private const int OffVersion = 4;
        private const int OffVisible = 8;

        // D: Everyone (WD) = GENERIC_ALL (the flag is not sensitive — worst case a local process
        // toggles the overlay). S: Low mandatory label, NO_WRITE_UP, so low/AppContainer games open it.
        private const string Sddl = "D:(A;;GA;;;WD)S:(ML;;NW;;;LW)";
        private const uint SDDL_REVISION_1 = 1;

        private IntPtr _handle = IntPtr.Zero;
        private IntPtr _stateMap = IntPtr.Zero;
        private IntPtr _state = IntPtr.Zero;

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public int bInheritHandle;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateEventW(ref SECURITY_ATTRIBUTES sa, bool manualReset, bool initialState, string name);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFileMappingW(IntPtr file, ref SECURITY_ATTRIBUTES sa,
            uint protect, uint sizeHigh, uint sizeLow, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint offsetHigh, uint offsetLow, UIntPtr bytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool UnmapViewOfFile(IntPtr view);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetEvent(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ResetEvent(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string sddl, uint revision, out IntPtr securityDescriptor, out int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr handle);

        /// <summary>Creates the toggle event with <paramref name="initiallyVisible"/> as its initial state.</summary>
        public static HookVisibilityChannel Create(bool initiallyVisible)
            => Create(initiallyVisible, EventName);

        /// <summary>
        /// The channel on an event of another name. An event that exists is opened as it is, and
        /// every later <see cref="SetVisible"/> reaches whoever shares it: tests therefore use a
        /// name of their own, never <see cref="EventName"/>, which a running CapFrameX and the
        /// hooks in its games share.
        /// </summary>
        internal static HookVisibilityChannel Create(bool initiallyVisible, string eventName)
        {
            if (string.IsNullOrWhiteSpace(eventName))
                throw new ArgumentException("An event name is required.", nameof(eventName));
            var channel = new HookVisibilityChannel();
            try
            {
                if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(Sddl, SDDL_REVISION_1, out IntPtr psd, out _))
                {
                    Log.Warning("HookOverlay: visibility SD build failed ({err}); ALT+O won't reach the hook", Marshal.GetLastWin32Error());
                    return channel; // _handle stays null -> SetVisible is a no-op; the hook defaults to visible
                }

                try
                {
                    var sa = new SECURITY_ATTRIBUTES
                    {
                        nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                        lpSecurityDescriptor = psd,
                        bInheritHandle = 0
                    };
                    channel.CreateState(ref sa, initiallyVisible, eventName + StateSuffix);
                    channel._handle = CreateEventW(ref sa, true, initiallyVisible, eventName);
                    int err = Marshal.GetLastWin32Error();
                    if (channel._handle == IntPtr.Zero)
                        Log.Warning("HookOverlay: CreateEvent('{name}') failed ({err}); ALT+O won't reach the hook", eventName, err);
                }
                finally
                {
                    if (psd != IntPtr.Zero) LocalFree(psd);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "HookOverlay: could not create the overlay-visibility channel");
            }
            return channel;
        }

        // Optional: without it the hook polls the event.
        private void CreateState(ref SECURITY_ATTRIBUTES sa, bool visible, string name)
        {
            const uint pageReadWrite = 0x04, fileMapReadWrite = 0x0006;
            _stateMap = CreateFileMappingW(new IntPtr(-1), ref sa, pageReadWrite, 0, StateBytes, name);
            if (_stateMap != IntPtr.Zero)
                _state = MapViewOfFile(_stateMap, fileMapReadWrite, 0, 0, (UIntPtr)StateBytes);
            // A name somebody reserved without memory would fault at the first write.
            if (_state != IntPtr.Zero && !CommittedMemory.Holds(_state, StateBytes))
            {
                UnmapViewOfFile(_state);
                _state = IntPtr.Zero;
            }
            if (_state == IntPtr.Zero)
            {
                Log.Warning("HookOverlay: no shared memory '{name}' for the visibility; the hook polls the event", name);
                return;
            }
            Marshal.WriteInt32(_state, OffVisible, visible ? 1 : 0);
            Marshal.WriteInt32(_state, OffVersion, StateVersion);
            System.Threading.Thread.MemoryBarrier();
            Marshal.WriteInt32(_state, 0, StateMagic);
        }

        /// <summary>Mirrors the ALT+O state: signaled = visible, reset = hidden, and the same in shared memory.</summary>
        public void SetVisible(bool visible)
        {
            if (_state != IntPtr.Zero)
            {
                Marshal.WriteInt32(_state, OffVisible, visible ? 1 : 0);
                System.Threading.Thread.MemoryBarrier();
            }
            if (_handle == IntPtr.Zero) return;
            if (visible) SetEvent(_handle); else ResetEvent(_handle);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
            if (_state != IntPtr.Zero)
            {
                UnmapViewOfFile(_state);
                _state = IntPtr.Zero;
            }
            if (_stateMap != IntPtr.Zero)
            {
                CloseHandle(_stateMap);
                _stateMap = IntPtr.Zero;
            }
        }
    }
}
