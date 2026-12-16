using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// Any process of the session can create RTSSSharedMemoryV2 while RTSS is not running. Until
    /// 2026-12-16 CapFrameX took the array offsets, entry sizes and counts of its header as they were
    /// and wrote the OSD text wherever they pointed, inside the elevated process.
    /// </summary>
    [TestClass]
    public class RtssSharedMemoryViewTest
    {
        private const ulong View = 0x10000;

        [TestMethod]
        public void AnEntryInsideTheViewIsUsed()
        {
            Assert.IsTrue(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, 0x100, 3, 0x200, 0x40));
            Assert.IsTrue(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, 0, 0x7F, 0x200, 0x200), "The last entry ends at the end of the view.");
        }

        [TestMethod]
        public void AnEntryThatLeavesTheViewIsRefused()
        {
            Assert.IsFalse(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, 0, 0x80, 0x200, 0x200));
            Assert.IsFalse(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, 0xFFFFFF00, 0, 0x200, 0x40));
        }

        [TestMethod]
        public void OffsetsThatWouldWrapAroundAreRefused()
        {
            Assert.IsFalse(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, 0x100, 0xFFFFFFFF, 0xFFFFFFFF, 0x40));
            Assert.IsFalse(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, 0x100, 0x00100001, 0x1000, 0x40),
                "0x100001 * 0x1000 wraps to 0x1000 in 32 bits.");
        }

        [TestMethod]
        public void TheLargestOffsetIndexAndStrideStayWithinSixtyFourBits()
        {
            // All three are DWORDs: offset + index * stride + stride is at most 2^64 - 1. A view of exactly that size
            // holds the entry and one byte smaller does not; a sum that wrapped would be small and pass both.
            Assert.IsTrue(RTSSCSharpWrapper.IsSharedMemoryEntryInView(ulong.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, 0x40));
            Assert.IsFalse(RTSSCSharpWrapper.IsSharedMemoryEntryInView(ulong.MaxValue - 1, uint.MaxValue, uint.MaxValue, uint.MaxValue, 0x40));
            Assert.IsFalse(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, uint.MaxValue, uint.MaxValue, uint.MaxValue, 0x40));
        }

        [TestMethod]
        public void AnEntryShorterThanTheFieldsUsedIsRefused()
        {
            Assert.IsFalse(RTSSCSharpWrapper.IsSharedMemoryEntryInView(View, 0x100, 0, 0x20, 0x40));
        }
    }
}
