using CapFrameX.Overlay;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Overlay
{
    [TestClass]
    public class OverlayLimitValueTest
    {
        [TestMethod]
        [DataRow("16,7", "16.7")]
        [DataRow("16.7", "16.7")]
        [DataRow("-5", "-5")]
        [DataRow("", "")]
        [DataRow(null, null)]
        public void ALimit_TakesADecimalComma(string typed, string expected)
        {
            // The renderers read the limits with a point, in every language.
            var entry = new OverlayEntryWrapper("Frametime") { UpperLimitValue = typed, LowerLimitValue = typed };

            Assert.AreEqual(expected, entry.UpperLimitValue);
            Assert.AreEqual(expected, entry.LowerLimitValue);
        }
    }
}
