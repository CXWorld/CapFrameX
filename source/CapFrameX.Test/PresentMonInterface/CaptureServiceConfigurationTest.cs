using CapFrameX.PresentMonInterface;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.Linq;

namespace CapFrameX.Test.PresentMonInterface
{
    [TestClass]
    public class CaptureServiceConfigurationTest
    {
        [TestMethod]
        public void ParseVersionFromAppName_BundledName_ReturnsVersionWithoutArchitecture()
        {
            Assert.AreEqual("2.6.2", CaptureServiceConfiguration.ParseVersionFromAppName(CaptureServiceConfiguration.PresentMonAppName));
            Assert.AreEqual("2.6.0", CaptureServiceConfiguration.ParseVersionFromAppName("PresentMon-2.6.0-x64"));
        }

        [TestMethod]
        public void ParseVersionFromAppName_NoVersion_ReturnsNull()
        {
            Assert.IsNull(CaptureServiceConfiguration.ParseVersionFromAppName("PresentMon-x64"));
            Assert.IsNull(CaptureServiceConfiguration.ParseVersionFromAppName(null));
        }

        [TestMethod]
        [DataRow(@"..\..\Windows\x", DisplayName = "back slashes")]
        [DataRow("../../x", DisplayName = "forward slashes")]
        [DataRow(@"C:\Windows\x", DisplayName = "absolute path")]
        [DataRow("x:stream", DisplayName = "alternate data stream")]
        [DataRow("a|b<c>\"d*", DisplayName = "other invalid characters")]
        [DataRow(null, DisplayName = "none")]
        public void GetCaptureFilename_AProcessNameNeverLeavesTheFileName(string processName)
        {
            // A record's process name comes from its file, also from a cloud download, and the elevated
            // app saves cuts and aggregations under this name.
            string fileName = CaptureServiceConfiguration.GetCaptureFilename(processName, new DateTime(2026, 12, 17, 20, 30, 0));

            Assert.AreEqual(fileName, System.IO.Path.GetFileName(fileName));
            Assert.AreEqual(-1, fileName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()), fileName);
            StringAssert.StartsWith(fileName, "CapFrameX-");
            StringAssert.EndsWith(fileName, ".exe-2026-12-17T203000.json");
        }

        [TestMethod]
        [DataRow("vkcube", DisplayName = "without extension (capture)")]
        [DataRow("vkcube.exe", DisplayName = "with extension (aggregation)")]
        [DataRow("vkcube.EXE", DisplayName = "upper case extension")]
        public void GetCaptureFilename_NamesTheExtensionOnce(string processName)
        {
            // The aggregation passes the process name of a record, which ends in .exe: its file was named
            // "CapFrameX-vkcube.exe.exe-...".
            Assert.AreEqual("CapFrameX-vkcube.exe-2026-12-17T205704.json",
                CaptureServiceConfiguration.GetCaptureFilename(processName, new DateTime(2026, 12, 17, 20, 57, 4)));
        }

        [TestMethod]
        public void GetCaptureFilename_PadsTheTimeOfDay()
        {
            Assert.AreEqual("CapFrameX-game.exe-2026-10-15T101704.json",
                CaptureServiceConfiguration.GetCaptureFilename("game", new DateTime(2026, 10, 15, 10, 17, 4)));
            Assert.AreEqual("CapFrameX-game.exe-2026-01-05T000000.json",
                CaptureServiceConfiguration.GetCaptureFilename("game", new DateTime(2026, 1, 5)));
        }

        [TestMethod]
        public void GetCaptureFilename_DifferentTimesOfADay_GiveDifferentNames()
        {
            // Unpadded, all three read "T11111", so a later capture overwrote an earlier one.
            var names = new[]
            {
                new DateTime(2026, 10, 15, 1, 11, 11),
                new DateTime(2026, 10, 15, 11, 1, 11),
                new DateTime(2026, 10, 15, 11, 11, 1),
            }.Select(time => CaptureServiceConfiguration.GetCaptureFilename("game", time)).ToArray();

            Assert.AreEqual(3, names.Distinct().Count(), string.Join(", ", names));
        }

        [TestMethod]
        public void FormatFileTimestamp_IgnoresTheCurrentCulture()
        {
            var previous = CultureInfo.CurrentCulture;
            try
            {
                // The Thai culture counts years in the Buddhist era (2026 is 2569).
                CultureInfo.CurrentCulture = new CultureInfo("th-TH");
                Assert.AreEqual("2026-10-15T101704",
                    CaptureServiceConfiguration.FormatFileTimestamp(new DateTime(2026, 10, 15, 10, 17, 4)));
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }
    }
}
