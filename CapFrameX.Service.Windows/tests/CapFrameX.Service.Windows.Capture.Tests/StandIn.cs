using System.Diagnostics;
using System.Runtime.Versioning;

namespace CapFrameX.Service.Capture.Tests;

/// <summary>
/// An installation whose PresentMon is the stand-in of <c>CapFrameX.PresentMonStandIn</c>, and a process for a game. Nothing of
/// it needs administrator rights, opens a window or touches a trace session of this PC.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class StandIn : IDisposable
{
    private const string Program = "CapFrameX.PresentMonStandIn";
    private const string GameVariable = "CFX_STANDIN_GAME";
    private const string FailsVariable = "CFX_STANDIN_FAILS";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("CfxPresentMonStandIn_");
    private readonly List<Process> _started = [];

    public StandIn()
    {
        var target = _folder.CreateSubdirectory("PresentMon").FullName;

        // The program finds its assembly beside it by that one's name, so only the program is renamed.
        File.Copy(Path.Combine(AppContext.BaseDirectory, Program + ".exe"), Executable);

        foreach (var extension in new[] { ".dll", ".runtimeconfig.json" })
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, Program + extension), Path.Combine(target, Program + extension));
        }

        Game = Run("--idle");
        Environment.SetEnvironmentVariable(GameVariable, Game.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The installation folder.</summary>
    public string Folder => _folder.FullName;

    /// <summary>A session name of this test's own.</summary>
    public string SessionName { get; } = "CfxTest-" + Guid.NewGuid().ToString("N");

    /// <summary>The process whose frames it reports.</summary>
    public Process Game { get; }

    /// <summary>The error every start from now on ends with; <c>null</c> for none.</summary>
    public static string? Fails
    {
        set => Environment.SetEnvironmentVariable(FailsVariable, value);
    }

    private string Executable => Path.Combine(_folder.FullName, "PresentMon", Path.GetFileName(new PresentMonServiceConfiguration().FileName));

    /// <summary>The PresentMons of this installation that run now, the game not among them.</summary>
    public IReadOnlyList<Process> Running =>
        [.. Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Executable)).Where(process => process.Id != Game.Id && IsOurs(process))];

    /// <summary>Starts the program with these arguments, as another program on this PC would.</summary>
    public Process Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(Executable, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        var process = Process.Start(start)!;
        process.BeginOutputReadLine();
        _started.Add(process);

        return process;
    }

    /// <summary>Ends a session by its name, as whoever starts under the same name does.</summary>
    /// <returns>Whether there was one.</returns>
    public bool EndSession(string name)
    {
        using var end = Run("--session_name", name, "--terminate_existing_session");
        end.WaitForExit();
        _started.Remove(end);

        return end.ExitCode == 0;
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(GameVariable, null);
        Fails = null;

        foreach (var process in _started.Concat(Running))
        {
            try
            {
                process.Kill();
                process.WaitForExit(2000);
            }
            catch (InvalidOperationException)
            {
                // Gone already.
            }

            process.Dispose();
        }

        try
        {
            _folder.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A temporary folder that outlives the run is not a test failure.
        }
    }

    private bool IsOurs(Process process)
    {
        try
        {
            return string.Equals(process.MainModule?.FileName, Executable, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}

/// <summary>
/// The tests with the stand-in: it is told what to do through the environment, and one test looks for a PresentMon that nobody
/// may start, so nothing runs beside them.
/// </summary>
[CollectionDefinition(Collection, DisableParallelization = true)]
public sealed class StandInTests
{
    public const string Collection = "The stand-in for PresentMon";
}

internal static class Eventually
{
    /// <summary>Waits, in real time, until the condition holds.</summary>
    public static async Task True(Func<bool> condition, string otherwise, int seconds = 10)
    {
        var clock = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(clock.Elapsed.TotalSeconds < seconds, otherwise);
            await Task.Delay(10);
        }
    }
}
