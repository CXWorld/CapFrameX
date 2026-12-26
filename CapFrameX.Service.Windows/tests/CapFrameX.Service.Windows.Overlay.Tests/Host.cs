using System.Diagnostics;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>The program with its frames, which PresentMon would deliver with administrator rights.</summary>
internal sealed class Host : IDisposable
{
    private readonly Process _process;
    private readonly PresentedFrames _presents;
    private Action<FrameSample>[] _listeners = [];
    private readonly string _name;
    private readonly Lock _counting = new();
    private ulong? _counted;
    private long _countedAt;

    public Host(string build, string api, bool itsOwnHost = true, string runtime = "DXGI", string mode = "Composed: Flip", string? hosts = null)
    {
        _name = $"{(build == "build" ? "x64" : "x86")} {api}";

        var start = new ProcessStartInfo(
            Path.Combine(hosts ?? HookHostTheoryAttribute.Hosts!, build, "bin", "RelWithDebInfo", "cfx_present_host.exe"), ["--api", api, "--seconds", "120"])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        start.Environment["CFX_HOOK_TEST_LOCAL_METRICS"] = "1";
        start.Environment["CFX_HOOK_TEST_LOCAL_DESIGN"] = itsOwnHost ? "1" : "0";

        _process = Process.Start(start)!;
        Assert.Equal("ready", _process.StandardOutput.ReadLine());
        _presents = new PresentedFrames(() => Id, runtime, mode, frame =>
        {
            // PresentMon has nothing to tell of a program that shows no pictures.
            if (!StandsStill)
            {
                Array.ForEach(_listeners, listener => listener(frame));
            }
        });
    }

    public int Id => _process.Id;

    public nint Window
    {
        get
        {
            _process.Refresh();

            return _process.MainWindowHandle;
        }
    }

    /// <summary>
    /// Whether the program shows no pictures although the hook is in it, which counts them. At times Windows takes none from it
    /// for a second or two, with any build of the hook and without one; twice it was 10 seconds (the log of 2026-12-22).
    /// </summary>
    public bool StandsStill
    {
        get
        {
            var presents = HookRenderProgressProbe.Read(Id)?.Presents;

            lock (_counting)
            {
                if (presents != _counted)
                {
                    (_counted, _countedAt) = (presents, Stopwatch.GetTimestamp());
                }

                return presents is not null && Stopwatch.GetElapsedTime(_countedAt).TotalMilliseconds > 250;
            }
        }
    }

    /// <summary>Gives somebody the frames as well.</summary>
    public void Tell(Action<FrameSample> listener) => _listeners = [.. _listeners, listener];

    /// <summary>How many files of the hook are loaded.</summary>
    public int Hooks
    {
        get
        {
            using var process = Process.GetProcessById(Id);

            return process.Modules.Cast<ProcessModule>().Count(module => module.ModuleName.StartsWith("cfx_osd_hook", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>What it is, for the names of files.</summary>
    public string Name => _name;

    /// <summary>Keeps a picture where pictures are asked for.</summary>
    public void Save(WindowPicture picture, string name)
    {
        if (Environment.GetEnvironmentVariable("CAPFRAMEX_HOOK_PICTURES") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            picture.Save(Path.Combine(folder, $"{_name} {name}.bmp"));
        }
    }

    public async Task<WindowPicture> Picture(string name)
    {
        // The picture after the change, on the screen: 400 ms in which the program shows some.
        var patience = new Patience();

        for (var steps = 0; steps < 8 && patience.IsLeft; steps++)
        {
            await Task.Delay(50);

            if (StandsStill)
            {
                patience.Pass(0.05, standsStill: true);
                steps = -1;
            }
        }

        _process.Refresh();
        var picture = WindowPicture.Of(_process.MainWindowHandle);

        Save(picture, name);

        return picture;
    }

    /// <summary>The program is still there and ends by itself when it is closed, with the hook in it.</summary>
    public async Task Ends()
    {
        Assert.False(_process.HasExited);
        _process.Refresh();
        Assert.True(_process.CloseMainWindow());
        await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, _process.ExitCode);
    }

    public void Dispose()
    {
        _presents.DisposeAsync().AsTask().Wait();

        if (!_process.HasExited)
        {
            _process.Kill();
            _process.WaitForExit();
        }
    }
}

/// <summary>
/// How long a test waits for the overlay: 10 seconds in which the program shows pictures, so that an overlay that comes late
/// is noticed, and 30 more in which the program itself stands still, which says nothing about the overlay.
/// </summary>
internal sealed class Patience
{
    private double _shown;
    private double _still;

    public bool IsLeft => _shown < 10 && _still < 30;

    public void Pass(double seconds, bool standsStill)
    {
        if (standsStill)
        {
            _still += seconds;
        }
        else
        {
            _shown += seconds;
        }
    }

    public override string ToString() => FormattableString.Invariant($"{_shown:0.#} s of pictures and {_still:0.#} s in which the program stood still");
}
