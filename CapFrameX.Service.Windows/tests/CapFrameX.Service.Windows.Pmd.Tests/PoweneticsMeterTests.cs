using System.Diagnostics;
using System.Reflection;
using CapFrameX.PMD.Powenetics;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Pmd;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Pmd.Tests;

/// <summary>What the bytes of a Powenetics mean, and what becomes of a measurement when the device goes.</summary>
public sealed class PoweneticsMeterTests
{
    private static PoweneticsMeter Meter(PlayedPowenetics device) => new(port => port == "COM5" ? device : throw new IOException("Not found."), () => ["COM5"]);

    [Fact]
    public void A_packet_means_what_1x_makes_of_it()
    {
        PoweneticsChannelExtensions.Initialize();
        var random = new Random(7);
        var heard = new List<PoweneticsChannel[]>();
        var driver = new PoweneticsUSBDriver(NullLogger<PoweneticsUSBDriver>.Instance);
        using var subscription = driver.PmdChannelStream.Subscribe(new Listener(heard.Add));

        for (var number = 0; number < 200; number++)
        {
            // Every value a line can have; the ATX connector is missing now and then.
            var packet = PlayedPowenetics.Packet(number, offset => (offset == 2 && number % 5 == 0 ? 900 : random.Next(1_001, 65_536), random.Next(0, 1 << 24)));
            Feed(driver, packet);
            var volts = new float[PoweneticsMeter.Lines.Length];
            var amperes = new float[PoweneticsMeter.Lines.Length];
            PoweneticsMeter.Read(packet.AsSpan(2), volts, amperes);
            var sums = new PoweneticsMeter.Sums();
            sums.Add(volts, amperes);
            var sample = sums.Sample(0);
            var channels = heard[^1];

            Close(PoweneticsChannelExtensions.GPUPowerIndexGroup.Sum(index => channels[index].Value), sample.Gpu);
            Close(PoweneticsChannelExtensions.EPSPowerIndexGroup.Sum(index => channels[index].Value), sample.Cpu);
            Close(PoweneticsChannelExtensions.SystemPowerIndexGroup.Sum(index => channels[index].Value), sample.System);

            // Line by line, by the names 1.x has for them.
            foreach (var (name, volt) in new[]
            {
                ("PCIe slot 12 V", "PCIe_Slot_12V_Voltage"), ("PCIe slot 3.3 V", "PCIe_Slot_33V_Voltage"), ("PCIe 1", "PCIe_12V_Voltage1"), ("PCIe 2", "PCIe_12V_Voltage2"),
                ("PCIe 3", "PCIe_12V_Voltage3"), ("EPS 1", "EPS_Voltage1"), ("EPS 2", "EPS_Voltage2"), ("EPS 3", "EPS_Voltage3"), ("ATX 12 V", "ATX_12V_Voltage"),
                ("ATX 5 V", "ATX_5V_Voltage"), ("ATX 3.3 V", "ATX_33V_Voltage"), ("ATX 5 V standby", "ATX_STB_Voltage"),
            })
            {
                var line = Array.FindIndex(PoweneticsMeter.Lines, known => known.Name == name);
                Assert.Equal(channels.FirstOrDefault(channel => channel.Name == volt).Value, volts[line]);
                Assert.Equal(channels.FirstOrDefault(channel => channel.Name == volt.Replace("Voltage", "Current")).Value, amperes[line]);
            }
        }

        Assert.Equal(200, heard.Count);

        static void Close(float expected, float actual) => Assert.InRange(actual, expected - (Math.Abs(expected) * 1e-5f), expected + (Math.Abs(expected) * 1e-5f));
    }

