using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Pmd;
using CapFrameX.Service.Pmd;
using CapFrameX.Service.Shared.Tests.Power;
using CapFrameX.Service.Windows.Pmd.Tests;

namespace CapFrameX.Service.Linux.Tests.Pmd;

/// <summary>A test for the kernel of Linux, which there is none of elsewhere.</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip = "Needs a terminal of Linux.";
        }
    }
}

/// <summary>The serial port itself, with a device at the other end of a pseudo terminal, and both meters over it.</summary>
public sealed class SerialPortTests
{
    private static readonly byte[] EveryByte = [.. Enumerable.Range(0, 256).Select(value => (byte)value)];

    [LinuxFact]
    public void Every_byte_arrives_as_it_was_sent_in_both_directions_and_none_comes_back()
    {
        using var device = new PseudoTerminal();
        using var port = SerialPort.Open(device.Port, 921600);

        // Among them those a terminal would act on: the end of a line, of a file, of a program, and the stop of the flow.
        device.Send(EveryByte);
        Assert.Equal(EveryByte, ReadAll(port, 256));
        Assert.Empty(device.Receive(100));

        port.Write(EveryByte);
        Assert.Equal(EveryByte, device.Receive());
    }

    [LinuxFact]
    public void A_read_waits_for_its_time_and_no_longer()
    {
        using var device = new PseudoTerminal();
        using var port = SerialPort.Open(device.Port, 115200);
        var buffer = new byte[16];

        port.ReadTimeout = 100;
        var since = Stopwatch.GetTimestamp();
        Assert.Equal(0, port.Read(buffer));
        Assert.InRange(Stopwatch.GetElapsedTime(since).TotalMilliseconds, 95, 400);

        port.ReadTimeout = 0;
        since = Stopwatch.GetTimestamp();
        Assert.Equal(0, port.Read(buffer));
        Assert.InRange(Stopwatch.GetElapsedTime(since).TotalMilliseconds, 0, 50);

        port.ReadTimeout = 5000;
        device.Send([1, 2, 3]);
        since = Stopwatch.GetTimestamp();
        Assert.Equal(3, port.Read(buffer));
        Assert.InRange(Stopwatch.GetElapsedTime(since).TotalMilliseconds, 0, 1000);
    }

