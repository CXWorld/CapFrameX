using System;
using System.IO;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    /// <summary>
    /// The injected hook is a copy in LocalAppData. Until 2026-12-16 an existing file of the copy's name
    /// was injected as it was, so any process of the user could plant a DLL that the elevated CapFrameX
    /// loaded into games.
    /// </summary>
    [TestClass]
    public class InjectableHookCopyTest
    {
        private string _root;
        private string _source;
        private string _directory;

        [TestInitialize]
        public void Initialize()
        {
            _root = Path.Combine(Path.GetTempPath(), "CfxHookCopyTest_" + Guid.NewGuid().ToString("N"));
            _directory = Path.Combine(_root, "CapFrameX", "hook", "x64");
            Directory.CreateDirectory(_root);
            _source = Path.Combine(_root, "cfx_osd_hook.dll");
            File.WriteAllBytes(_source, new byte[] { 1, 2, 3, 4 });
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [TestMethod]
        public void APlantedFileIsReplacedByTheStagedDll()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllBytes(Path.Combine(_directory, "cfx_osd_hook_tag.dll"), new byte[] { 9, 9 });

            using var copy = InjectableHookCopy.Open(_source, _root, _directory, "cfx_osd_hook_tag.dll");

            Assert.IsNotNull(copy);
            CollectionAssert.AreEqual(File.ReadAllBytes(_source), File.ReadAllBytes(copy.Path));
        }

        [TestMethod]
        public void TheCopyCannotBeChangedOrDeletedWhileItIsHeld()
        {
            using (var copy = InjectableHookCopy.Open(_source, _root, _directory, "cfx_osd_hook_tag.dll"))
            {
                Assert.IsNotNull(copy);
                Assert.ThrowsExactly<IOException>(() => File.WriteAllBytes(copy.Path, new byte[] { 9 }));
                Assert.ThrowsExactly<IOException>(() => File.Delete(copy.Path));
            }

            using var again = InjectableHookCopy.Open(_source, _root, _directory, "cfx_osd_hook_tag.dll");
            Assert.IsNotNull(again, "An unchanged copy is used again.");
        }

        [TestMethod]
        public void AJunctionInThePathIsRefused()
        {
            string elsewhere = Path.Combine(_root, "elsewhere");
            Directory.CreateDirectory(elsewhere);
            Directory.CreateDirectory(Path.Combine(_root, "CapFrameX"));
            CreateJunction(Path.Combine(_root, "CapFrameX", "hook"), elsewhere);

            Assert.IsNull(InjectableHookCopy.Open(_source, _root, _directory, "cfx_osd_hook_tag.dll"));
            Assert.AreEqual(0, Directory.GetFileSystemEntries(elsewhere).Length);
        }

        private static void CreateJunction(string link, string target)
        {
            using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
            mklink.WaitForExit();
            Assert.AreEqual(0, mklink.ExitCode, "mklink /J needs no administrator rights.");
        }
    }
}