    [Fact]
    public async Task It_is_told_to_send_and_its_packets_become_readings_of_the_time_asked_for()
    {
        var device = new PlayedPowenetics();
        var samples = new List<PowerSample>();
        await using var measurement = await Meter(device).StartAsync(new PowerMeterOptions("COM5", 10), sample => { lock (samples) { samples.Add(sample); } }, _ => { });
        Assert.Equal([0xCA, 0xAC, 0xBD, 0x01, 0xCA, 0xAC, 0xBD, 0x90], device.Told);

        // Heaps of a hundred packets every tenth of a second, as a port hands over what the device sends each millisecond; torn at any place.
        var begin = Stopwatch.GetTimestamp();

        for (var heap = 0; heap < 10; heap++)
        {
            var at = heap * 100;
            var bytes = Enumerable.Range(at + 1, 100).SelectMany(number => PlayedPowenetics.Packet(number, offset => offset == 62 ? (12_000, 25_000) : (12_000, 1_000))).ToArray();
            await Task.Delay(100);
            device.Send(bytes[..3333], bytes[3333..]);
        }

        var end = Stopwatch.GetTimestamp();
        await PlayedPowenetics.Until(() => { lock (samples) { return samples.Count > 5 && samples[^1].Seconds > (end / (double)Stopwatch.Frequency) - 0.3; } });

        lock (samples)
        {
            // Twelve volts: 25 A into PCIe 1, one into everything else.
            Assert.All(samples.Skip(1), sample => Assert.Equal((348f, 36f), (sample.Gpu, sample.Cpu)));
            Assert.All(samples.Skip(1), sample => Assert.InRange(sample.System, 407.9f, 408.1f));
            Assert.Equal(samples.Select(sample => sample.Seconds).Order(), samples.Select(sample => sample.Seconds));
            Assert.InRange(samples[^1].Seconds, begin / (double)Stopwatch.Frequency, (end / (double)Stopwatch.Frequency) + 0.1);
        }

        Assert.Equal(0, measurement.Lost);
        var rail = Assert.Single(measurement.Rails, rail => rail.Name == "PCIe 1");
        Assert.Equal((12d, 25d, 300d), (Math.Round(rail.Volts!.Value, 3), Math.Round(rail.Amperes!.Value, 3), Math.Round(rail.Watts, 1)));
    }

    [Fact]
    public async Task A_device_that_is_pulled_out_ends_the_measurement_and_nothing_else()
    {
        var device = new PlayedPowenetics();
        var ended = new TaskCompletionSource<string>();
        var measurement = await Meter(device).StartAsync(new PowerMeterOptions("COM5", 10), _ => { }, ended.SetResult);

        device.Fail();

        Assert.Equal("The connection to the device was lost.", await ended.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await measurement.DisposeAsync();
        Assert.True(device.IsClosed);
    }

    [Fact]
    public async Task What_does_not_answer_or_cannot_be_opened_is_said()
    {
        var silent = new PlayedPowenetics { Answers = false };
        var meter = Meter(silent);
        Task<IPowerMeasurement> Start(string? port) => meter.StartAsync(new PowerMeterOptions(port, 10), _ => { }, _ => { });

        Assert.Equal("Nothing at COM5 answers like a Powenetics v2.", (await Assert.ThrowsAsync<PowerMeterException>(() => Start("COM5"))).Message);
        Assert.True(silent.IsClosed);
        Assert.Equal("COM6 could not be opened. Does another program use it?", (await Assert.ThrowsAsync<PowerMeterException>(() => Start("COM6"))).Message);
        Assert.Equal("Choose the serial port Powenetics v2 is at.", (await Assert.ThrowsAsync<PowerMeterException>(() => Start(null))).Message);
    }

    [Fact]
    public void The_ports_of_this_PC_can_be_asked_for() =>
        Assert.All(new PoweneticsMeter(WindowsSerialPorts.Open, WindowsSerialPorts.Names).GetPorts(), port => Assert.StartsWith("COM", port));

    // What its event of the port does with what was read.
    private static void Feed(PoweneticsUSBDriver driver, byte[] packet)
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(PoweneticsUSBDriver);
        packet.CopyTo((byte[])type.GetField("_receiveBuffer", Hidden)!.GetValue(driver)!, 0);
        type.GetField("_receiveBufferCount", Hidden)!.SetValue(driver, packet.Length);
        type.GetMethod("ProcessReceiveBuffer", Hidden)!.Invoke(driver, [Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency]);
    }

    private sealed class Listener(Action<PoweneticsChannel[]> heard) : IObserver<PoweneticsChannel[]>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(PoweneticsChannel[] value) => heard(value);
    }
}
