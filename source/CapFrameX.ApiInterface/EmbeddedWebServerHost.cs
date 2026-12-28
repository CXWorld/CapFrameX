using EmbedIO;
using Microsoft.Extensions.Logging;
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace CapFrameX.Remote
{
    /// <summary>
    /// Runs the embedded web server from the start of the app to its exit. The task of
    /// <see cref="RunAsync"/> never faults, so nothing reaches
    /// <see cref="TaskScheduler.UnobservedTaskException"/>.
    /// </summary>
    /// <remarks>
    /// Disposing the server while it waits for a request ended its <c>RunAsync</c> with an
    /// <see cref="ObjectDisposedException"/> from <c>HttpListener.EndGetContext</c>. Nothing
    /// awaited that task, so the finalizer reported it minutes after the exit sequence as an
    /// "Unhandled exception" (crash reports of 1.7.1.6). The host now stops the server through a
    /// cancellation token before it disposes it, and whatever the server throws after that counts
    /// as part of the shutdown.
    /// </remarks>
    public sealed class EmbeddedWebServerHost : IDisposable
    {
        private readonly Func<bool, IWebServer> _createServer;
        private readonly ILogger<EmbeddedWebServerHost> _logger;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly object _lock = new object();

        /// <summary>Guarded by <see cref="_lock"/>.</summary>
        private IWebServer _server;

        /// <summary>Guarded by <see cref="_lock"/>.</summary>
        private bool _disposed;

        /// <param name="createServer">Creates the server; the argument asks for a free port
        /// instead of the configured one.</param>
        public EmbeddedWebServerHost(Func<bool, IWebServer> createServer, ILogger<EmbeddedWebServerHost> logger)
        {
            _createServer = createServer ?? throw new ArgumentNullException(nameof(createServer));
            _logger = logger;
        }

        /// <summary>
        /// Runs the server on the configured port, or on a free one when the configured port
        /// cannot be used, until <see cref="Dispose"/>. Completes without a fault in every case.
        /// </summary>
        public async Task RunAsync()
        {
            // Before the server logs its first message, which would start the timer.
            if (!SwanConsoleTimer.Stop())
                _logger?.LogDebug("The console timer of the web server library keeps running.");

            try
            {
                try
                {
                    await RunServerAsync(useRandomPort: false).ConfigureAwait(false);
                }
                catch (HttpListenerException ex) when (!_stop.IsCancellationRequested)
                {
                    _logger?.LogWarning(ex, "The embedded web server cannot listen on its configured port. It uses a free port instead.");
                    await RunServerAsync(useRandomPort: true).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (_stop.IsCancellationRequested)
            {
                _logger?.LogDebug(ex, "The embedded web server ended with its shutdown.");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "The embedded web server stopped.");
            }
        }

        private Task RunServerAsync(bool useRandomPort)
        {
            IWebServer previous;
            IWebServer server;
            lock (_lock)
            {
                if (_disposed)
                    return Task.CompletedTask;

                previous = _server;
                server = _createServer(useRandomPort);
                _server = server;
            }

            previous?.Dispose();
            return server.RunAsync(_stop.Token);
        }

        /// <summary>
        /// Stops the server and releases it. A server that was not created yet never will be.
        /// </summary>
        public void Dispose()
        {
            IWebServer server;
            lock (_lock)
            {
                if (_disposed)
                    return;

                _disposed = true;
                server = _server;
                _server = null;
            }

            _stop.Cancel();
            server?.Dispose();
        }
    }
}
