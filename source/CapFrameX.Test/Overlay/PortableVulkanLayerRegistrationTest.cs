using CapFrameX.Overlay;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The order of copy, script and cleanup when the portable version registers or unregisters its layers,
    /// and what the script removes. The registry of this machine is never changed.
    /// </summary>
    [TestClass]
    public class PortableVulkanLayerRegistrationTest
    {
        private const string LayerFolder = @"D:\Portable\vulkan";
        private const string CopyRoot = @"C:\ProgramData\CapFrameX\VulkanLayer";

        private string _root;
        private string _oldCopy;
        private string _newCopy;

        [TestInitialize]
        public void Initialize()
        {
            _root = Path.Combine(Path.GetTempPath(), "CfxVulkanRegistrationTest_" + Guid.NewGuid().ToString("N"));
            _oldCopy = Directory.CreateDirectory(Path.Combine(_root, "old")).FullName;
            _newCopy = Path.Combine(_root, "new");
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_root, true);

        private string Prepare(string layerFolder, out string problem)
        {
            problem = null;
            return Directory.CreateDirectory(_newCopy).FullName;
        }

        private static string FailToPrepare(string layerFolder, out string problem)
        {
            problem = "no access";
            return null;
        }

        private void RemoveCopies(string keep) => PortableVulkanLayerCopy.RemoveCopies(_root, keep);

        private static VulkanLayerScriptResult Exit(int? code) => new(code, code == null, "", "");

        [TestMethod]
        public void Register_KeepsTheFormerCopyUntilTheScriptSucceeded()
        {
            bool formerCopyExisted = false;
            var result = PortableVulkanLayerRegistration.Register(LayerFolder, Prepare, script =>
            {
                formerCopyExisted = Directory.Exists(_oldCopy);
                return Exit(0);
            }, () => true, RemoveCopies);

            Assert.IsTrue(result.Succeeded);
            Assert.IsTrue(formerCopyExisted, "Games load the former copy while the script runs.");
            Assert.IsFalse(Directory.Exists(_oldCopy));
            Assert.IsTrue(Directory.Exists(_newCopy));
        }

        [TestMethod]
        [DataRow(1, true, DisplayName = "The script failed")]
        [DataRow(null, true, DisplayName = "The script timed out")]
        [DataRow(0, false, DisplayName = "The registry does not name the new copy")]
        public void Register_AFailureLeavesTheFormerCopy(int? exitCode, bool isRegistered)
        {
            var result = PortableVulkanLayerRegistration.Register(LayerFolder, Prepare, _ => Exit(exitCode), () => isRegistered, RemoveCopies);

            Assert.IsFalse(result.Succeeded);
            Assert.IsTrue(Directory.Exists(_oldCopy));
        }

        [TestMethod]
        public void WithoutACopyTheScriptDoesNotRun()
        {
            Func<string, VulkanLayerScriptResult> script = _ => throw new AssertFailedException("The script ran.");

            Assert.AreEqual("no access", PortableVulkanLayerRegistration.Register(LayerFolder, FailToPrepare, script, () => true, RemoveCopies).CopyProblem);
            Assert.AreEqual("no access", PortableVulkanLayerRegistration.Unregister(LayerFolder, FailToPrepare, script, () => false, RemoveCopies).CopyProblem);
            Assert.IsTrue(Directory.Exists(_oldCopy));
        }

        [TestMethod]
        public void Unregister_DeletesEveryCopy()
        {
            var result = PortableVulkanLayerRegistration.Unregister(LayerFolder, Prepare, _ => Exit(0), () => false, RemoveCopies);

            Assert.IsTrue(result.Succeeded);
            Assert.AreEqual(0, Directory.GetDirectories(_root).Length);
        }

        [TestMethod]
        [DataRow(1, false)]
        [DataRow(0, true)]
        public void Unregister_AFailureLeavesTheCopies(int exitCode, bool isRegistered)
        {
            var result = PortableVulkanLayerRegistration.Unregister(LayerFolder, Prepare, _ => Exit(exitCode), () => isRegistered, RemoveCopies);

            Assert.IsFalse(result.Succeeded);
            Assert.IsTrue(Directory.Exists(_oldCopy));
        }

        [TestMethod]
        [DataRow(CopyRoot + @"\0123456789ab\cfx_osd_vklayer.json", VulkanLayerRegistryLocation.Machine64, true)]
        [DataRow(CopyRoot + @"\0123456789ab\x86\cfx_osd_vklayer.json", VulkanLayerRegistryLocation.Machine32, true)]
        [DataRow(LayerFolder + @"\cfx_osd_vklayer.json", VulkanLayerRegistryLocation.Machine64, true)]
        [DataRow(@"D:\Portable\vulkan2\cfx_osd_vklayer.json", VulkanLayerRegistryLocation.Machine64, false)]
        [DataRow(@"C:\Program Files\CapFrameX\vulkan\cfx_osd_vklayer.json", VulkanLayerRegistryLocation.Machine64, false)]
        [DataRow(LayerFolder + @"\cfx_osd_vklayer.json", VulkanLayerRegistryLocation.CurrentUser, false)]
        public void OnlyLayersOfThePortableVersionCount(string manifest, VulkanLayerRegistryLocation location, bool expected)
        {
            VulkanLayerRegistryEntry[] entries = [new(location, manifest, true, true, VulkanLayerLibraryBitness.X64, "3")];

            Assert.AreEqual(expected, PortableVulkanLayerRegistration.IsRegistered(entries, LayerFolder, CopyRoot));
        }

        [TestMethod]
        public void Script_Unregister_PlansOnlyTheLayersOfThePortableVersion()
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string copy = Path.Combine(programData, "CapFrameX", "VulkanLayer", "0123456789ab", "cfx_osd_vklayer.json");
            string direct = LayerFolder + @"\cfx_osd_vklayer.json";
            string installed = @"C:\Program Files\CapFrameX\vulkan\cfx_osd_vklayer.json";
            string foreign = Path.Combine(programData, "CapFrameX", "VulkanLayer", "other_layer.json");

            var result = RunWithRegistrations([copy, direct, installed, foreign]);

            Assert.AreEqual(0, result.ExitCode, result.Output + result.Error);
            StringAssert.Contains(result.Output, "remove LocalMachine Registry64: " + copy);
            StringAssert.Contains(result.Output, "remove LocalMachine Registry64: " + direct);
            Assert.IsFalse(result.Output.Contains(installed), result.Output);
            Assert.IsFalse(result.Output.Contains(foreign), result.Output);
            StringAssert.Contains(result.Output, "Validation only");
        }

        [TestMethod]
        public void Script_Unregister_WithoutARegistrationSucceeds()
        {
            var result = RunWithRegistrations([], validateOnly: false);

            Assert.AreEqual(0, result.ExitCode, result.Output + result.Error);
            StringAssert.Contains(result.Output, "nothing changed");
        }

        /// <summary>
        /// Runs the script with HKLM redirected, for its process alone, to a key of its own below HKCU.
        /// </summary>
        private VulkanLayerScriptResult RunWithRegistrations(string[] manifests, bool validateOnly = true)
        {
            string key = @"Software\CapFrameX.Test_" + Guid.NewGuid().ToString("N");
            string script = Path.Combine(FindRepositoryRoot(), "source", "CapFrameX.OSD.Integration", PortableVulkanLayerCheck.ScriptFileName);
            string wrapper = Path.Combine(_root, "redirected.ps1");
            // Modules and known folders are read from HKLM, so they have to be loaded before it is redirected.
            File.WriteAllText(wrapper, $$"""
                $ErrorActionPreference = 'Stop'
                Import-Module Microsoft.PowerShell.Management, Microsoft.PowerShell.Utility
                [void][Environment]::GetFolderPath('CommonApplicationData')
                Add-Type -Namespace Cfx -Name Native -MemberDefinition '[DllImport("advapi32.dll")] public static extern int RegOverridePredefKey(IntPtr key, IntPtr target);'
                $target = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('{{key}}')
                if ([Cfx.Native]::RegOverridePredefKey([IntPtr]::new(-2147483646), $target.Handle.DangerousGetHandle()) -ne 0) { throw 'HKLM is not redirected.' }
                & '{{script}}' -Unregister -LayerFolder '{{LayerFolder}}' {{(validateOnly ? "-ValidateOnly" : "")}}
                exit $LASTEXITCODE
                """);
            try
            {
                using (var layers = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key + @"\SOFTWARE\Khronos\Vulkan\ImplicitLayers"))
                {
                    foreach (string manifest in manifests)
                        layers.SetValue(manifest, 0, Microsoft.Win32.RegistryValueKind.DWord);
                }

                return VulkanLayerRegistrationScript.Run(wrapper, TimeSpan.FromSeconds(60));
            }
            finally
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
            }
        }

        private static string FindRepositoryRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CapFrameX.sln")))
                dir = dir.Parent;

            Assert.IsNotNull(dir, "Could not find CapFrameX.sln above the test output.");
            return dir.FullName;
        }
    }
}
