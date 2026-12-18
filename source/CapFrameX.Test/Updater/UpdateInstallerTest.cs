using CapFrameX.Updater;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace CapFrameX.Test.Updater
{
	/// <summary>
	/// Covers the install-on-restart step. The installer start is replaced by a recorder, so no
	/// test starts a process.
	/// </summary>
	[TestClass]
	public class UpdateInstallerTest
	{
		private static readonly Version InstalledVersion = new Version(1, 9, 0, 2);

		private string _updatesFolder;
		private List<string> _infoMessages;
		private List<string> _errorMessages;
		private List<ProcessStartInfo> _started;

		[TestInitialize]
		public void Setup()
		{
			_updatesFolder = Path.Combine(Path.GetTempPath(), "CapFrameXUpdateTest_" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(_updatesFolder);
			_infoMessages = new List<string>();
			_errorMessages = new List<string>();
			_started = new List<ProcessStartInfo>();
		}

		[TestCleanup]
		public void Cleanup()
		{
			try
			{
				if (Directory.Exists(_updatesFolder))
					Directory.Delete(_updatesFolder, true);
			}
			catch (IOException)
			{
				// A leftover temp folder must not fail the test run.
			}
		}

		[TestMethod]
		public void TryStartPendingUpdate_MissingFolder_ReturnsFalse()
		{
			var missingFolder = Path.Combine(_updatesFolder, "does-not-exist");

			Assert.IsFalse(Run(missingFolder));
		}

		[TestMethod]
		public void TryStartPendingUpdate_NoMarker_RemovesLeftoverPackage()
		{
			var leftoverPackage = WritePackage("CapFrameX-1.9.1.0-setup.exe");

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(leftoverPackage), "An install that already ran must not leave its package behind.");
		}

		[TestMethod]
		public void TryStartPendingUpdate_UnreadableMarker_DiscardsStagedUpdate()
		{
			var package = WritePackage("CapFrameX-1.9.1.0-setup.exe");
			File.WriteAllText(PendingUpdate.GetMarkerPath(_updatesFolder), "{ this is not json");

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_VersionNotNewerThanInstalled_DiscardsStagedUpdate()
		{
			var package = WritePackage("CapFrameX-1.9.0.2-setup.exe");
			StageMarker("1.9.0.2", Path.GetFileName(package), PackageSha256(package));

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_SignedNewerPackage_StartsTheInstallerWithoutAsking()
		{
			var package = StageSignedPackage("CapFrameX-2.4.0.0-setup.exe", "2.4.0.0");

			Assert.IsTrue(Run());

			Assert.AreEqual(1, _started.Count);
			Assert.AreEqual(package, _started[0].FileName);
			Assert.AreEqual("/passive /norestart", _started[0].Arguments);
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_SignedRollbackTheUserConfirms_StartsTheInstaller()
		{
			StageSignedPackage("CapFrameX-2.4.0.0-setup.exe", "2.4.0.0", allowDowngrade: true);
			var asked = new List<(Version, PendingInstallQuestion)>();

			Assert.IsTrue(Run(confirm: (version, question) => { asked.Add((version, question)); return true; },
				currentVersion: new Version(3, 0, 0, 0)));

			CollectionAssert.AreEqual(new[] { (new Version(2, 4, 0, 0), PendingInstallQuestion.OlderVersion) }, asked);
			Assert.AreEqual(1, _started.Count);
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_SignedRollbackTheUserDoesNotConfirm_DiscardsStagedUpdate()
		{
			// Any process of the user can stage a genuine older release with AllowDowngrade in the marker.
			var package = StageSignedPackage("CapFrameX-2.4.0.0-setup.exe", "2.4.0.0", allowDowngrade: true);
			Version asked = null;

			Assert.IsFalse(Run(confirm: (version, question) => { asked = version; return false; },
				currentVersion: new Version(3, 0, 0, 0)));

			Assert.AreEqual(new Version(2, 4, 0, 0), asked);
			Assert.AreEqual(0, _started.Count);
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_MarkerClaimsANewerVersionThanThePackage_DiscardsStagedUpdate()
		{
			// The marker is written by any process of the user: an older signed release staged as a
			// newer version would otherwise install without the question an older version gets.
			var package = StageSignedPackage("CapFrameX-9.0.0.0-setup.exe", "9.0.0.0");

			Assert.IsFalse(Run(currentVersion: new Version(3, 0, 0, 0)));

			Assert.AreEqual(0, _started.Count);
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
			Assert.IsTrue(_errorMessages.Exists(message => message.Contains("2.4.0.0")),
				string.Join(Environment.NewLine, _errorMessages));
		}

		[TestMethod]
		public void TryStartPendingUpdate_SignedExecutableWithoutVersion_DiscardsStagedUpdate()
		{
			var package = Path.Combine(_updatesFolder, "CapFrameX-1.9.1.0-setup.exe");
			File.Copy(SignedBinaryWithoutVersionPath(), package);
			StageMarker("1.9.1.0", Path.GetFileName(package), PackageSha256(package));

			Assert.IsFalse(Run());

			Assert.AreEqual(0, _started.Count);
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_SignedMsiPackage_AsksAlthoughItIsNewer()
		{
			// The version of an MSI package cannot be read from a signed version resource.
			StageSignedPackage("CapFrameX-2.4.0.0-setup.msi", "2.4.0.0");
			var asked = new List<(Version, PendingInstallQuestion)>();

			Assert.IsTrue(Run(confirm: (version, question) => { asked.Add((version, question)); return true; }));

			CollectionAssert.AreEqual(new[] { (new Version(2, 4, 0, 0), PendingInstallQuestion.UnverifiableVersion) }, asked);
			Assert.AreEqual(1, _started.Count);
		}

		[TestMethod]
		public void TryStartPendingUpdate_SignedMsiPackageTheUserDoesNotConfirm_DiscardsStagedUpdate()
		{
			var package = StageSignedPackage("CapFrameX-2.4.0.0-setup.msi", "2.4.0.0");

			Assert.IsFalse(Run(confirm: (version, question) => false));

			Assert.AreEqual(0, _started.Count);
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_UnknownRunningVersion_DiscardsStagedUpdate()
		{
			var package = StageSignedPackage("CapFrameX-2.4.0.0-setup.exe", "2.4.0.0");

			Assert.IsFalse(Run(currentVersion: null, knownCurrentVersion: false));

			Assert.AreEqual(0, _started.Count);
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void IsVersionTransitionAllowed_ExplicitRollbackAtFloor_ReturnsTrue()
		{
			var result = UpdateInstaller.IsVersionTransitionAllowed(
				new Version(1, 9, 0, 0), new Version(2, 0, 0, 0), allowDowngrade: true, out var rejectReason);

			Assert.IsTrue(result);
			Assert.IsNull(rejectReason);
		}

		[TestMethod]
		public void IsVersionTransitionAllowed_DowngradeWithoutExplicitMarker_ReturnsFalse()
		{
			var result = UpdateInstaller.IsVersionTransitionAllowed(
				new Version(1, 9, 0, 1), new Version(1, 9, 0, 2), allowDowngrade: false, out var rejectReason);

			Assert.IsFalse(result);
			StringAssert.Contains(rejectReason, "no explicit rollback");
		}

		[TestMethod]
		public void IsVersionTransitionAllowed_NewerFourthComponent_ReturnsTrue()
		{
			var result = UpdateInstaller.IsVersionTransitionAllowed(
				new Version(1, 9, 0, 3), new Version(1, 9, 0, 2),
				allowDowngrade: false, out var rejectReason);

			Assert.IsTrue(result);
			Assert.IsNull(rejectReason);
		}

		[TestMethod]
		public void IsVersionTransitionAllowed_TargetBelowFloor_ReturnsFalse()
		{
			var result = UpdateInstaller.IsVersionTransitionAllowed(
				new Version(1, 8, 9, 9), new Version(2, 0, 0, 0), allowDowngrade: true, out var rejectReason);

			Assert.IsFalse(result);
			StringAssert.Contains(rejectReason, "rollback floor");
		}

		[TestMethod]
		public void TryStartPendingUpdate_UnusableVersion_DiscardsStagedUpdate()
		{
			var package = WritePackage("CapFrameX-setup.exe");
			StageMarker("not-a-version", Path.GetFileName(package), PackageSha256(package));

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_PackageIsNotAnInstaller_DiscardsStagedUpdate()
		{
			var package = WritePackage("CapFrameX-1.9.1.0-setup.bat");
			StageMarker("1.9.1.0", Path.GetFileName(package), PackageSha256(package));

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package));
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_ChecksumMismatch_DiscardsStagedUpdate()
		{
			var package = WritePackage("CapFrameX-1.9.1.0-setup.exe");
			StageMarker("1.9.1.0", Path.GetFileName(package), new string('a', 64));

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package), "A package that does not match its checksum must not survive.");
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_MissingChecksum_DiscardsStagedUpdate()
		{
			var package = WritePackage("CapFrameX-1.9.1.0-setup.exe");
			StageMarker("1.9.1.0", Path.GetFileName(package), null);

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package), "A package without a trusted checksum must not survive.");
			AssertMarkerIsGone();
		}

		[TestMethod]
		public void TryStartPendingUpdate_UnsignedPackage_DiscardsStagedUpdate()
		{
			// A matching checksum only proves the package is the one the server announced.
			var package = WritePackage("CapFrameX-1.9.1.0-setup.exe");
			StageMarker("1.9.1.0", Path.GetFileName(package), PackageSha256(package));

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package), "A package without the publisher's signature must not survive.");
			AssertMarkerIsGone();
			Assert.IsTrue(_errorMessages.Exists(message => message.Contains("not signed by the CapFrameX publisher")),
				string.Join(Environment.NewLine, _errorMessages));
		}

		[TestMethod]
		public void TryStartPendingUpdate_ArgumentOutsideAllowlist_DiscardsStagedUpdate()
		{
			// Any process of the user can rewrite the marker, and the installer runs elevated.
			var package = WritePackage("CapFrameX-1.9.1.0-setup.msi");
			new PendingUpdate
			{
				Version = "1.9.1.0",
				PackageFile = Path.GetFileName(package),
				Sha256 = PackageSha256(package),
				Arguments = @"/passive /l*v C:\Windows\System32\evil.dll",
				StagedUtc = DateTime.UtcNow
			}.Save(_updatesFolder);

			Assert.IsFalse(Run());
			Assert.IsFalse(File.Exists(package), "A package with a foreign command line must not survive.");
			AssertMarkerIsGone();
			Assert.IsTrue(_errorMessages.Exists(message => message.Contains("not on the allowlist")),
				string.Join(Environment.NewLine, _errorMessages));
		}

		[TestMethod]
		public void TryStartPendingUpdate_PackagePathOutsideUpdatesFolder_DiscardsStagedUpdate()
		{
			// The marker is written from remote manifest data, so a package name must never be
			// able to point the installer somewhere else on disk.
			var package = WritePackage("CapFrameX-1.9.1.0-setup.exe");
			StageMarker("1.9.1.0", @"..\..\Windows\System32\cmd.exe", PackageSha256(package));

			Assert.IsFalse(Run());
			AssertMarkerIsGone();
		}

		private bool Run(string updatesFolder = null, Func<Version, PendingInstallQuestion, bool> confirm = null,
			Version currentVersion = null, bool knownCurrentVersion = true)
			=> UpdateInstaller.TryStartPendingUpdate(
				updatesFolder ?? _updatesFolder,
				knownCurrentVersion ? currentVersion ?? InstalledVersion : null,
				message => _infoMessages.Add(message),
				(exception, message) => _errorMessages.Add(message),
				confirm ?? ((version, question) => { Assert.Fail($"No question was expected ({question} {version})."); return false; }),
				startInfo => _started.Add(startInfo));

		/// <summary>A copy of a binary signed by the CapFrameX publisher whose version resource reads 2.4.0.0.</summary>
		private string StageSignedPackage(string fileName, string markerVersion, bool allowDowngrade = false)
		{
			var package = Path.Combine(_updatesFolder, fileName);
			File.Copy(Path.Combine(RepositoryRoot(), "benchlab-service", "BL_Service.exe"), package);
			StageMarker(markerVersion, fileName, PackageSha256(package), allowDowngrade);
			return package;
		}

		private string WritePackage(string fileName)
		{
			var path = Path.Combine(_updatesFolder, fileName);
			File.WriteAllText(path, "not a real installer");
			return path;
		}

		private void StageMarker(string version, string packageFile, string sha256, bool allowDowngrade = false)
			=> new PendingUpdate
			{
				Version = version,
				PackageFile = packageFile,
				Sha256 = sha256,
				Arguments = "/passive /norestart",
				AllowDowngrade = allowDowngrade,
				StagedUtc = DateTime.UtcNow
			}.Save(_updatesFolder);

		private static string SignedBinaryWithoutVersionPath()
		{
			var presentMon = Directory.GetFiles(
				Path.Combine(RepositoryRoot(), "source", "CapFrameX.PresentMonInterface", "PresentMon"), "CX-PresentMon-*.exe");
			Assert.AreNotEqual(0, presentMon.Length, "The signed PresentMon build is missing from the repository.");
			return presentMon[presentMon.Length - 1];
		}

		private static string RepositoryRoot()
		{
			var directory = new DirectoryInfo(AppContext.BaseDirectory);
			while (directory != null && !File.Exists(Path.Combine(directory.FullName, "CapFrameX.sln")))
				directory = directory.Parent;

			Assert.IsNotNull(directory, "The repository root was not found.");
			return directory.FullName;
		}

		private void AssertMarkerIsGone()
			=> Assert.IsFalse(File.Exists(PendingUpdate.GetMarkerPath(_updatesFolder)),
				"A rejected update must not be retried on the next start.");

		private static string PackageSha256(string path)
		{
			using (var sha256 = System.Security.Cryptography.SHA256.Create())
			using (var stream = File.OpenRead(path))
			{
				return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
			}
		}
	}
}
