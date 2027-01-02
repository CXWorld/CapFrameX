using System.Collections.Concurrent;
using System.Diagnostics;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Pmd;
using CapFrameX.Service.Pmd.Benchlab;

namespace CapFrameX.Service.Shared.Tests.Power;

/// <summary>A BENCHLAB asked at its serial port: what its bytes mean with every firmware, and what becomes of a measurement when it does not do as it should.</summary>
public sealed class BenchlabSerialMeterTests
{
    private static readonly string[] Lines =
    [
        "EPS1", "EPS2", "ATX3V", "ATX5V", "ATX5VSB", "ATX12V", "PCIE1", "PCIE2", "PCIE3", "HPWR1", "HPWR2",
        "HPWR1 W1", "HPWR1 W2", "HPWR1 W3", "HPWR1 W4", "HPWR1 W5", "HPWR1 W6", "HPWR2 W1", "HPWR2 W2", "HPWR2 W3", "HPWR2 W4", "HPWR2 W5", "HPWR2 W6",
    ];

    public static TheoryData<int, int> Firmwares
    {
        get
        {
            var all = new TheoryData<int, int>();

            foreach (var contract in BenchlabContract.All)
            {
                all.Add(contract.Product, contract.Firmware);
            }

            return all;
        }
    }

    private readonly ConcurrentQueue<PowerSample> _samples = new();
    private readonly TaskCompletionSource<string> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task<IPowerMeasurement> Start(BenchlabSerialMeter meter, int sampleMs = 25) =>
        meter.StartAsync(new PowerMeterOptions(null, sampleMs), _samples.Enqueue, why => _ended.TrySetResult(why));

    private static BenchlabSerialMeter Meter(params PlayedBenchlab[] devices) =>
        new(() => [.. devices.Select((_, at) => $"ttyACM{at}")], port => devices[port[^1] - '0']);

    private static PlayedBenchlab Device(int product = 0x10, int firmware = 7) => new(BenchlabContract.Of(product, firmware));

    private async Task<string> Refused(BenchlabSerialMeter meter) => (await Assert.ThrowsAsync<PowerMeterException>(() => Start(meter))).Message;

