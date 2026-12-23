using System.Diagnostics;
using CapFrameX.Service.Api.Hosting;

namespace CapFrameX.Service.Api.Tests;

/// <summary>Whoever sets the time of the end has his answer when the service has ended, and not before.</summary>
public sealed class ServiceEndTests
{
    [Fact]
    public async Task The_answer_waits_until_everything_is_given_back()
    {
        var asked = 0;
        using var end = new ServiceEnd(() => Interlocked.Increment(ref asked));

        var answer = Task.Run(() => end.StopAndWait(TimeSpan.FromSeconds(30)));
        await Task.Delay(150);
        Assert.Equal(1, asked);
        Assert.False(answer.IsCompleted);

        end.Completed();

        Assert.True(await answer.WaitAsync(TimeSpan.FromSeconds(5)));

        // The console host's signal may follow the window's message.
        Assert.True(end.StopAndWait(TimeSpan.Zero));
    }

    [Fact]
    public void The_answer_does_not_wait_for_ever()
    {
        using var end = new ServiceEnd(() => { });
        var clock = Stopwatch.StartNew();

        Assert.False(end.StopAndWait(TimeSpan.FromMilliseconds(100)));

        Assert.InRange(clock.Elapsed.TotalSeconds, 0.05, 5);

        // Windows waits for five seconds and then ends the process where it stands.
        Assert.InRange(ServiceEnd.Patience.TotalSeconds, 4, 5);
    }
}
