using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using CapFrameX.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Configuration
{
    [TestClass]
    public class AppDependencyCheckerTest
    {
        private string _dotNetBasePath;

        [TestInitialize]
        public void Initialize()
        {
            _dotNetBasePath = Path.Combine(
                Path.GetTempPath(),
                "CapFrameX.DependencyCheckerTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dotNetBasePath);
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_dotNetBasePath))
            {
                Directory.Delete(_dotNetBasePath, true);
            }
        }

        [TestMethod]
        [DataRow("11.0.0")]
        [DataRow("11.0.2")]
        [DataRow("11.1.0")]
        public void CheckMissingDependencies_CompatibleDesktopRuntime_IsValid(string version)
        {
            AddDesktopRuntime(version);

            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: true);

            Assert.IsTrue(report.Valid);
            Assert.IsNull(report.MissingDotNetFrameworkVersion);
            Assert.IsNull(report.MissingVCRedistVersions);
        }

        [TestMethod]
        [DataRow("10.0.15")]
        [DataRow("12.0.0")]
        [DataRow("11.0.0-preview.7")]
        [DataRow("not-a-version")]
        public void CheckMissingDependencies_IncompatibleDesktopRuntime_ReportsDotNet11Missing(string version)
        {
            AddDesktopRuntime(version);

            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: true);

            Assert.IsFalse(report.Valid);
            Assert.AreEqual("11.0 (x64)", report.MissingDotNetFrameworkVersion);
            Assert.IsNull(report.MissingVCRedistVersions);
        }

        [TestMethod]
        public void CheckMissingDependencies_NoDotNetInstallation_ReportsDotNet11Missing()
        {
            Directory.Delete(_dotNetBasePath, true);

            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: true);

            Assert.IsFalse(report.Valid);
            Assert.AreEqual("11.0 (x64)", report.MissingDotNetFrameworkVersion);
        }

        [TestMethod]
        public void CheckMissingDependencies_EmptyDesktopRuntimeDirectory_ReportsDotNet11Missing()
        {
            AddComponent("shared", "Microsoft.NETCore.App", "11.0.2");
            Directory.CreateDirectory(Path.Combine(
                _dotNetBasePath,
                "shared",
                "Microsoft.WindowsDesktop.App",
                "11.0.2"));

            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: true);

            Assert.IsFalse(report.Valid);
            Assert.AreEqual("11.0 (x64)", report.MissingDotNetFrameworkVersion);
        }

        [TestMethod]
        public void CheckMissingDependencies_DesktopComponentWithoutCoreRuntime_ReportsDotNet11Missing()
        {
            AddComponent("shared", "Microsoft.WindowsDesktop.App", "11.0.2");

            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: true);

            Assert.IsFalse(report.Valid);
            Assert.AreEqual("11.0 (x64)", report.MissingDotNetFrameworkVersion);
        }

        [TestMethod]
        [DataRow("shared", "Microsoft.NETCore.App")]
        [DataRow("sdk", "11.0.100")]
        public void CheckMissingDependencies_NonDesktopComponentOnly_ReportsDotNet11Missing(
            string firstPathSegment,
            string secondPathSegment)
        {
            if (firstPathSegment == "sdk")
            {
                AddSdk(secondPathSegment);
            }
            else
            {
                AddComponent(firstPathSegment, secondPathSegment, "11.0.2");
            }

            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: true);

            Assert.IsFalse(report.Valid);
            Assert.AreEqual("11.0 (x64)", report.MissingDotNetFrameworkVersion);
        }

        [TestMethod]
        public void CheckMissingDependencies_MissingVCRedist_ReportsOnlyVCRedist()
        {
            AddDesktopRuntime("11.0.2");

            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: false);

            Assert.IsFalse(report.Valid);
            Assert.IsNull(report.MissingDotNetFrameworkVersion);
            CollectionAssert.AreEqual(
                new[] { "v14 (x64)" },
                report.MissingVCRedistVersions);
        }

        [TestMethod]
        [DataRow("v14.28.29914.00", true)]
        [DataRow("v14.52.37024.00", true)]
        [DataRow("v14.52.37025.00", false)]
        [DataRow("v14.52.37029.00", false)]
        [DataRow("v14.60.10000.00", false)]
        [DataRow("unreadable", false)]
        [DataRow(null, false)]
        public void CheckMissingDependencies_OlderVCRedist_IsReportedButStaysValid(string version, bool outdated)
        {
            AddDesktopRuntime("11.0.2");

            var parsed = AppDependencyChecker.ParseVCRedistVersion(version);
            var report = AppDependencyChecker.CheckMissingDependencies(
                _dotNetBasePath,
                isVCRedistx64Installed: true,
                vcRedistx64Version: parsed);

            Assert.IsTrue(report.Valid);
            Assert.IsNull(report.MissingVCRedistVersions);
            Assert.AreEqual(outdated ? parsed : null, report.OutdatedVCRedistVersion);
        }

        [TestMethod]
        public void GetInstalledRequiredDotNetComponents_ReturnsAllMatchingComponents()
        {
            AddComponent("shared", "Microsoft.NETCore.App", "11.0.2");
            AddComponent("shared", "Microsoft.WindowsDesktop.App", "11.0.2");
            AddSdk("11.0.100");

            var components = AppDependencyChecker.GetInstalledRequiredDotNetComponents(_dotNetBasePath);

            Assert.AreEqual(
                DotNetComponents.Runtime | DotNetComponents.DesktopRuntime | DotNetComponents.Sdk,
                components);
        }

        [TestMethod]
        public void RequiredDotNetMajorVersion_MatchesConfigurationTargetFramework()
        {
            var targetFramework = typeof(AppDependencyChecker).Assembly
                .GetCustomAttribute<TargetFrameworkAttribute>();

            Assert.IsNotNull(targetFramework);
            var frameworkName = new FrameworkName(targetFramework.FrameworkName);
            Assert.AreEqual(AppDependencyChecker.MajorDotNetVersionRequired, frameworkName.Version.Major);
        }

        private void AddDesktopRuntime(string version)
        {
            AddComponent("shared", "Microsoft.NETCore.App", version);
            AddComponent("shared", "Microsoft.WindowsDesktop.App", version);
        }

        private void AddComponent(string firstPathSegment, string componentName, string version)
        {
            var versionPath = Path.Combine(
                _dotNetBasePath,
                firstPathSegment,
                componentName,
                version);
            Directory.CreateDirectory(versionPath);

            string markerFileName = componentName == "Microsoft.WindowsDesktop.App"
                ? "PresentationFramework.dll"
                : "System.Private.CoreLib.dll";
            File.WriteAllText(Path.Combine(versionPath, markerFileName), string.Empty);
        }

        private void AddSdk(string version)
        {
            var versionPath = Path.Combine(_dotNetBasePath, "sdk", version);
            Directory.CreateDirectory(versionPath);
            File.WriteAllText(Path.Combine(versionPath, "dotnet.dll"), string.Empty);
        }
    }
}