    [Fact]
    public void The_forms_are_those_its_maker_has_written_down_and_no_others()
    {
        Assert.Equal(12, BenchlabContract.All.Count);

        for (var product = 0; product <= 255; product++)
        {
            for (var firmware = 0; firmware <= 255; firmware++)
            {
                var written = BenchlabContract.All.SingleOrDefault(contract => contract.Product == product && contract.Firmware == firmware);
                var layout = BenchlabLayout.For((byte)product, (byte)firmware);
                Assert.Equal((written?.Sensors, written?.Powers, written?.Lines), (layout?.Length, layout?.Powers, layout?.Lines.Count));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public async Task Every_firmware_is_read_by_its_own_form(int product, int firmware)
    {
        var device = Device(product, firmware);

        await using (var measurement = await Start(Meter(device)))
        {
            await Until(() => _samples.Count > 2);

            // Line n has 12 n watts. The wires of the BENCHLAB 2 are parts of two lines and in no sum.
            var sample = _samples.First();
            Assert.Equal((12f * (7 + 8 + 9 + 10 + 11), 12f * (1 + 2), 12f * 66), (sample.Gpu, sample.Cpu, sample.System));

            var rails = measurement.Rails;
            Assert.Equal(["SYS", "CPU", "GPU", "MB", .. Lines[..(product == 0x10 ? 11 : 23)]], rails.Select(rail => rail.Name));
            Assert.Equal(new PowerRail("SYS", null, null, 792), rails[0]);
            Assert.Equal(new PowerRail("MB", null, null, 216), rails[3]);
            Assert.All(rails.Skip(4).Select((rail, at) => (rail, line: at + 1)), known =>
                Assert.Equal((12 + (known.line / 1000d), known.line, 12d * known.line), (known.rail.Volts, known.rail.Amperes, known.rail.Watts)));
        }

        Assert.True(device.IsClosed);
        Assert.False(_ended.Task.IsCompleted);

        // Nothing else is ever said to the device.
        Assert.Equal([0x00, 0x0E, 0x01], device.Asked.Distinct());
    }

    [Fact]
    public async Task A_current_that_flows_back_is_less_than_nothing()
    {
        var device = Device();
        device.Set(0, 12_050, -1_500, -18_075);
        await using var measurement = await Start(Meter(device));
        await Until(() => !_samples.IsEmpty);

        Assert.Equal(new PowerRail("EPS1", 12.05, -1.5, -18.075), measurement.Rails[4]);
        Assert.Equal(-18.075f + 24, _samples.First().Cpu, 3);
    }

    [Fact]
    public async Task It_is_asked_at_the_time_chosen_and_says_when_on_the_clock_of_the_frames()
    {
        var begin = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        await using var measurement = await Start(Meter(Device()), 50);
        await Until(() => _samples.Count >= 11);
        var end = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var times = _samples.Select(sample => sample.Seconds).ToArray();

        Assert.All(times, time => Assert.InRange(time, begin, end));
        Assert.Equal(times.Order(), times);

        // A PC that is busy is late now and then, and never early.
        Assert.InRange(times[10] - times[0], 0.49, 2);
    }

    [Theory]
    [InlineData(0x10, 8, "The BENCHLAB has firmware 8, which this version of CapFrameX cannot read. A newer CapFrameX may.")]
    [InlineData(0x11, 2, "The BENCHLAB has firmware 2, which this version of CapFrameX cannot read. A newer CapFrameX may.")]
    [InlineData(0x12, 1, "This BENCHLAB is a model this version of CapFrameX cannot read (0x12, firmware 1). A newer CapFrameX may.")]
    public async Task What_nobody_has_described_is_refused_before_it_is_read(int product, int firmware, string why)
    {
        var device = new PlayedBenchlab(BenchlabContract.Of(0x10, 7)) { Claims = (product, firmware) };

        Assert.Equal(why, await Refused(Meter(device)));
        Assert.DoesNotContain((byte)0x01, device.Asked);
        Assert.True(device.IsClosed);
    }

    [Theory]
    [InlineData(216)]
    [InlineData(233)]
    [InlineData(464)]
    public async Task An_answer_of_another_length_than_its_firmware_has_is_refused(int length)
    {
        var device = new PlayedBenchlab(BenchlabContract.Of(0x10, 7))
        {
            Instead = (question, answer) => question == 0x01 ? [.. answer.Concat(answer).Take(length)] : answer,
        };

        Assert.Equal("The BENCHLAB does not answer as its firmware 7 should, so its readings cannot be trusted.", await Refused(Meter(device)));
        Assert.True(device.IsClosed);
    }

    [Fact]
    public async Task Something_else_with_the_same_chip_is_passed_over()
    {
        // ST gives its number on USB to everybody.
        var other = new PlayedBenchlab(BenchlabContract.Of(0x10, 7)) { Instead = (_, _) => "ok\r\n"u8.ToArray() };
        Assert.Equal("No BENCHLAB was found. What is at ttyACM0 has the same chip, but does not answer like one.", await Refused(Meter(other)));
        Assert.True(other.IsClosed);

        var another = new PlayedBenchlab(BenchlabContract.Of(0x10, 7)) { IsSilent = true };
        await using var measurement = await Start(Meter(another, Device()));
        await Until(() => !_samples.IsEmpty);
        Assert.All(another.Asked, question => Assert.Equal(0x00, question));
    }

    [Fact]
    public async Task What_is_not_there_or_does_not_open_is_said()
    {
        Assert.Equal("No BENCHLAB was found. Is it connected?", await Refused(Meter()));
        Assert.Equal(
            "ttyACM0 could not be opened. Does another program use it?",
            await Refused(new BenchlabSerialMeter(() => ["ttyACM0"], _ => throw new IOException("Device or resource busy"))));
        Assert.Equal("You may not.", await Refused(new BenchlabSerialMeter(() => ["ttyACM0"], _ => throw new PowerMeterException("You may not."))));

        var gone = Device();
        gone.Fail();
        Assert.Equal("The connection to ttyACM0 was lost.", await Refused(Meter(gone)));
        Assert.True(gone.IsClosed);
    }

    [Fact]
    public async Task What_it_says_unasked_is_no_answer()
    {
        // The newer firmwares say their name when somebody opens the port; here a while after that, and again in the middle.
        var device = Device();
        var name = device.Answer(0x00);
        device.Push(name);
        var late = Task.Delay(70).ContinueWith(_ => device.Push(name), TaskScheduler.Default);
        await using var measurement = await Start(Meter(device));
        await late;
        await Until(() => _samples.Count > 2);
        device.Push(name);
        device.Push(device.Answer(0x01)[..100]);
        var before = _samples.Count;
        await Until(() => _samples.Count > before + 3);

        Assert.All(_samples, sample => Assert.Equal((540f, 36f, 792f), (sample.Gpu, sample.Cpu, sample.System)));
        Assert.False(_ended.Task.IsCompleted);
    }

    [Fact]
    public async Task One_that_stops_answering_ends_the_measurement()
    {
        var device = Device();
        await using var measurement = await Start(Meter(device));
        await Until(() => !_samples.IsEmpty);

        device.IsSilent = true;

        Assert.Equal("The BENCHLAB stopped answering. Is it still connected?", await _ended.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Two_answers_that_are_torn_end_nothing()
    {
        var broken = 0;
        var device = new PlayedBenchlab(BenchlabContract.Of(0x11, 8)) { Instead = (_, answer) => Interlocked.Decrement(ref broken) >= 0 ? answer[..65] : answer };
        await using var measurement = await Start(Meter(device));
        await Until(() => !_samples.IsEmpty);

        Volatile.Write(ref broken, BenchlabSerialMeter.MostMisses - 1);
        await Until(() => Volatile.Read(ref broken) < 0);
        var before = _samples.Count;
        await Until(() => _samples.Count > before + 3);

        Assert.All(_samples, sample => Assert.Equal(792f, sample.System));
        Assert.False(_ended.Task.IsCompleted);
    }

    [Fact]
    public async Task One_that_is_pulled_out_ends_the_measurement_and_nothing_else()
    {
        var device = Device();
        var measurement = await Start(Meter(device));

        device.Fail();

        Assert.Equal("The connection to the device was lost.", await _ended.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await measurement.DisposeAsync();
        Assert.True(device.IsClosed);
    }

    [Fact]
    public async Task A_measurement_ends_at_once_and_without_a_word()
    {
        var device = Device();
        var measurement = await Start(Meter(device), 1000);
        await Until(() => !_samples.IsEmpty);
        device.IsSilent = true;

        var since = Stopwatch.GetTimestamp();
        await measurement.DisposeAsync();

        Assert.True(Stopwatch.GetElapsedTime(since) < TimeSpan.FromMilliseconds(400), "It waited for an answer.");
        Assert.True(device.IsClosed);
        Assert.False(_ended.Task.IsCompleted);
    }

    private static async Task Until(Func<bool> isSo)
    {
        for (var since = Stopwatch.GetTimestamp(); !isSo(); await Task.Delay(5))
        {
            Assert.True(Stopwatch.GetElapsedTime(since) < TimeSpan.FromSeconds(10), "It did not happen.");
        }
    }
}
