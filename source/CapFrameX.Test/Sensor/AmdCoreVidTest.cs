using LibreHardwareMonitor.Hardware.Cpu;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor
{
    /// <summary>
    /// "Core #n VID" of AMD processors: the encodings of SVI2 and SVI3 and which processor has which.
    /// </summary>
    [TestClass]
    public class AmdCoreVidTest
    {
        /// <summary>
        /// Ryzen 7 9800X3D (family 1Ah, model 44h) on 2027-01-02: idle, all threads, eight cores and one core busy. Then the codes
        /// of its two P-states, 3.0 and 4.7 GHz: the formula of SVI2 would run 4.7 GHz at 0.29 V, below the 0.79 V of 3.0 GHz.
        /// </summary>
        [TestMethod]
        [DataRow(31, 0.400f)]
        [DataRow(173, 1.110f)]
        [DataRow(180, 1.145f)]
        [DataRow(200, 1.245f)]
        [DataRow(121, 0.850f)]
        [DataRow(201, 1.250f)]
        public void AGraniteRidgeReadsWhatItWasMeasuredWith(int vid, float volts)
            => Assert.AreEqual(volts, AmdCoreVid.ToVoltage(0x1A, 0x44, (uint)vid).Value, 0.0001f);

        /// <summary>
        /// LibreHardwareMonitor's issue 1684: a Ryzen 5 7600 and a Ryzen 9 7950X (family 19h, model 61h) showed 0.5 and 0.02 V
        /// where HWiNFO and the program of the board had a plausible core voltage.
        /// </summary>
        [TestMethod]
        [DataRow(168, 0.500f, 1.085f)]
        [DataRow(245, 0.019f, 1.470f)]
        public void ARaphaelNoLongerReadsAFewTenthsOfAVolt(int vid, float former, float volts)
        {
            Assert.AreEqual(former, AmdCoreVid.ToVoltage(0x19, 0x21, (uint)vid).Value, 0.001f, "The formula of SVI2, as a Vermeer has it.");
            Assert.AreEqual(volts, AmdCoreVid.ToVoltage(0x19, 0x61, (uint)vid).Value, 0.0001f);
        }

        [TestMethod]
        [DataRow(0x17, 0xA0, "Mendocino")]
        [DataRow(0x19, 0x11, "Genoa")]
        [DataRow(0x19, 0x18, "Storm Peak")]
        [DataRow(0x19, 0x44, "Rembrandt")]
        [DataRow(0x19, 0x61, "Raphael")]
        [DataRow(0x19, 0x74, "Phoenix")]
        [DataRow(0x19, 0x78, "Phoenix 2")]
        [DataRow(0x19, 0x7C, "Hawk Point")]
        [DataRow(0x19, 0xA0, "Bergamo")]
        [DataRow(0x1A, 0x02, "Turin")]
        [DataRow(0x1A, 0x08, "Shimada Peak")]
        [DataRow(0x1A, 0x24, "Strix Point")]
        [DataRow(0x1A, 0x44, "Granite Ridge")]
        [DataRow(0x1A, 0x60, "Krackan Point")]
        [DataRow(0x1A, 0x70, "Strix Halo")]
        public void AProcessorWithSvi3CountsUp(int family, int model, string name)
        {
            Assert.IsTrue(AmdCoreVid.IsSvi3((uint)family, (uint)model), name);
            Assert.AreEqual(1f, AmdCoreVid.ToVoltage((uint)family, (uint)model, 151).Value, 0.0001f, name);
        }

        [TestMethod]
        [DataRow(0x17, 0x01, "Summit Ridge")]
        [DataRow(0x17, 0x18, "Picasso")]
        [DataRow(0x17, 0x31, "Castle Peak")]
        [DataRow(0x17, 0x60, "Renoir")]
        [DataRow(0x17, 0x71, "Matisse")]
        [DataRow(0x17, 0x90, "Van Gogh")]
        [DataRow(0x19, 0x01, "Milan")]
        [DataRow(0x19, 0x08, "Chagall")]
        [DataRow(0x19, 0x21, "Vermeer")]
        [DataRow(0x19, 0x50, "Cezanne")]
        public void AProcessorWithSvi2CountsDown(int family, int model, string name)
        {
            Assert.IsFalse(AmdCoreVid.IsSvi3((uint)family, (uint)model), name);
            Assert.AreEqual(1f, AmdCoreVid.ToVoltage((uint)family, (uint)model, 88).Value, 0.0001f, name);
            Assert.AreEqual(1.55f, AmdCoreVid.ToVoltage((uint)family, (uint)model, 0).Value, 0.0001f, name);
        }

        // Nothing says how Zen 6 encodes it. AMD's reference for its servers (58264) has the field of the VID as reserved.
        [TestMethod]
        [DataRow(0x1A, 0x51)]
        [DataRow(0x1A, 0x88)]
        [DataRow(0x1A, 0xE0)]
        [DataRow(0x1B, 0x00)]
        public void AProcessorNobodyComparedKeepsItsValue(int family, int model)
            => Assert.IsFalse(AmdCoreVid.IsSvi3((uint)family, (uint)model));

        // A read that fails gives 0, which showed 1.55 V before and would be 0.245 V.
        [TestMethod]
        public void NoCodeIsNoVoltage()
            => Assert.IsNull(AmdCoreVid.ToVoltage(0x1A, 0x44, 0));
    }
}
