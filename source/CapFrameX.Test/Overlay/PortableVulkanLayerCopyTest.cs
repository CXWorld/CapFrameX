using System;
using System.Diagnostics;
using System.IO;
using CapFrameX.Overlay;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The portable version registers a copy of its Vulkan layers in a folder only administrators can change,
    /// because it may run from a folder any program of the user can write. Until 2026-12-16 it registered its
    /// own folder. Securing %ProgramData% needs administrator rights, so these tests cover the copy itself.
    /// </summary>
    [TestClass]
    public class PortableVulkanLayerCopyTest
    {
        private string _root;
        private string _layers;

        [TestInitialize]
        public void Initialize()
        {
            _root = Path.Combine(Path.GetTempPath(), "CfxVulkanCopyTest_" + Guid.NewGuid().ToString("N"));
            _layers = Path.Combine(_root, "vulkan");
            Directory.CreateDirectory(Path.Combine(_layers, "x86"));
            File.WriteAllText(Path.Combine(_layers, "cfx_osd_vklayer.json"), "{ \"x64\": true }");
            File.WriteAllBytes(Path.Combine(_layers, "cfx_osd_vklayer.dll"), new byte[] { 1, 2, 3 });
            File.WriteAllBytes(Path.Combine(_layers, "x86", "cfx_osd_vklayer.dll"), new byte[] { 4, 5, 6 });
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [TestMethod]
        public void TheCopyHoldsExactlyTheLayerFolder()
        {
            string target = Path.Combine(_root, "copy");

            Assert.IsTrue(PortableVulkanLayerCopy.CopyVerified(_layers, target, out string problem), problem);

            CollectionAssert.AreEqual(new byte[] { 4, 5, 6 }, File.ReadAllBytes(Path.Combine(target, "x86", "cfx_osd_vklayer.dll")));
            Assert.AreEqual("{ \"x64\": true }", File.ReadAllText(Path.Combine(target, "cfx_osd_vklayer.json")));
        }

        [TestMethod]
        public void AChangedOrExtraFileInTheCopyIsReplaced()
        {
            string target = Path.Combine(_root, "copy");
            PortableVulkanLayerCopy.CopyVerified(_layers, target, out _);
            File.WriteAllBytes(Path.Combine(target, "cfx_osd_vklayer.dll"), new byte[] { 9 });
            File.WriteAllText(Path.Combine(target, "planted.dll"), "x");

            Assert.IsTrue(PortableVulkanLayerCopy.CopyVerified(_layers, target, out string problem), problem);

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(target, "cfx_osd_vklayer.dll")));
            Assert.IsFalse(File.Exists(Path.Combine(target, "planted.dll")));
        }

        [TestMethod]
        public void ACopyBehindAJunctionIsReplacedWithoutTouchingItsTarget()
        {
            string elsewhere = Path.Combine(_root, "elsewhere");
            Directory.CreateDirectory(elsewhere);
            File.WriteAllText(Path.Combine(elsewhere, "keep.txt"), "keep");
            string target = Path.Combine(_root, "copy");
            CreateJunction(target, elsewhere);

            Assert.IsTrue(PortableVulkanLayerCopy.CopyVerified(_layers, target, out string problem), problem);

            Assert.IsFalse((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0, "The junction was replaced by a real folder.");
            Assert.IsTrue(File.Exists(Path.Combine(elsewhere, "keep.txt")));
            Assert.IsFalse(File.Exists(Path.Combine(elsewhere, "cfx_osd_vklayer.dll")));
        }

        [TestMethod]
        public void TheTagChangesWithTheContentsAndNamesOfTheLayers()
        {
            string tag = PortableVulkanLayerCopy.ComputeTag(_layers);
            Assert.AreEqual(tag, PortableVulkanLayerCopy.ComputeTag(_layers));

            File.WriteAllBytes(Path.Combine(_layers, "x86", "cfx_osd_vklayer.dll"), new byte[] { 4, 5, 7 });
            string changedContent = PortableVulkanLayerCopy.ComputeTag(_layers);
            Assert.AreNotEqual(tag, changedContent);

            File.Move(Path.Combine(_layers, "cfx_osd_vklayer.json"), Path.Combine(_layers, "other.json"));
            Assert.AreNotEqual(changedContent, PortableVulkanLayerCopy.ComputeTag(_layers));
        }

        private static void CreateJunction(string link, string target)
        {
            using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
            mklink.WaitForExit();
            Assert.AreEqual(0, mklink.ExitCode, "mklink /J needs no administrator rights.");
        }
    }
}
