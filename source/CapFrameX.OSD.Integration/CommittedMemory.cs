using System;
using System.Runtime.InteropServices;

namespace CapFrameX.OSD.Integration
{
    /// <summary>
    /// The hook's and the Vulkan layer's mappings have session-local names, so another process of the
    /// session can create one first. A section created with SEC_RESERVE maps without an error, but its
    /// pages have no memory: a read faults, and an access violation ends the app.
    /// </summary>
    internal static class CommittedMemory
    {
        private const uint MemCommit = 0x1000;

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryBasicInformation
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public UIntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation buffer, UIntPtr length);

        /// <summary>Whether the <paramref name="bytes"/> from <paramref name="address"/> on are committed.</summary>
        internal static bool Holds(IntPtr address, long bytes)
        {
            if (VirtualQuery(address, out MemoryBasicInformation info,
                    (UIntPtr)Marshal.SizeOf<MemoryBasicInformation>()) == UIntPtr.Zero)
                return false;

            if (info.State != MemCommit)
                return false;

            long committedFromAddress = (long)info.BaseAddress + (long)(ulong)info.RegionSize - (long)address;
            return committedFromAddress >= bytes;
        }
    }
}
