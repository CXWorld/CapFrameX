using System.Diagnostics;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>The program with its frames, which PresentMon would deliver with administrator rights.</summary>
internal sealed class Host : IDisposable
{
    private readonly Process _process;
    private readonly PresentedFrames _presents;
    private Action<FrameSample>[] _listeners = [];
    private readonly string _name;

    public Host(string build, string api, bool itsOwnHost = true, string runtime = "DXGI", string mode = "Composed: Flip")
    {
        _name = $"{(build == "build" ? "x64" : "x86")} {api}";

        var start = new ProcessStartInfo(
            Path.Combine(HookHostTheoryAttribute.Hosts!, build, "bin", "RelWithDebInfo", "cfx_present_host.exe"), ["--api", api, "--seconds", "45"])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        start.Environment["CFX_HOOK_TEST_LOCAL_METRICS"] = "1";
        start.Environment["CFX_HOOK_TEST_LOCAL_DESIGN"] = itsOwnHost ? "1" : "0";

        _process = Process.Start(start)!;
        Assert.Equal("ready", _process.StandardOutput.ReadLine());
        _presents = new PresentedFrames(() => Id, runtime, mode, frame => Array.ForEach(_listeners, listener => listener(frame)));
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
        await Task.Delay(400); // the picture after the change, on the screen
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
