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
/// Before a start and after a stop it ends any session a crashed instance left behind
/// (<c>--terminate_existing_session</c>), as 1.x does.
/// </para>
/// </remarks>
public sealed class PresentMonLauncher : IPresentMonLauncher
{
    /// <summary>The build that ships with the service.</summary>
    public const string PresentMonVersion = "2.6.1";

    internal const string ExecutableName = "CX-PresentMon-" + PresentMonVersion + "-x64.exe";

    private readonly string _path;
    private readonly ILogger<PresentMonLauncher> _logger;
    private readonly Lock _gate = new();
    private Process? _process;

    /// <summary>Creates the launcher for the PresentMon beside the service.</summary>
    /// <param name="logger">Records starts, stops and PresentMon's errors.</param>
    /// <param name="baseDirectory">The installation directory; the service's own by default.</param>
    public PresentMonLauncher(ILogger<PresentMonLauncher> logger, string? baseDirectory = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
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
    public bool Start(Action<string> onLine)
    {
        ArgumentNullException.ThrowIfNull(onLine);

        lock (_gate)
        {
            if (_process is not null)
            {
                return true;
            }

            Terminate();

            var configuration = PresentMonServiceConfiguration.CreateDefault();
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
                }
            };
            process.Exited += (_, _) => _logger.LogInformation("PresentMon exited.");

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

    /// <summary>Ends the ETW session a previous instance may have left.</summary>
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
                Arguments = "--terminate_existing_session",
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
