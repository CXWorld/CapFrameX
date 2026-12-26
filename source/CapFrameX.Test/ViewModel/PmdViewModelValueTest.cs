using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ViewModel
{
    [TestClass]
    public class PmdViewModelValueTest
    {
        [TestMethod]
        [DataRow(double.NaN, 0, " W", "–")]
        [DataRow(262.4, 0, " W", "262 W")]
        [DataRow(1.8244, 2, "", "1.82")]
        public void AMissingValueIsADash(double value, int digits, string unit, string expected)
            => Assert.AreEqual(expected, PmdViewModel.FormatValue(value, digits, unit));
    }
}
