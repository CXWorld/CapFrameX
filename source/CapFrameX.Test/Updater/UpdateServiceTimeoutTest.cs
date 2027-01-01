using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Update;
using CapFrameX.Updater;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CapFrameX.Test.Updater
{
	/// <summary>
	/// A server that does not answer is reported as unreachable and logged; only a cancel by the
	/// caller or the user reads as cancelled. The requests end in a stub, so nothing reaches the network.
	/// </summary>
	[TestClass]
	public class UpdateServiceTimeoutTest
	{
		private const string CatalogUri = "https://updates.capframex.com/api/v2/releases";
		private const string PackageUri = "https://updates.capframex.com/packages/1.9.1.0/CapFrameX-1.9.1.0.exe";

		private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(50);
		private static readonly TimeSpan NoTimeout = TimeSpan.FromHours(1);

		// Ends a test whose request is never given up; no passing test waits for it.
		private static readonly TimeSpan TestLimit = TimeSpan.FromSeconds(30);

		private string _updatesFolder;
		private RecordingLogger _logger;
		private StalledServer _server;

		[TestInitialize]
		public void Setup()
		{
			_updatesFolder = Path.Combine(Path.GetTempPath(), "CapFrameXUpdateTest_" + Guid.NewGuid().ToString("N"));
			_logger = new RecordingLogger();
			_server = new StalledServer();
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
		public async Task CheckForUpdate_ServerDoesNotAnswer_ReportsAnUnreachableServerAndLogsTheTimeout()
		{
			var service = NewService(ShortTimeout, NoTimeout);

			var status = await service.CheckForUpdateAsync().WaitAsync(TestLimit);

			Assert.AreEqual(EUpdateState.Failed, status.State);
			Assert.AreEqual("UpdateViewModel_TheUpdateServerCouldNotBeReached", status.LocalizedMessage.Key);
			Assert.AreSame(status, service.CurrentStatus);
			Assert.IsFalse(service.IsServerReachable);
			AssertSingleError(CatalogUri, ShortTimeout);
		}

		[TestMethod]
		public async Task CheckForUpdate_KnowsWhetherTheServerAnswered()
		{
			var service = NewService(NoTimeout, NoTimeout);
			Assert.IsNull(service.IsServerReachable, "Nobody has asked the server yet.");

			_server.Failure = new HttpRequestException("No route to the host.");
			var status = await service.CheckForUpdateAsync().WaitAsync(TestLimit);
			Assert.AreEqual("UpdateViewModel_TheUpdateServerCouldNotBeReached", status.LocalizedMessage.Key);
			Assert.IsFalse(service.IsServerReachable);

			_server.Failure = null;
			_server.AnswersTheCatalog = true;
			await service.CheckForUpdateAsync().WaitAsync(TestLimit);
			Assert.IsTrue(service.IsServerReachable);
		}

		// The catalog is refused, but the server is there: other download pages would be no answer to that.
		[TestMethod]
		public async Task CheckForUpdate_RejectedCatalog_IsAReachableServer()
		{
			_server.AnswersTheCatalog = true;
			_server.CatalogSchemaVersion = 3;
			var service = NewService(NoTimeout, NoTimeout);

			var status = await service.CheckForUpdateAsync().WaitAsync(TestLimit);

			Assert.AreEqual(EUpdateState.Failed, status.State);
			Assert.IsTrue(service.IsServerReachable);
		}

		// The status is what the view model listens to, so the answer has to be there with it.
		[TestMethod]
		public async Task CheckForUpdate_TheStatusComesAfterTheStateOfTheServer()
		{
			var service = NewService(ShortTimeout, NoTimeout);
			bool? withTheStatus = null;
			using (service.StatusStream.Subscribe(status =>
			{
				if (status.State == EUpdateState.Failed)
					withTheStatus = service.IsServerReachable;
			}))
			{
				await service.CheckForUpdateAsync().WaitAsync(TestLimit);
			}

			Assert.IsFalse(withTheStatus);
		}

		[TestMethod]
		public async Task CheckForUpdate_TokenOfTheCallerThatIsNotCancelled_StillReportsTheTimeout()
		{
			var service = NewService(ShortTimeout, NoTimeout);

			using (var caller = new CancellationTokenSource())
			{
				var status = await service.CheckForUpdateAsync(caller.Token).WaitAsync(TestLimit);

				Assert.AreEqual(EUpdateState.Failed, status.State);
				Assert.AreEqual("UpdateViewModel_TheUpdateServerCouldNotBeReached", status.LocalizedMessage.Key);
			}
		}

		[TestMethod]
		public async Task CheckForUpdate_CancelledByTheCaller_ReportsTheCancel()
		{
			var service = NewService(NoTimeout, NoTimeout);

			using (var caller = new CancellationTokenSource())
			{
				var check = service.CheckForUpdateAsync(caller.Token);
				await _server.Stalled.WaitAsync(TestLimit);
				caller.Cancel();
				var status = await check.WaitAsync(TestLimit);

				Assert.AreEqual(EUpdateState.Unknown, status.State);
				Assert.AreEqual("UpdateViewModel_TheUpdateCheckWasCancelled", status.LocalizedMessage.Key);
				Assert.IsNull(service.IsServerReachable, "A cancelled check says nothing about the server.");
				AssertNoError();
			}
		}

		[TestMethod]
		public async Task DownloadUpdate_PackageStopsArriving_ReportsAFailedDownloadAndLogsTheTimeout()
		{
			var service = await NewServiceWithAnUpdate(ShortTimeout);

			var status = await service.DownloadUpdateAsync().WaitAsync(TestLimit);

			Assert.AreEqual(EUpdateState.Failed, status.State);
			Assert.AreEqual("UpdateService_PackageCouldNotBeDownloaded", status.LocalizedMessage.Key);
			Assert.AreEqual(new Version(1, 9, 1, 0), status.Package.Version);
			AssertSingleError(PackageUri, ShortTimeout);
			AssertNoFileLeft();
		}

		[TestMethod]
		public async Task DownloadUpdate_CancelDownload_ReportsTheCancelAndKeepsTheOffer()
		{
			var service = await NewServiceWithAnUpdate(NoTimeout);

			var download = service.DownloadUpdateAsync();
			await _server.Stalled.WaitAsync(TestLimit);
			service.CancelDownload();

			AssertDownloadCancelled(await download.WaitAsync(TestLimit));
		}

		[TestMethod]
		public async Task DownloadUpdate_CancelledByTheCaller_ReportsTheCancelAndKeepsTheOffer()
		{
			var service = await NewServiceWithAnUpdate(NoTimeout);

			using (var caller = new CancellationTokenSource())
			{
				var download = service.DownloadUpdateAsync(caller.Token);
				await _server.Stalled.WaitAsync(TestLimit);
				caller.Cancel();

				AssertDownloadCancelled(await download.WaitAsync(TestLimit));
			}
		}

		private UpdateService NewService(TimeSpan catalogTimeout, TimeSpan downloadTimeout)
		{
			var versionProvider = new Mock<IAppVersionProvider>();
			versionProvider.Setup(provider => provider.GetAppVersion()).Returns(new Version(1, 9, 0, 0));
			versionProvider.Setup(provider => provider.GetReleaseChannel()).Returns(EUpdateChannel.Release);
			return new UpdateService(CatalogUri, versionProvider.Object, _updatesFolder, _logger,
				_server, catalogTimeout, downloadTimeout);
		}

		/// <summary>A service that read the catalog; the package then stops after its first bytes.</summary>
		private async Task<UpdateService> NewServiceWithAnUpdate(TimeSpan downloadTimeout)
		{
			_server.AnswersTheCatalog = true;
			var service = NewService(NoTimeout, downloadTimeout);
			var status = await service.CheckForUpdateAsync().WaitAsync(TestLimit);
			Assert.AreEqual(EUpdateState.UpdateAvailable, status.State, status.Message);
			return service;
		}

		private void AssertDownloadCancelled(UpdateStatus status)
		{
			Assert.AreEqual(EUpdateState.UpdateAvailable, status.State);
			Assert.AreEqual("UpdateService_DownloadCancelled", status.LocalizedMessage.Key);
			Assert.AreEqual(new Version(1, 9, 1, 0), status.Package.Version);
			AssertNoError();
			AssertNoFileLeft();
		}

		private void AssertSingleError(string uri, TimeSpan timeout)
		{
			var error = _logger.Entries.Single(entry => entry.Level >= LogLevel.Warning);
			Assert.AreEqual(LogLevel.Error, error.Level);
			StringAssert.Contains(error.Message, uri);
			StringAssert.Contains(error.Message, "timed out after " + timeout);
		}

		private void AssertNoError()
			=> Assert.IsFalse(_logger.Entries.Any(entry => entry.Level >= LogLevel.Warning));

		private void AssertNoFileLeft()
			=> Assert.AreEqual(0, Directory.GetFiles(_updatesFolder).Length);

		/// <summary>
		/// Leaves the catalog request unanswered, or answers it and then stops in the middle of the package.
		/// </summary>
		private sealed class StalledServer : HttpMessageHandler
		{
			private readonly TaskCompletionSource _stalled
				= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

			public bool AnswersTheCatalog { get; set; }

			public int CatalogSchemaVersion { get; set; } = 2;

			/// <summary>What every request ends in, if set.</summary>
			public Exception Failure { get; set; }

			/// <summary>Completes once a request waits for data that never comes.</summary>
			public Task Stalled => _stalled.Task;

			protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
				CancellationToken cancellationToken)
			{
				if (Failure != null)
					throw Failure;

				HttpContent content;
				if (request.RequestUri.AbsoluteUri == PackageUri)
				{
					content = new StreamContent(new StalledStream(_stalled));
				}
				else
				{
					Assert.AreEqual(CatalogUri, request.RequestUri.AbsoluteUri);
					if (!AnswersTheCatalog)
					{
						_stalled.TrySetResult();
						await Task.Delay(Timeout.Infinite, cancellationToken);
					}

					content = new StringContent(CatalogJson());
				}

				return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = content };
			}

			private string CatalogJson()
				=> JsonConvert.SerializeObject(new UpdateCatalogManifest
				{
					SchemaVersion = CatalogSchemaVersion,
					MinimumVersion = "1.9.0.0",
					LatestRelease = "1.9.1.0",
					Releases = new[]
					{
						new UpdateManifest
						{
							Version = "1.9.1.0",
							Channel = "release",
							Package = new UpdateManifestPackage
							{
								Url = PackageUri,
								Sha256 = new string('a', 64),
								Size = 100
							}
						}
					}
				});
		}

		/// <summary>Delivers ten bytes, then nothing until the read is cancelled.</summary>
		private sealed class StalledStream : Stream
		{
			private readonly TaskCompletionSource _stalled;
			private bool _delivered;

			public StalledStream(TaskCompletionSource stalled)
			{
				_stalled = stalled;
			}

			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length => throw new NotSupportedException();
			public override long Position
			{
				get => throw new NotSupportedException();
				set => throw new NotSupportedException();
			}

			public override async Task<int> ReadAsync(byte[] buffer, int offset, int count,
				CancellationToken cancellationToken)
			{
				if (!_delivered)
				{
					_delivered = true;
					return 10;
				}

				_stalled.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
				return 0;
			}

			public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
			public override void Flush() { }
		}

		private sealed class RecordingLogger : ILogger<UpdateService>
		{
			public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; }
				= new ConcurrentQueue<(LogLevel Level, string Message)>();

			public IDisposable BeginScope<TState>(TState state) => null;

			public bool IsEnabled(LogLevel logLevel) => true;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception,
				Func<TState, Exception, string> formatter)
				=> Entries.Enqueue((logLevel, formatter(state, exception)));
		}
	}
}
