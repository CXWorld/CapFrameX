using System.Diagnostics;
using System.Globalization;

// Stands in for PresentMon in the tests: it takes the same switches, writes the same columns, and its session can be ended by
// name from another process, as that of the real one. The words and exit codes are those CX-PresentMon 2.6.1 gave on 2026-12-23.
//
// CFX_STANDIN_GAME    the process whose frames it writes, 100 per second; none without it
// CFX_STANDIN_FAILS   an error it ends with at once
// --idle              no PresentMon at all: a process that only runs, for the tests to use as the game

if (args.Contains("--idle"))
{
    Thread.Sleep(TimeSpan.FromMinutes(5));

    return 0;
}

var name = Value("--session_name") ?? "PresentMon";
var channel = @"Local\CfxPresentMonStandIn_" + name;

if (args.Contains("--terminate_existing_session"))
{
    if (End(channel))
    {
        return 0;
    }

    Console.Error.WriteLine("error: no existing sessions found: " + name);

    return 7;
}

if (Environment.GetEnvironmentVariable("CFX_STANDIN_FAILS") is { Length: > 0 } error)
{
    Console.Error.WriteLine("warning: this is about something else.");
    Console.Error.WriteLine("error: " + error);

    return 6;
}

if (args.Contains("--stop_existing_session"))
{
    End(channel);
}

using var ended = new EventWaitHandle(false, EventResetMode.ManualReset, channel);

var game = Environment.GetEnvironmentVariable("CFX_STANDIN_GAME");
Console.WriteLine(
    "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,FrameType,"
    + "TimeInSeconds,MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI,MsRenderPresentLatency,"
    + "MsUntilDisplayed,MsPCLatency,CPUStartQPCTimeInMs,MsBetweenAppStart,MsCPUBusy,MsCPUWait,MsGPULatency,MsGPUTime,MsGPUBusy,"
    + "MsGPUWait,MsAnimationError,AnimationTime,MsFlipDelay");

while (!ended.WaitOne(10))
{
    if (game is null)
    {
        continue;
    }

    var now = (Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency).ToString("0.0000", CultureInfo.InvariantCulture);
    Console.WriteLine(
        $"Game.exe,{game},0x0000022D1B4B0BE0,DXGI,0,0,1,Hardware: Independent Flip,Application,"
        + $"12.5,10,10,10,0.42,7.81,9.12,11.73,{now},10,4.21,5.8,3.10,6.80,6.5,1.90,0.15,12.4,0.05");
}

return 0;

string? Value(string option)
{
    var at = Array.IndexOf(args, option);

    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

// Ends the session of that name and waits until it is gone.
static bool End(string channel)
{
    if (!OperatingSystem.IsWindows() || !EventWaitHandle.TryOpenExisting(channel, out var session))
    {
        return false;
    }

    using (session)
    {
        session.Set();
    }

    for (var i = 0; i < 100 && EventWaitHandle.TryOpenExisting(channel, out var still); i++)
    {
        still.Dispose();
        Thread.Sleep(10);
    }

    return true;
}
