using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.SystemInfo.NetStandard;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Bar = CapFrameX.Contracts.Data.EResizableBarStatus;
using Status = CapFrameX.Contracts.Data.ESystemInfoTertiaryStatus;

namespace CapFrameX.Test.Sensor
{
    [TestClass]
    public class ResizableBarEvaluationTest
    {
        private const ulong MiB = 1024 * 1024;

        // An Arc B390 (Core Ultra X7 358H) as the probes read it: 256 MiB BAR, 128 MiB dedicated.
        private static readonly GpuBarReading ArcPci = Gpu(0x8086, 0xB080, 256, false);
        private static readonly GpuBarReading ArcD3D = Gpu(0x8086, 0xB080, 0, false, integrated: true);
        private static readonly GpuBarReading ArcVulkan = Gpu(0x8086, 0xB080, 18394, true, integrated: true);

        // As the GPU classes of the sensor library name them.
        private static readonly SelectedGpu ArcSelected = new SelectedGpu { DeviceId = @"PCI\VEN_8086&DEV_B080", IsIntegrated = true };
        private static readonly SelectedGpu CardSelected = new SelectedGpu
        { DeviceId = @"\\?\PCI#VEN_10DE&DEV_2C02&SUBSYS_89F41043&REV_A1#4&2283f625&0&0019#{1ca05180-a699-450a-9a0c-de4fbe3ddd89}" };

        [TestMethod]
        public void AnIntegratedGpuAlone_IsNotApplicable()
        {
            // Before the sensor service is ready there is no selection yet.
            foreach (var selected in new[] { null, ArcSelected })
            {
                var result = ResizableBarEvaluation.Evaluate(new[] { ArcPci }, new[] { ArcD3D }, new[] { ArcVulkan }, selected);

                Assert.AreEqual(Bar.NotApplicable, result.Status);
                Assert.AreEqual(Status.Error, result.HardwareStatus);
                Assert.AreEqual(Status.Error, result.D3DStatus);
                Assert.AreEqual(Status.Error, result.VulkanStatus);
                Assert.AreEqual(0UL, result.VulkanSize);
            }
        }

        [TestMethod]
        [DataRow(false, Bar.Disabled)]
        [DataRow(true, Bar.Enabled)]
        public void BesideAnIntegratedGpu_TheStatusFollowsTheSelectedAdapter(bool cardUsesIt, Bar cardStatus)
        {
            ulong size = cardUsesIt ? 16384UL : 256UL;
            ResizableBarEvaluation Evaluate(SelectedGpu selected) => ResizableBarEvaluation.Evaluate(
                new[] { ArcPci, Gpu(0x10DE, 0x2C02, size, cardUsesIt) },
                new[] { ArcD3D, Gpu(0x10DE, 0x2C02, size, cardUsesIt) },
                new[] { ArcVulkan, Gpu(0x10DE, 0x2C02, size, cardUsesIt, integrated: false) }, selected);

            var card = Evaluate(CardSelected);
            Assert.AreEqual(cardStatus, card.Status);
            Assert.AreEqual(size * MiB, card.HardwareSize);
            Assert.AreEqual(size * MiB, card.D3DSize);
            Assert.AreEqual(size * MiB, card.VulkanSize);

            Assert.AreEqual(Bar.NotApplicable, Evaluate(ArcSelected).Status);
            Assert.AreEqual(cardStatus, Evaluate(null).Status);
        }

        [TestMethod]
        public void OfTwoCards_OnlyTheSelectedOneCounts()
        {
            var with = Gpu(0x10DE, 0x2C02, 16384, true, integrated: false);
            var without = Gpu(0x1002, 0x731F, 256, false, integrated: false);
            Bar StatusFor(string deviceId) => ResizableBarEvaluation.Evaluate(new[] { with, without }, new[] { with, without },
                new[] { with, without }, new SelectedGpu { DeviceId = deviceId }).Status;

            Assert.AreEqual(Bar.Enabled, StatusFor("VEN_10DE&DEV_2C02"));
            Assert.AreEqual(Bar.Disabled, StatusFor("VEN_1002&DEV_731F"));
        }

        [TestMethod]
        public void AnIntegratedGpuVulkanDoesNotList_IsKnownFromTheDriver()
        {
            Assert.AreEqual(Bar.NotApplicable, ResizableBarEvaluation.Evaluate(new[] { ArcPci }, new[] { ArcD3D }, null, null).Status);
            Assert.AreEqual(Bar.NotApplicable, ResizableBarEvaluation.Evaluate(new[] { ArcPci }, null, null, ArcSelected).Status);
        }

