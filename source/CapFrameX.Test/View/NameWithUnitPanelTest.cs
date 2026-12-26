using CapFrameX.View.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    [TestClass]
    public class NameWithUnitPanelTest
    {
        [TestMethod]
        [DataRow(80, 22, double.PositiveInfinity, 80, 22, "unlimited")]
        [DataRow(80, 22, 102, 80, 22, "just fits")]
        [DataRow(80, 22, 70, 48, 22, "the name is shortened")]
        [DataRow(80, 22, 40, 18, 22, "one letter of the name is left")]
        [DataRow(80, 22, 39, 39, 0, "the name is worth more than the unit")]
        [DataRow(10, 22, 31, 10, 0, "a short name needs no more than itself")]
        [DataRow(80, 0, 30, 30, 0, "no unit")]
        [DataRow(80, 22, 0, 0, 0, "no room")]
        public void TheNameGivesWayBeforeTheUnit(double name, double unit, double available, double expectedName, double expectedUnit, string reason)
            => Assert.AreEqual((expectedName, expectedUnit), NameWithUnitPanel.Share(name, unit, available), reason);
    }
}
