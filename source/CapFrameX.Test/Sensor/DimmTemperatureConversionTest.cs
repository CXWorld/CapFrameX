using System;
using System.Reflection;
using BlackSharp.Hardware.Memory.Hardware;
using LibreHardwareMonitor.Hardware.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor
{
    [TestClass]
    public class DimmTemperatureConversionTest
    {
        [TestMethod]
        public void TemperatureConversionMatchesTheLibrary()
        {
            // DimmTemperatureReader reads the temperature register itself and converts like the
            // library's internal converter.
            Type converter = typeof(MemoryHardware).Assembly.GetType("BlackSharp.Hardware.Memory.Reading.SPDTemperatureConverter", throwOnError: true);
            MethodInfo convert = converter.GetMethod("ConvertTemperature", BindingFlags.Public | BindingFlags.Static);

            for (int raw = 0; raw <= ushort.MaxValue; raw++)
            {
                float expected = (float)(double)convert.Invoke(null, new object[] { (ushort)raw });
                Assert.AreEqual(expected, DimmTemperatureReader.ConvertTemperature((ushort)raw), $"raw 0x{raw:X4}");
            }

            Assert.AreEqual(37.75f, DimmTemperatureReader.ConvertTemperature(0x025C));
        }
    }
}