        [TestMethod]
        public void ACardVulkanCallsDiscrete_StaysACardWhateverDirect3DSays()
        {
            var result = ResizableBarEvaluation.Evaluate(
                new[] { Gpu(0x8086, 0xE20B, 12288, true) },
                new[] { Gpu(0x8086, 0xE20B, 12288, true, integrated: true) },
                new[] { Gpu(0x8086, 0xE20B, 12288, true, integrated: false) }, null);

            Assert.AreEqual(Bar.Enabled, result.Status);
        }

        [TestMethod]
        public void ASelectionWithoutADeviceId_IsStillKnownAsIntegratedOrNot()
        {
            var card = Gpu(0x1002, 0x731F, 16384, true, integrated: false);
            Bar StatusFor(bool integrated) => ResizableBarEvaluation.Evaluate(new[] { card }, new[] { card }, new[] { card },
                new SelectedGpu { IsIntegrated = integrated }).Status;

            Assert.AreEqual(Bar.NotApplicable, StatusFor(true));
            Assert.AreEqual(Bar.Enabled, StatusFor(false));
        }

        [TestMethod]
        public void WithoutAReadingOfTheAdapter_TheStatusIsUnknown()
        {
            Assert.AreEqual(Bar.Unknown, ResizableBarEvaluation.Evaluate(null, null, null, null).Status);
            Assert.AreEqual(Bar.Unknown, ResizableBarEvaluation.Evaluate(new[] { ArcPci }, new[] { ArcD3D }, new[] { ArcVulkan }, CardSelected).Status);
            Assert.AreEqual(Bar.Unknown, ResizableBarEvaluation.Unread.Status);
        }

        [TestMethod]
        [DataRow(Status.Enabled, Status.Enabled, Status.Enabled, Bar.Enabled)]
        [DataRow(Status.Enabled, Status.Enabled, Status.Disabled, Bar.Partial)]
        [DataRow(Status.Enabled, Status.Disabled, Status.Enabled, Bar.Partial)]
        [DataRow(Status.Enabled, Status.Disabled, Status.Disabled, Bar.Disabled)]
        [DataRow(Status.Disabled, Status.Enabled, Status.Enabled, Bar.Disabled)]
        [DataRow(Status.Disabled, Status.Error, Status.Error, Bar.Disabled)]
        [DataRow(Status.Enabled, Status.Enabled, Status.Error, Bar.Enabled)]
        [DataRow(Status.Error, Status.Disabled, Status.Enabled, Bar.Partial)]
        [DataRow(Status.Enabled, Status.Error, Status.Error, Bar.Unknown)]
        public void TheThreeReadings_GiveOneStatus(Status hardware, Status d3d, Status vulkan, Bar expected)
            => Assert.AreEqual(expected, ResizableBarEvaluation.Combine(hardware, d3d, vulkan));

        [TestMethod]
        [DataRow(@"PCI\VEN_8086&DEV_B080&SUBSYS_14DB1462&REV_04", true, 0x8086u, 0xB080u)]
        [DataRow(@"pci\ven_10de&dev_2c02", true, 0x10DEu, 0x2C02u)]
        [DataRow(@"\\?\PCI#VEN_1002&DEV_731F&SUBSYS_57051682&REV_C4#6&e539058&0&00000019#", true, 0x1002u, 0x731Fu)]
        [DataRow(@"ROOT\DISPLAY", false, 0u, 0u)]
        [DataRow(null, false, 0u, 0u)]
        public void VendorAndDevice_AreReadFromTheHardwareId(string hardwareId, bool expected, uint vendor, uint device)
        {
            Assert.AreEqual(expected, ResizableBarEvaluation.TryParsePciId(hardwareId, out var vendorId, out var deviceId));
            Assert.AreEqual(vendor, vendorId);
            Assert.AreEqual(device, deviceId);
        }

        [TestMethod]
        [DataRow(Bar.Enabled, "Enabled")]
        [DataRow(Bar.Partial, "Partial")]
        [DataRow(Bar.Disabled, "Disabled")]
        [DataRow(Bar.NotApplicable, "Not applicable")]
        [DataRow(Bar.Unknown, "")]
        public void ACaptureFile_KeepsItsWords(Bar status, string expected)
            => Assert.AreEqual(expected, RecordManager.DescribeResizableBar(status));

        private static GpuBarReading Gpu(uint vendor, uint device, ulong sizeMiB, bool inUse, bool? integrated = null)
            => new GpuBarReading { VendorId = vendor, DeviceId = device, Size = sizeMiB * MiB, InUse = inUse, IsIntegrated = integrated };
    }
}
