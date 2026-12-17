using System;
using System.ComponentModel;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// CapFrameX against an RTSSSharedMemoryV2 the test creates itself, as any process of the session can
    /// while RTSS is not running. Inconclusive while RTSS runs, because then the name is RTSS's own.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class RtssSharedMemoryTest
    {
        private const string Name = "RTSSSharedMemoryV2";
        private const uint Signature = 0x52545353; // 'RTSS' as the MSVC multi-character constant
        private const uint Version = 0x00020014;
        private const int OsdEntrySize = 299520;
        private const int OsdOwnerOffset = 256;

        [TestMethod]
        public void ASectionWithoutCommittedMemoryIsNeverRead()
        {
            IntPtr section = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, PageReadWrite | SecReserve, 0, 0x100000, Name);
            if (section == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (Marshal.GetLastWin32Error() == ErrorAlreadyExists)
                    Assert.Inconclusive("RTSSSharedMemoryV2 exists already: RTSS runs.");

                var wrapper = CreateWrapper();

                Assert.IsFalse(wrapper.IsSharedMemoryAvailable());
                Assert.AreEqual(0u, wrapper.GetSharedMemoryVersionForTest());
                Assert.AreEqual("unknown", wrapper.GetApiInfo(1));
                Assert.AreEqual(string.Empty, wrapper.GetResolution(1));
                Assert.AreEqual(0, wrapper.GetFrameTimesInterval(1, 1000).Length);
                wrapper.ClearOSD();
                wrapper.ReleaseOSD();
            }
            finally
            {
                CloseHandle(section);
            }
        }

        [TestMethod]
        public void AnOsdEntryInsideTheViewIsClaimedAndReleased()
        {
            using var mapping = CreateMapping(0x100000);
            using var view = mapping.CreateViewAccessor();
            WriteHeader(view, osdArrayOffset: 0x1000, osdArraySize: 2);
            long entry = 0x1000 + OsdEntrySize;

            var wrapper = CreateWrapper();
            Assert.IsTrue(wrapper.IsSharedMemoryAvailable());
            Assert.AreEqual(Version, wrapper.GetSharedMemoryVersionForTest());

            wrapper.ClearOSD();
            Assert.AreEqual("CapFrameX", ReadAscii(view, entry + OsdOwnerOffset, 9), "Slot 1, the first one third-party clients may use.");

            wrapper.ReleaseOSD();
            Assert.AreEqual(0, view.ReadByte(entry + OsdOwnerOffset));
        }

        [TestMethod]
        public void OffsetsOutsideTheViewAreNotFollowed()
        {
            foreach (uint offset in new uint[] { 0xFFFFFF00, 0x100000 - 0x100, 0x00100000 })
            {
                using var mapping = CreateMapping(0x100000);
                using var view = mapping.CreateViewAccessor();
                WriteHeader(view, osdArrayOffset: offset, osdArraySize: 8, appArrayOffset: offset, appArraySize: 8);

                var wrapper = CreateWrapper();
                wrapper.ClearOSD();
                wrapper.ReleaseOSD();
                Assert.AreEqual("unknown", wrapper.GetApiInfo(1));

                for (long position = HeaderBytes; position < view.Capacity; position += 8)
                    Assert.AreEqual(0L, view.ReadInt64(position), $"Offset 0x{offset:X8} made CapFrameX write at 0x{position:X}.");
            }
        }

        [TestMethod]
        public void AnApplicationEntryWithoutTheRingPositionIsNotRead()
        {
            // GetFrameTimesInterval reads dwStatFrameTimeBufPos, the field right behind the ring: an entry
            // that ends with the ring would have it read from beyond its stride, past the view at its end.
            uint[] offsets = RTSSCSharpWrapper.GetAppEntryFrameTimeOffsetsForTest();
            uint processIdOffset = offsets[0], ringOffset = offsets[1], positionOffset = offsets[2];
            const int processId = 4242;
            const uint entryOffset = 0x1000;

            foreach (var (entrySize, expectFrames) in new[] { (positionOffset, false), (positionOffset + 4, true) })
            {
                using var mapping = CreateMapping(0x100000);
                using var view = mapping.CreateViewAccessor();
                WriteHeader(view, osdArrayOffset: 0, osdArraySize: 0, appArrayOffset: entryOffset, appArraySize: 1, appEntrySize: entrySize);
                view.Write(entryOffset + processIdOffset, processId);
                for (uint slot = 0; slot < 1024; slot++)
                    view.Write(entryOffset + ringOffset + slot * 4, 16667u);
                view.Write(entryOffset + positionOffset, 10u);

                float[] frameTimes = CreateWrapper().GetFrameTimesInterval(processId, 1000);

                if (expectFrames)
                    Assert.IsTrue(frameTimes.Length > 0, "An entry that holds the ring position is read.");
                else
                    Assert.AreEqual(0, frameTimes.Length, $"An entry of {entrySize} bytes ends before the ring position.");
            }
        }

        private const int HeaderBytes = 40;

        private static void WriteHeader(MemoryMappedViewAccessor view, uint osdArrayOffset, uint osdArraySize,
            uint appArrayOffset = 0, uint appArraySize = 0, uint appEntrySize = 0x1000)
        {
            view.Write(0, Signature);
            view.Write(4, Version);
            view.Write(8, appEntrySize);
            view.Write(12, appArrayOffset);
            view.Write(16, appArraySize);
            view.Write(20, (uint)OsdEntrySize);
            view.Write(24, osdArrayOffset);
            view.Write(28, osdArraySize);
        }

        private static MemoryMappedFile CreateMapping(long size)
        {
            try
            {
                return MemoryMappedFile.CreateNew(Name, size);
            }
            catch (IOException)
            {
                Assert.Inconclusive("RTSSSharedMemoryV2 exists already: RTSS runs.");
                return null;
            }
        }

        private static string ReadAscii(MemoryMappedViewAccessor view, long position, int length)
        {
            var bytes = new byte[length];
            view.ReadArray(position, bytes, 0, length);
            return Encoding.ASCII.GetString(bytes);
        }

        private static RTSSCSharpWrapper CreateWrapper()
            => new RTSSCSharpWrapper(exception => throw new AssertFailedException(exception.Message));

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
