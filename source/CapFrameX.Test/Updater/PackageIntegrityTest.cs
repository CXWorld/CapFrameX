using CapFrameX.Updater;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;

namespace CapFrameX.Test.Updater
{
	[TestClass]
	public class PackageIntegrityTest
	{
		private readonly List<string> _folders = new List<string>();

		[TestCleanup]
		public void Cleanup()
		{
			foreach (var folder in _folders)
			{
				try { Directory.Delete(folder, true); }
				catch (IOException) { }
			}
		}

		[TestMethod]
		[DataRow("/passive /norestart LAUNCHAPP=1", DisplayName = "published release arguments")]
		[DataRow("/QN  /NoRestart\tlaunchapp=0", DisplayName = "case, repeated spaces and tabs")]
		[DataRow("/quiet /qb", DisplayName = "other UI levels")]
		[DataRow("", DisplayName = "empty")]
		[DataRow("   ", DisplayName = "blank")]
		[DataRow((string)null, DisplayName = "none")]
		public void AreAllowedInstallerArguments_AllowedArguments_AreAccepted(string arguments)
		{
			Assert.IsTrue(PackageIntegrity.AreAllowedInstallerArguments(arguments, out var rejectedArgument));
			Assert.IsNull(rejectedArgument);
		}

		[TestMethod]
		[DataRow(@"/passive TRANSFORMS=\\attacker\share\x.mst", @"TRANSFORMS=\\attacker\share\x.mst", DisplayName = "foreign transform")]
		[DataRow(@"/l*v C:\Windows\System32\evil.dll", "/l*v", DisplayName = "elevated log file")]
		[DataRow("/passive REBOOT=Force", "REBOOT=Force", DisplayName = "unknown property")]
		[DataRow("/x {00000000-0000-0000-0000-000000000000}", "/x", DisplayName = "uninstall switch")]
		[DataRow("\"/passive\"", "\"/passive\"", DisplayName = "quoted argument")]
		[DataRow("/passive\r\nTRANSFORMS=x.mst", "/passive\r\nTRANSFORMS=x.mst", DisplayName = "line break")]
		[DataRow("LAUNCHAPP=1\u00A0/passive", "LAUNCHAPP=1\u00A0/passive", DisplayName = "no-break space")]
		public void AreAllowedInstallerArguments_AnythingElse_IsRejected(string arguments, string expectedRejected)
		{
			Assert.IsFalse(PackageIntegrity.AreAllowedInstallerArguments(arguments, out var rejectedArgument));
			Assert.AreEqual(expectedRejected, rejectedArgument);
		}

		[TestMethod]
		public void AreAllowedInstallerArguments_LongRejectedArgument_IsShortenedForMessages()
		{
			var arguments = "TRANSFORMS=" + new string('x', 500);

			Assert.IsFalse(PackageIntegrity.AreAllowedInstallerArguments(arguments, out var rejectedArgument));
			Assert.AreEqual(arguments.Substring(0, 64) + "...", rejectedArgument);
		}

		// BL_Service.exe is signed by the CapFrameX publisher and its version resource reads 2.4.0.0.
		[TestMethod]
		[DataRow("2.4.0.0", DisplayName = "four components")]
		[DataRow("2.4", DisplayName = "unset components")]
		public void CheckVersion_PackageOfTheExpectedVersion_Matches(string expected)
		{
			var package = CopyToTemp(BenchlabService(), "CapFrameX-setup.exe");

			Assert.AreEqual(PackageVersionCheck.Matches, PackageIntegrity.CheckVersion(package, Version.Parse(expected), out var actual));
			Assert.AreEqual(new Version(2, 4, 0, 0), actual);
		}

		[TestMethod]
		public void CheckVersion_PackageOfAnotherVersion_IsDifferent()
		{
			var package = CopyToTemp(BenchlabService(), "CapFrameX-setup.exe");

			Assert.AreEqual(PackageVersionCheck.Different, PackageIntegrity.CheckVersion(package, new Version(9, 0, 0, 0), out var actual));
			Assert.AreEqual(new Version(2, 4, 0, 0), actual);
		}

		[TestMethod]
		public void CheckVersion_ExecutableWithoutVersion_IsMissing()
		{
			var presentMon = Directory.GetFiles(
				Path.Combine(RepositoryRoot(), "source", "CapFrameX.PresentMonInterface", "PresentMon"), "CX-PresentMon-*.exe");
			Assert.AreNotEqual(0, presentMon.Length);
			var package = CopyToTemp(presentMon[0], "CapFrameX-setup.exe");

			Assert.AreEqual(PackageVersionCheck.Missing, PackageIntegrity.CheckVersion(package, new Version(1, 9, 4, 0), out var actual));
			Assert.IsNull(actual);
		}

		[TestMethod]
		public void CheckVersion_MsiPackage_IsUnverifiable()
		{
			var package = CopyToTemp(BenchlabService(), "CapFrameX-setup.msi");

			Assert.AreEqual(PackageVersionCheck.Unverifiable, PackageIntegrity.CheckVersion(package, new Version(2, 4, 0, 0), out var actual));
			Assert.IsNull(actual);
		}

		private static string BenchlabService() => Path.Combine(RepositoryRoot(), "benchlab-service", "BL_Service.exe");

		private string CopyToTemp(string source, string fileName)
		{
			var folder = Path.Combine(Path.GetTempPath(), "CapFrameXPackageVersionTest_" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(folder);
			_folders.Add(folder);
			var path = Path.Combine(folder, fileName);
			File.Copy(source, path);
			return path;
		}

		private static string RepositoryRoot()
		{
			var directory = new DirectoryInfo(AppContext.BaseDirectory);
			while (directory != null && !File.Exists(Path.Combine(directory.FullName, "CapFrameX.sln")))
				directory = directory.Parent;

			Assert.IsNotNull(directory, "The repository root was not found.");
			return directory.FullName;
		}
	}
}