    [LinuxFact]
    public async Task What_comes_in_pieces_is_handed_out_together_where_that_is_wanted()
    {
        using var device = new PseudoTerminal();
        using var port = SerialPort.Open(device.Port, 921600, gather: 200);
        var read = Task.Run(() => port.Read(new byte[64]));

        for (var piece = 0; piece < 5; piece++)
        {
            await Task.Delay(10);
            device.Send([1, 2]);
        }

        Assert.Equal(10, await read.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [LinuxFact]
    public async Task Closing_ends_a_read_that_waits()
    {
        foreach (var gather in new[] { 0, 5000 })
        {
            using var device = new PseudoTerminal();
            var port = SerialPort.Open(device.Port, 115200, gather);
            port.ReadTimeout = 30_000;
            var read = Task.Run(() => port.Read(new byte[16]));
            await Task.Delay(100);

            if (gather > 0)
            {
                device.Send([1]);
                await Task.Delay(100);
            }

            Assert.False(read.IsCompleted);
            port.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => read.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Throws<ObjectDisposedException>(() => port.Read(new byte[16]));
            Assert.Throws<ObjectDisposedException>(() => port.Write([1]));
            port.Dispose();
        }
    }

    [LinuxFact]
    public async Task A_device_that_is_pulled_out_ends_it_as_well()
    {
        var device = new PseudoTerminal();
        using var port = SerialPort.Open(device.Port, 115200);
        port.ReadTimeout = 30_000;
        var read = Task.Run(() => port.Read(new byte[16]));
        await Task.Delay(100);

        device.Dispose();

        await Assert.ThrowsAsync<IOException>(() => read.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Throws<IOException>(() => port.Write([1]));
    }

    [LinuxFact]
    [SupportedOSPlatform("linux")]
    public void What_cannot_be_opened_says_why()
    {
        using var device = new PseudoTerminal();

        Assert.Throws<IOException>(() => SerialPort.Open("/dev/ttyCapFrameX", 115200));
        Assert.Contains("no serial port", Assert.Throws<IOException>(() => SerialPort.Open("/dev/null", 115200)).Message);

        // Root may do all of it.
        if (Environment.IsPrivilegedProcess)
        {
            return;
        }

        using (File.OpenHandle(device.Port, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            using (SerialPort.Open(device.Port, 115200))
            {
                Assert.Throws<IOException>(() => SerialPort.Open(device.Port, 115200));
            }

            SerialPort.Open(device.Port, 115200).Dispose();
        }

        File.SetUnixFileMode(device.Port, UnixFileMode.None);
        Assert.Throws<UnauthorizedAccessException>(() => SerialPort.Open(device.Port, 115200));
    }

    [LinuxFact]
    public void A_port_says_which_group_may_use_it()
    {
        Assert.Equal(0u, Libc.GroupOf("/"));
        Assert.Null(Libc.GroupOf("/no/such/file"));
    }

    [LinuxFact]
    public async Task A_BENCHLAB_measures_over_it_until_it_is_pulled_out()
    {
        foreach (var contract in BenchlabContract.All)
        {
            using var device = new PseudoTerminal();
            var played = new PlayedBenchlab(contract);
            var answers = Task.Run(() =>
            {
                while (device.Receive(2000) is [var question, ..])
                {
                    device.Send(played.Answer(question));
                }
            });
            var samples = new ConcurrentQueue<PowerSample>();
            var ended = new TaskCompletionSource<string>();
            await using var measurement = await new BenchlabSerialMeter(() => [device.Port], port => SerialPort.Open(port, BenchlabSerialMeter.BaudRate))
                .StartAsync(new PowerMeterOptions(null, 25), samples.Enqueue, ended.SetResult);
            await PlayedPowenetics.Until(() => samples.Count > 4);

            Assert.All(samples, sample => Assert.Equal((540f, 36f, 792f), (sample.Gpu, sample.Cpu, sample.System)));
            Assert.Equal(contract.Lines + 4, measurement.Rails.Count);

            device.Dispose();
            Assert.Equal("The connection to the device was lost.", await ended.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            await answers;
        }
    }

    [LinuxFact]
    public async Task A_Powenetics_measures_over_it_until_it_is_pulled_out()
    {
        using var device = new PseudoTerminal();
        using var stop = new CancellationTokenSource();
        var told = new List<byte>();
        var sends = Task.Run(async () =>
        {
            while (told.Count < 8)
            {
                told.AddRange(device.Receive());
            }

            // A thousand packets a second, a few at a time as the clock of the PC allows.
            var since = Stopwatch.GetTimestamp();

            for (var number = 0; !stop.IsCancellationRequested; await Task.Delay(1))
            {
                for (; number < Stopwatch.GetElapsedTime(since).TotalMilliseconds; number++)
                {
                    device.Send(PlayedPowenetics.Packet(number, offset => offset == 62 ? (12_000, 25_000) : (12_000, 1_000)));
                }
            }
        });
        var samples = new ConcurrentQueue<PowerSample>();
        var ended = new TaskCompletionSource<string>();
        await using var measurement = await new PoweneticsMeter(port => SerialPort.Open(port, PoweneticsMeter.BaudRate, gather: 10), () => [device.Port])
            .StartAsync(new PowerMeterOptions(device.Port, 10), samples.Enqueue, ended.SetResult);
        await PlayedPowenetics.Until(() => samples.Count > 200 && measurement.Rails.Count > 0);

        Assert.Equal([0xCA, 0xAC, 0xBD, 0x01, 0xCA, 0xAC, 0xBD, 0x90], told);
        Assert.Equal(0, measurement.Lost);
        Assert.All(samples.Skip(1), sample => Assert.Equal((348f, 36f), (sample.Gpu, sample.Cpu)));
        Assert.Equal(300, Assert.Single(measurement.Rails, rail => rail.Name == "PCIe 1").Watts, 3);

        stop.Cancel();
        await sends;
        device.Dispose();
        Assert.Equal("The connection to the device was lost.", await ended.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private static byte[] ReadAll(SerialPort port, int count)
    {
        var all = new List<byte>();
        var buffer = new byte[64];

        while (all.Count < count && port.Read(buffer) is > 0 and var read)
        {
            all.AddRange(buffer[..read]);
        }

        return [.. all];
    }
}
