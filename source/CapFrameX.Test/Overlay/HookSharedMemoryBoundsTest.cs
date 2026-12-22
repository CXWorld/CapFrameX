using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Runtime.InteropServices;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The hook's and the Vulkan layer's mappings have session-local names, so any process of the session
    /// can create one first. A section that is only reserved has no memory behind its pages: reading it is
    /// an access violation, which ends the elevated app. Every reader and writer of such a mapping uses it
    /// only while the pages it touches are committed.
    /// </summary>
    [TestClass]
    public class HookSharedMemoryBoundsTest
    {
        private const int Pid = 2_000_000_123;

        [TestMethod]
        public void TheHookStatusProbeRefusesAReservedSection()
        {
            using (Reserve(HookStatusProbe.GetMappingName(Pid)))
                Assert.IsFalse(HookStatusProbe.TryRead(Pid, out _, out _));
        }

        [TestMethod]
        public void TheVulkanActivityProbeRefusesAReservedSection()
        {
            using (Reserve(VulkanActivityProbe.GetMappingName(Pid)))
                Assert.IsFalse(VulkanActivityProbe.TryRead(Pid, out _, out _));
        }

        [TestMethod]
        public void TheSideChannelRefusesAReservedSection()
        {
            const string name = "Local\\CfxOsdBoundsTest_SideChannel";
            using (Reserve(name))
                Assert.IsFalse(HookSideChannel.TryCopy(name, 64, 0, out _));
        }

        [TestMethod]
        public void TheRenderProgressProbeRefusesAReservedSection()
        {
            using (Reserve(HookRenderProgressProbe.MappingName(Pid)))
                Assert.IsNull(HookRenderProgressProbe.Read(Pid));
        }

        [TestMethod]
        public void TheVulkanCompatibilityChannelRefusesAReservedSection()
        {
            using (Reserve(HookVulkanCompatibilityChannel.MappingName(Pid)))
                Assert.IsFalse(HookVulkanCompatibilityChannel.TryOpen(Pid, out _));
        }

        [TestMethod]
        public void TheCompatibilityChannelSurvivesAReservedSection()
        {
            // MemoryMappedFile commits the pages of a reserved section when it maps a view, so the channel
            // may write into it; it only must not fault.
            using (Reserve(HookCompatibilityChannel.GetMappingNameV2(Pid)))
            {
                if (HookCompatibilityChannel.TryCreate(Pid, NativeHookCompatibilityFlags.None,
                    0, 0, 1, false, 0, out HookCompatibilityChannel channel, out _))
                    channel.Dispose();
            }
        }

        private static ReservedSection Reserve(string name)
        {
            IntPtr section = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, PageReadWrite | SecReserve, 0, 0x10000, name);
            if (section == IntPtr.Zero)
                Assert.Fail($"CreateFileMapping failed ({Marshal.GetLastWin32Error()})");
            if (Marshal.GetLastWin32Error() == ErrorAlreadyExists)
            {
                CloseHandle(section);
                Assert.Inconclusive($"{name} exists already.");
            }

            return new ReservedSection(section);
        }

        private sealed class ReservedSection : IDisposable
        {
            private readonly IntPtr _handle;

            public ReservedSection(IntPtr handle) => _handle = handle;

            public void Dispose() => CloseHandle(_handle);
        }

        private const uint PageReadWrite = 0x04;
        private const uint SecReserve = 0x04000000;
        private const int ErrorAlreadyExists = 183;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFileMappingW(IntPtr file, IntPtr attributes, uint protect, uint maximumSizeHigh,
            uint maximumSizeLow, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
