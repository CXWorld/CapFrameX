using System.Numerics;
using LibreHardwareMonitor.Hardware.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor
{
    [TestClass]
    public class JedecManufacturerTableTest
    {
        [TestMethod]
        public void TheLibraryTableIsBound()
        {
            // Bound by name: a BlackSharp.Hardware.Memory update that renames its generated table fails here.
            Assert.IsTrue(JedecManufacturerTable.IsLibraryTableBound);
            Assert.IsTrue(JedecManufacturerTable.TryGetLibraryName(5, 0xCD, out string name));
            Assert.AreEqual("G Skill Intl", name);
        }

        [TestMethod]
        public void TheSupplementHoldsOnlyEntriesTheLibraryLacks()
        {
            foreach (var entry in JedecManufacturerTable.Supplement)
            {
                // A code carries odd parity in bit 7, as SPD stores it.
                Assert.AreEqual(1, BitOperations.PopCount(entry.Key.Code) % 2, $"bank {entry.Key.Bank} code 0x{entry.Key.Code:X2}");

                Assert.IsFalse(JedecManufacturerTable.TryGetLibraryName(entry.Key.Bank, entry.Key.Code, out string libraryName),
                    $"BlackSharp.Hardware.Memory now names bank {entry.Key.Bank} code 0x{entry.Key.Code:X2} \"{libraryName}\": remove it from the supplement.");
            }
        }

        [TestMethod]
        public void AModuleManufacturerIdCarriesItsBankInTheLowByte()
        {
            Assert.IsTrue(JedecManufacturerTable.TryGetName(0xCD04, out string gSkill));
            Assert.AreEqual("G Skill Intl", gSkill);

            // From the supplement.
            Assert.IsTrue(JedecManufacturerTable.TryGetName(0xD386, out string siliconPower));
            Assert.AreEqual("Silicon Power Computer & Communications", siliconPower);

            Assert.IsFalse(JedecManufacturerTable.TryGetName(0, out _));
            Assert.IsFalse(JedecManufacturerTable.TryGetName(0xFF04, out _));
        }
    }
}
