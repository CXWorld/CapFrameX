using System;
using System.Linq;
using LibreHardwareMonitor.PawnIo;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor
{
    [TestClass]
    public class IntelGpuTemperatureTest
    {
        // Containers read on a Core Ultra X7 358H (Arc B390), upper half: GT_MAX, GT_MIN, VPU/Media.
        private const uint AwakeAt79Degrees = 0x4F4B_4C50;
        private const uint AwakeAt73Degrees = 0x4946_4650;
        private const uint AsleepWithHotCpuCores = 0x4600_4D50;

        [TestMethod]
        public void TryDecode_GraphicsAwake_ReturnsTheHighestTemperature()
        {
            Assert.IsTrue(IntelGpuTemperature.TryDecode(AwakeAt79Degrees, out float celsius));
            Assert.AreEqual(79f, celsius);
        }

        [TestMethod]
        [DataRow(AsleepWithHotCpuCores, DisplayName = "Powered down: GT_MIN reads 0")]
        [DataRow(0x0000_0000u, DisplayName = "Empty container")]
        [DataRow(0xFFFF_FFFFu, DisplayName = "Bus error")]
        [DataRow(0x2829_0000u, DisplayName = "GT_MAX below GT_MIN")]
        public void TryDecode_NoGraphicsTemperature_IsRejected(uint sample)
        {
            Assert.IsFalse(IntelGpuTemperature.TryDecode(sample, out _));
        }

        [TestMethod]
        public void GetSampleOffset_PointsAtTheUpperHalfOfTheContainer()
        {
            // Intel-PMT names the containers after their offset: the Panther Lake region starts at
            // 0x82E8, and the one with GT_MIN and GT_MAX is "0x8360".
            int container = IntelGpuTemperature.Layouts.Single(layout => layout.Guid == 0x03086000).Container;

            Assert.AreEqual(0x8360 + 4, IntelGpuTemperature.GetSampleOffset(0x82E8, container));
        }

        [TestMethod]
        public void TryRead_GraphicsNeverAwake_HasNoReading()
        {
            var temperature = new IntelGpuTemperature(() => AsleepWithHotCpuCores, () => { }, new ManualTime());

            Assert.IsFalse(temperature.TryRead(out _));
        }

        [TestMethod]
        public void TryRead_GraphicsFallsAsleep_HoldsTheLastReadingForALimitedTime()
        {
            uint? sample = AwakeAt79Degrees;
            var time = new ManualTime();
            var temperature = new IntelGpuTemperature(() => sample, () => { }, time);
            Assert.IsTrue(temperature.TryRead(out _));

            sample = AsleepWithHotCpuCores;
            time.Advance(IntelGpuTemperature.HoldTime);
            Assert.IsTrue(temperature.TryRead(out float held));
            Assert.AreEqual(79f, held);

            time.Advance(TimeSpan.FromMilliseconds(1));
            Assert.IsFalse(temperature.TryRead(out _));

            sample = AwakeAt73Degrees;
            Assert.IsTrue(temperature.TryRead(out float fresh));
            Assert.AreEqual(73f, fresh);
        }

        [TestMethod]
        public void TryRead_EachValidSampleRestartsTheHoldTime()
        {
            uint? sample = AwakeAt79Degrees;
            var time = new ManualTime();
            var temperature = new IntelGpuTemperature(() => sample, () => { }, time);
            temperature.TryRead(out _);

            time.Advance(IntelGpuTemperature.HoldTime);
            sample = AwakeAt73Degrees;
            temperature.TryRead(out _);

            time.Advance(IntelGpuTemperature.HoldTime);
            sample = null; // the module refused the read
            Assert.IsTrue(temperature.TryRead(out float held));
            Assert.AreEqual(73f, held);
        }

        private sealed class ManualTime : TimeProvider
        {
            private long _timestamp;

            public override long TimestampFrequency => TimeSpan.TicksPerSecond;

            public override long GetTimestamp() => _timestamp;

            public void Advance(TimeSpan time) => _timestamp += time.Ticks;
        }
    }
}
