using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CapFrameX.Setup.Actions;

namespace CapFrameX.Setup.Actions.Tests;

/// <summary>How the setup finds what runs of CapFrameX, and how it asks it to end. Nothing here is ever to be seen.</summary>
public sealed class RunningProgramsTests : IDisposable
{
    private readonly string _own = Path.Combine(Path.GetTempPath(), "cfx-setup-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public RunningProgramsTests() => Directory.CreateDirectory(_own);

    public void Dispose()
    {
        // A program that was just ended may hold its file for a moment.
        for (var tries = 0; Directory.Exists(_own); tries++)
        {
            try
            {
                Directory.Delete(_own, recursive: true);
            }
            catch (Exception exception) when (tries < 50 && exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    [Fact]
    public void What_runs_out_of_the_folder_is_found_and_ended_and_nothing_else()
    {
        using var inside = Start(Path.Combine(_own, "CapFrameX", "service"));
        using var beside = Start(Path.Combine(_own, "CapFrameX 1.9"));

        var running = RunningPrograms.Of([Path.Combine(_own, "CapFrameX")]);

        Assert.Equal([inside.Id], running.Select(program => program.Id));
        Assert.Single(RunningPrograms.StillThere(running, TimeSpan.FromMilliseconds(200)));

        RunningPrograms.End(running, _log.Add);

        Assert.Empty(RunningPrograms.StillThere(running, TimeSpan.FromSeconds(5)));
        Assert.False(beside.HasExited);

        beside.Kill();
        beside.WaitForExit();
    }

    [Fact]
    public async Task The_service_is_asked_by_its_api_and_its_token_is_in_no_log()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var asked = Task.Run(() =>
        {
            using var client = listener.AcceptTcpClient();
            using var stream = client.GetStream();
            var request = new StringBuilder();
            var buffer = new byte[4096];

            while (!request.ToString().Contains("\r\n\r\n"))
            {
                request.Append(Encoding.ASCII.GetString(buffer, 0, stream.Read(buffer, 0, buffer.Length)));
            }

            var answer = Encoding.ASCII.GetBytes("HTTP/1.1 202 Accepted\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            stream.Write(answer, 0, answer.Length);

            return request.ToString();
        });

        File.WriteAllText(Path.Combine(_own, "service.port"), $"{((IPEndPoint)listener.LocalEndpoint).Port}\n");
        File.WriteAllText(Path.Combine(_own, "service.token"), "a-secret");
        RunningPrograms.AskService(_own, _log.Add);

        var request = await asked;
        listener.Stop();

        // What the service's guard wants to see (LocalApiGuard): its own address, the token, and no other origin.
        Assert.StartsWith("POST /api/app/shutdown HTTP/1.1\r\n", request);
        Assert.Contains("X-CapFrameX-Token: a-secret\r\n", request);
        Assert.Contains("Host: 127.0.0.1:", request);
        Assert.DoesNotContain("Origin:", request);
        Assert.Contains("202", _log.Single());
        Assert.DoesNotContain("a-secret", _log.Single());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nonsense")]
    [InlineData("99999999999")]
    [InlineData("70000")]
    public void A_service_that_cannot_be_asked_is_no_error(string? port)
    {
        if (port is not null)
        {
            File.WriteAllText(Path.Combine(_own, "service.port"), port);
            File.WriteAllText(Path.Combine(_own, "service.token"), "a-secret");
        }

        RunningPrograms.AskService(_own, _log.Add);

        Assert.Contains("could not be asked", _log.Single());
    }

    [Fact]
    public void A_window_is_asked_to_close_also_while_it_is_hidden()
    {
        // 1.x hides its window while it is only an icon beside the clock.
        var closed = new ManualResetEventSlim();
        using var made = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            using var window = new Form { Text = "CapFrameX" };
            window.FormClosed += (_, _) =>
            {
                closed.Set();
                Application.ExitThread();
            };
            _ = window.Handle;
            made.Set();
            Application.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(made.Wait(TimeSpan.FromSeconds(10)));

        using var own = Process.GetCurrentProcess();
        RunningPrograms.AskWindows(own);

        Assert.True(closed.Wait(TimeSpan.FromSeconds(10)));
    }

    /// <summary>A program of Windows' own that waits, started from a folder of the test's.</summary>
    private static Process Start(string folder)
    {
        Directory.CreateDirectory(folder);
        var program = Path.Combine(folder, "CapFrameX.Test.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), program);

        return Process.Start(new ProcessStartInfo(program, "-n 60 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
    }
}
