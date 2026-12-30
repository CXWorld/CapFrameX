using System.Diagnostics;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Capture.FrameSource;

/// <summary>
/// Runs the PresentMon build that ships with the service, with CapFrameX 1.9.x's switches, and
/// reads its standard output.
/// </summary>
/// <remarks>
/// <para>
/// PresentMon is resolved from the installation directory only (Windows plan section 4: no endpoint
/// names an executable). It is started without <c>runas</c>: the service is elevated, and a
/// PresentMon that re-executes itself takes the redirected output - the capture - with it.
/// </para>
/// <para>
/// It runs in a trace session of a name nobody else uses. Until 2026-12-23 it was PresentMon's default, the one CapFrameX 1.x
/// uses, and there whoever starts ends the one before: 1.x ended the service's PresentMon, and the service that of 1.x. With
/// names of their own both run side by side. Before a start and after a stop it ends the session a crashed instance left
/// behind (<c>--terminate_existing_session</c>), which by that name can only be its own.
/// </para>
/// </remarks>
public sealed class PresentMonLauncher : IPresentMonLauncher
{
    /// <summary>The build that ships with the service.</summary>
    public const string PresentMonVersion = "2.6.3";

    internal const string ExecutableName = "CX-PresentMon-" + PresentMonVersion + "-x64.exe";

    private readonly string _path;
    private readonly string _sessionName;
    private readonly ILogger<PresentMonLauncher> _logger;
    private readonly Lock _gate = new();
    private Process? _process;

    /// <summary>Creates the launcher for the PresentMon beside the service.</summary>
    /// <param name="logger">Records starts, stops and PresentMon's errors.</param>
    /// <param name="sessionName">
    /// The trace session, which no other service on this PC may use at the same time: the host puts its port into it.
    /// </param>
    /// <param name="baseDirectory">The installation directory; the service's own by default.</param>
    public PresentMonLauncher(
        ILogger<PresentMonLauncher> logger,
        string sessionName = PresentMonServiceConfiguration.DefaultSessionName,
        string? baseDirectory = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _sessionName = sessionName ?? throw new ArgumentNullException(nameof(sessionName));
        _path = Path.Combine(baseDirectory ?? AppContext.BaseDirectory, "PresentMon", ExecutableName);
    }

    /// <inheritdoc />
    public PlatformAvailability Availability
    {
        get
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
            {
                return PlatformAvailability.Unavailable("PresentMon needs Windows 10 version 1607 or later.");
            }

            return File.Exists(_path)
                ? PlatformAvailability.Available
                : PlatformAvailability.Unavailable($"PresentMon is missing from '{Path.GetDirectoryName(_path)}'. Repair the installation.");
        }
    }

    /// <inheritdoc />
    public string Version => PresentMonVersion;

    /// <inheritdoc />
    public uint? LostEvents => TraceSession.GetLostEvents(_sessionName);

    /// <inheritdoc />
    public bool IsIntelSessionOrphaned => IntelTraceSession.IsOrphaned();

    /// <inheritdoc />
    public bool Start(Action<string> onLine, Action<string> onEnded)
    {
        ArgumentNullException.ThrowIfNull(onLine);
        ArgumentNullException.ThrowIfNull(onEnded);

        lock (_gate)
        {
            if (_process is not null)
            {
                return true;
            }

            Terminate();

            var configuration = PresentMonServiceConfiguration.CreateDefault(_sessionName);
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _path,
                    Arguments = configuration.Arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(_path)!,
                },
                EnableRaisingEvents = true,
            };

            string? error = null;

            process.OutputDataReceived += (_, line) =>
            {
                if (line.Data is { } data)
                {
                    onLine(data);
                }
            };
            process.ErrorDataReceived += (_, line) =>
            {
                if (!string.IsNullOrWhiteSpace(line.Data))
                {
                    _logger.LogWarning("PresentMon: {Line}", line.Data);

                    // Its last word on why it ends, if it has one; warnings are about something else.
                    if (line.Data.StartsWith("error:", StringComparison.OrdinalIgnoreCase))
                    {
                        Volatile.Write(ref error, line.Data["error:".Length..].Trim());
                    }
                }
            };
            // Not on the event's own thread: it holds a lock of the process there, and Stop, which holds the gate, waits for that
            // very lock when it disposes the process.
            process.Exited += (_, _) => _ = Task.Run(() => OnExitedAsync(process, () => Volatile.Read(ref error), onEnded));

            try
            {
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _logger.LogError(exception, "PresentMon could not be started from '{Path}'.", _path);
                process.Dispose();

                return false;
            }

            _process = process;
            _logger.LogInformation("PresentMon {Version} started (PID {ProcessId}): {Arguments}", PresentMonVersion, process.Id, configuration.Arguments);

            return true;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (_gate)
        {
            var process = _process;
            _process = null;

            if (process is null)
            {
                return;
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _logger.LogWarning(exception, "PresentMon could not be stopped.");
            }
            finally
            {
                process.Dispose();
            }

            Terminate();
            _logger.LogInformation("PresentMon stopped.");
        }
    }

    /// <summary>Tells an end from outside from one of <see cref="Stop"/>, and passes the first on.</summary>
    private async Task OnExitedAsync(Process process, Func<string?> error, Action<string> onEnded)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_process, process))
            {
                return;
            }

            _process = null;
        }

        // An exception on this thread would end the service.
        try
        {
            // The exit is known before its last lines are read; they may say why.
            using (var patience = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
            {
                try
                {
                    await process.WaitForExitAsync(patience.Token);
                }
                catch (OperationCanceledException)
                {
                    // Something else holds its output open. The reason is only a courtesy.
                }
            }

            var reason = $"exit code {process.ExitCode}" + (error() is { Length: > 0 } text ? $": {text}" : string.Empty);
            process.Dispose();
            _logger.LogWarning("PresentMon ended without having been stopped ({Reason}).", reason);
            onEnded(reason);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "PresentMon's end could not be handled.");
        }
    }

    /// <summary>Ends the session a previous instance of this service may have left.</summary>
    private void Terminate()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            using var terminate = Process.Start(new ProcessStartInfo
            {
                FileName = _path,
                Arguments = PresentMonServiceConfiguration.TerminateArguments(_sessionName),
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            if (terminate is not null && !terminate.WaitForExit(2000))
            {
                terminate.Kill();
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _logger.LogWarning(exception, "PresentMon's previous session could not be ended.");
        }
    }
}
