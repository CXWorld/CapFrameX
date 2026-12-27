using System.Runtime.InteropServices;

namespace CapFrameX.Service.Monitoring.Interop
{
    internal class NtDll
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct SYSTEM_PROCESSOR_IDLE_INFORMATION
        {
            public long IdleTime;
            public long C1Time;
            public long C2Time;
            public long C3Time;
            public uint C1Transitions;
            public uint C2Transitions;
            public uint C3Transitions;
            public uint Padding;
        }

        internal enum SYSTEM_INFORMATION_CLASS
        {
            SystemProcessorIdleInformation = 42
        }

        [DllImport("ntdll.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int NtQuerySystemInformation(SYSTEM_INFORMATION_CLASS SystemInformationClass, [Out] SYSTEM_PROCESSOR_IDLE_INFORMATION[] SystemInformation, int SystemInformationLength, out int ReturnLength);
    }
}
