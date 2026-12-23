using System.Diagnostics;
using System.Runtime.InteropServices;
using CapFrameX.Service.Windows.Platform.Lifecycle;

namespace CapFrameX.Service.Windows.Platform.Tests.Lifecycle;

/// <summary>The window nobody sees: Windows reaches it, and the end of the session waits for the service.</summary>
public sealed class ServiceWindowTests
{
    private const uint QueryEndSession = 0x0011;
    private const uint EndSession = 0x0016;

    [Fact]
    public void It_is_among_the_top_level_windows_and_not_to_be_seen()
    {
        // A message-only window is not among them, and hears neither of a new taskbar nor of the end of the session.
        using var window = new ServiceWindow(() => { });
        var found = false;

        EnumWindows((handle, _) =>
        {
            found |= handle == window.Handle;

            return true;
        }, 0);

        Assert.True(found);
        Assert.False(IsWindowVisible(window.Handle));
    }

    [Fact]
    public async Task The_end_of_the_session_is_answered_when_the_service_has_ended()
    {
        using var ended = new ManualResetEventSlim();
        var asked = 0;
        using var window = new ServiceWindow(() =>
        {
            Interlocked.Increment(ref asked);
            ended.Wait(TimeSpan.FromSeconds(30));
        });

        // Whether the session may end: yes, at once, and nothing happens yet, because somebody else may say no.
        Assert.Equal(1, SendMessage(window.Handle, QueryEndSession, 0, 0));
        Assert.Equal(0, SendMessage(window.Handle, EndSession, 0, 0));
        Assert.Equal(0, asked);

        var answer = Task.Run(() => SendMessage(window.Handle, EndSession, 1, 0));
        await Until(() => Volatile.Read(ref asked) == 1);
        Assert.False(answer.IsCompleted);

        // The service gives everything back meanwhile, the window itself included: nobody waits for the thread that waits.
        var clock = Stopwatch.StartNew();
        Assert.False(window.Invoke(() => { }));
        window.Dispose();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"it took {clock.Elapsed}");
        Assert.False(answer.IsCompleted);

        ended.Set();
        Assert.Equal(0, await answer.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void It_is_gone_with_its_thread_and_a_new_one_can_come()
    {
        var window = new ServiceWindow(() => { });
        var handle = window.Handle;
        window.Dispose();
        window.Dispose();

        Assert.False(IsWindow(handle));
        Assert.False(window.Invoke(() => { }));

        using var next = new ServiceWindow(() => { });
        Assert.True(next.Invoke(() => { }));
    }

    [Fact]
    public void An_error_in_a_message_does_not_reach_Windows()
    {
        using var window = new ServiceWindow(() => throw new InvalidOperationException());

        Assert.Equal(0, SendMessage(window.Handle, EndSession, 1, 0));
    }

    internal static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "it never came to that");
            await Task.Delay(5);
        }
    }

    private delegate bool Each(nint window, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Each each, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    internal static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
}
