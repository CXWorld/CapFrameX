using CapFrameX.Remote;
using EmbedIO;
using EmbedIO.Actions;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace CapFrameX.Test.ApiInterface
{
    /// <summary>
    /// The embedded web server's task never faults. Disposing a listening server used to end its
    /// unobserved RunAsync with an ObjectDisposedException, which the finalizer reported minutes
    /// later as an unhandled exception (crash reports of 1.7.1.6).
    /// </summary>
    [TestClass]
    public class EmbeddedWebServerHostTest
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        [TestMethod]
        [DataRow(HttpListenerMode.Microsoft)]
        [DataRow(HttpListenerMode.EmbedIO)]
        public async Task DisposingTheHostWhileTheServerListensEndsItsTaskWithoutAFault(HttpListenerMode mode)
        {
            var logger = new Mock<ILogger<EmbeddedWebServerHost>>();
            var listening = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var host = new EmbeddedWebServerHost(_ => CreateServer(mode, GetFreeTcpPort(), listening), logger.Object);

            var run = Task.Run(host.RunAsync);
            var first = await Task.WhenAny(listening.Task, run, Task.Delay(Timeout));
            if (first != listening.Task)
            {
                host.Dispose();
                if (mode == HttpListenerMode.Microsoft && run.IsCompleted)
                    Assert.Inconclusive("http.sys did not let the test listen on localhost; run the test elevated.");
                Assert.Fail("The server did not start listening.");
            }

            host.Dispose();

            Assert.AreSame(run, await Task.WhenAny(run, Task.Delay(Timeout)), "RunAsync did not end after Dispose.");
            Assert.IsTrue(run.IsCompletedSuccessfully);
            VerifyLogged(logger, LogLevel.Error, Times.Never());
            VerifyLogged(logger, LogLevel.Warning, Times.Never());
        }

        [TestMethod]
        public async Task AServerThatStopsOnItsOwnIsLoggedAsAnErrorWithoutAFault()
        {
            var logger = new Mock<ILogger<EmbeddedWebServerHost>>();
            var server = new Mock<IWebServer>();
            server.Setup(s => s.RunAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.FromException(new InvalidOperationException("listener failed")));
            var requests = new List<bool>();
            var host = new EmbeddedWebServerHost(useRandomPort => { requests.Add(useRandomPort); return server.Object; }, logger.Object);

            var run = host.RunAsync();

            Assert.AreSame(run, await Task.WhenAny(run, Task.Delay(Timeout)));
            Assert.IsTrue(run.IsCompletedSuccessfully);
            CollectionAssert.AreEqual(new[] { false }, requests);
            logger.Verify(log => log.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<InvalidOperationException>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
        }

        [TestMethod]
        public async Task AnUnusablePortFallsBackToAFreeOneUntilTheHostIsDisposed()
        {
            var logger = new Mock<ILogger<EmbeddedWebServerHost>>();
            var configuredPort = new Mock<IWebServer>();
            configuredPort.Setup(s => s.RunAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.FromException(new HttpListenerException(32)));
            var freePort = new Mock<IWebServer>();
            var freePortRuns = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            freePort.Setup(s => s.RunAsync(It.IsAny<CancellationToken>()))
                .Returns<CancellationToken>(token =>
                {
                    freePortRuns.TrySetResult(true);
                    return Task.Delay(System.Threading.Timeout.Infinite, token);
                });
            var requests = new List<bool>();
            var host = new EmbeddedWebServerHost(useRandomPort =>
            {
                requests.Add(useRandomPort);
                return useRandomPort ? freePort.Object : configuredPort.Object;
            }, logger.Object);

            var run = Task.Run(host.RunAsync);
            Assert.AreSame(freePortRuns.Task, await Task.WhenAny(freePortRuns.Task, Task.Delay(Timeout)));
            host.Dispose();

            Assert.AreSame(run, await Task.WhenAny(run, Task.Delay(Timeout)));
            Assert.IsTrue(run.IsCompletedSuccessfully);
            CollectionAssert.AreEqual(new[] { false, true }, requests);
            configuredPort.Verify(s => s.Dispose(), Times.Once);
            freePort.Verify(s => s.Dispose(), Times.Once);
            VerifyLogged(logger, LogLevel.Warning, Times.Once());
            VerifyLogged(logger, LogLevel.Error, Times.Never());
        }

        /// <summary>
        /// Disposing a listening http.sys server ends its RunAsync with an ObjectDisposedException
        /// or, about one time in three, with HttpListenerException 995 (operation aborted). The
        /// former code took that for an unusable port and started a second server on a free port
        /// while the app exited.
        /// </summary>
        [TestMethod]
        public async Task AListenerAbortedByTheShutdownStartsNoServerOnAnotherPort()
        {
            var logger = new Mock<ILogger<EmbeddedWebServerHost>>();
            var server = new Mock<IWebServer>();
            var runs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            server.Setup(s => s.RunAsync(It.IsAny<CancellationToken>()))
                .Returns<CancellationToken>(async token =>
                {
                    runs.TrySetResult(true);
                    try
                    {
                        await Task.Delay(System.Threading.Timeout.Infinite, token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw new HttpListenerException(995);
                    }
                });
            var requests = new List<bool>();
            var host = new EmbeddedWebServerHost(useRandomPort => { requests.Add(useRandomPort); return server.Object; }, logger.Object);

            var run = Task.Run(host.RunAsync);
            Assert.AreSame(runs.Task, await Task.WhenAny(runs.Task, Task.Delay(Timeout)));
            host.Dispose();

            Assert.AreSame(run, await Task.WhenAny(run, Task.Delay(Timeout)));
            Assert.IsTrue(run.IsCompletedSuccessfully);
            CollectionAssert.AreEqual(new[] { false }, requests);
            VerifyLogged(logger, LogLevel.Warning, Times.Never());
            VerifyLogged(logger, LogLevel.Error, Times.Never());
        }

        [TestMethod]
        public async Task AHostDisposedBeforeItsStartCreatesNoServer()
        {
            var created = 0;
            var host = new EmbeddedWebServerHost(_ => { created++; return new Mock<IWebServer>().Object; }, null);

            host.Dispose();
            await host.RunAsync();

            Assert.AreEqual(0, created);
        }

        private static WebServer CreateServer(HttpListenerMode mode, int port, TaskCompletionSource<bool> listening)
        {
            var server = new WebServer(options => options
                    .WithUrlPrefix($"http://localhost:{port}/")
                    .WithMode(mode))
                .WithModule(new ActionModule("/", HttpVerbs.Any, context => context.SendDataAsync(new { })));
            server.StateChanged += (_, e) =>
            {
                if (e.NewState == WebServerState.Listening)
                    listening.TrySetResult(true);
            };
            return server;
        }

        private static void VerifyLogged(Mock<ILogger<EmbeddedWebServerHost>> logger, LogLevel level, Times times)
            => logger.Verify(log => log.Log(level, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), times);

        private static int GetFreeTcpPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
