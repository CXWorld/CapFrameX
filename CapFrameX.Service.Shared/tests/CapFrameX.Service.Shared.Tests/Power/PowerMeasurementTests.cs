using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Power;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Capture;
using CapFrameX.Service.Shared.Tests.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Power;

/// <summary>The power measurement: who measures, what of it is told, and what a capture gets.</summary>
public sealed class PowerMeasurementTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
    private readonly RecordingEvents _events = new();
    private readonly PlayedServer _folder = new();
    private readonly SettingsStore _settings;
    private readonly PlayedMeter _meter;
    private readonly PowerMeasurement _power;

    public PowerMeasurementTests()
    {
        _settings = new SettingsStore(
            _folder, new AnalysisSettings(), new RecordIndexOptions { CaptureDirectory = _folder.LogDirectory },
            new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _events, NullLogger<SettingsStore>.Instance);
        _meter = new PlayedMeter(_time);
        _power = new PowerMeasurement([_meter], _settings, _events, _time, NullLogger<PowerMeasurement>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        await _power.DisposeAsync();
        _folder.Dispose();
    }

    private string State => _power.Status().State;

    [Fact]
    public async Task It_measures_from_its_start_to_its_stop_and_remembers_the_device()
    {
        Assert.Equal(PowerStates.Off, State);
        Assert.Null(_power.Now("pmdGpuPower"));
        Assert.Null(_power.Record());

        await _power.StartAsync("played", "com7");
        Assert.Equal(new PowerMeterOptions("COM7", 10), _meter.Options);
        _meter.Measure(TimeSpan.FromSeconds(1), _ => (300, 120));

        Assert.Equal((300d, 120d, 420d), (_power.Now("pmdGpuPower"), _power.Now("pmdCpuPower"), _power.Now("pmdSystemPower")));
        Assert.Null(_power.Now("gpuPower"));
        Assert.Equal(("played", "COM7"), (_settings.Current.Power!.Meter, _settings.Current.Power.Port));

        await _power.StopAsync();
        Assert.True(_meter.IsEnded);
        Assert.Null(_power.Now("pmdGpuPower"));
        Assert.Equal(
            [PowerStates.Starting, PowerStates.Measuring, PowerStates.Off],
            _events.Events.Where(told => told.Type == BridgeEventTypes.PowerChanged).Select(told => ((PowerStatusDto)told.Payload).State));
    }

    [Theory]
    [InlineData("other", "COM7", "This service does not know such a device.")]
    [InlineData("played", null, "Choose the serial port Played is at.")]
    [InlineData("played", @"\\.\PhysicalDrive0", @"There is no serial port \\.\PhysicalDrive0. Is Played connected?")]
    public async Task What_is_not_there_is_not_started(string meter, string? port, string why)
    {
        Assert.Equal(why, (await Assert.ThrowsAsync<PowerMeterException>(() => _power.StartAsync(meter, port))).Message);
        Assert.Null(_meter.Options);
        Assert.Equal(PowerStates.Off, State);
    }

    [Fact]
    public async Task A_device_that_does_not_start_or_goes_silent_is_a_failure_with_a_reason()
    {
        _meter.Error = new PowerMeterException("Nothing answers.");
        await Assert.ThrowsAsync<PowerMeterException>(() => _power.StartAsync("played", "COM7"));
        Assert.Equal((PowerStates.Failed, "Nothing answers."), (State, _power.Status().Problem));

        _meter.Error = null;
        await _power.StartAsync("played", "COM7");
        _meter.Measure(TimeSpan.FromSeconds(3), _ => (300, 120));
        Assert.Equal(PowerStates.Measuring, State);

        _time.Advance(PowerMeasurement.Silence + TimeSpan.FromSeconds(1));
        await Eventually.True(() => State == PowerStates.Failed);
        Assert.Equal("The device stopped sending. Is it still connected?", _power.Status().Problem);
        Assert.True(_meter.IsEnded);

        // One that says so itself; and what the one before still sends belongs to nobody.
        await _power.StartAsync("played", "COM7");
        _meter.End("Gone.");
        await Eventually.True(() => State == PowerStates.Failed);
        _meter.Measure(TimeSpan.FromSeconds(1), _ => (1, 1));
        Assert.Equal("Gone.", _power.Status().Problem);
        Assert.Empty(_power.Readings(30).Times);
    }

    [Fact]
    public async Task The_page_gets_few_points_and_the_statistics_of_all_readings()
    {
        await _power.StartAsync("played", "COM7");

        // One reading in ten thousand is a spike: no point shows it, the maximum does.
        var count = 0;
        _meter.Measure(TimeSpan.FromSeconds(100), _ => (++count == 5000 ? 900 : 300, 100));

        var readings = _power.Readings(60);
        Assert.InRange(readings.Times.Count, PowerMeasurement.MostPoints - 1, PowerMeasurement.MostPoints + 1);
        Assert.Equal(readings.Times.Count, readings.Gpu.Count);
        Assert.InRange(_time.GetUtcNow().ToUnixTimeMilliseconds() - readings.Times[^1], 0, 200);
        Assert.All(readings.Times.Zip(readings.Times.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, 99, 101));
        Assert.Equal(new PowerStatisticsDto(300, 300, 300.1, 900), readings.GpuStatistics);
        Assert.Equal(100, readings.CpuStatistics.Maximum);
        Assert.Equal(new PowerRailDto("EPS 1", 12.05, 10, 120.5), Assert.Single(readings.Rails));
        Assert.Equal((979d, 3), (readings.DeviceRate, readings.Lost));

        // No more than there is, and not more than is kept.
        Assert.Equal(300, _power.Readings(600).GpuStatistics.Now);
        _meter.Measure(PowerMeasurement.Kept, _ => (200, 100));
        Assert.Equal(200, _power.Readings(600).GpuStatistics.Maximum);
    }

    [Fact]
    public async Task A_capture_gets_the_readings_on_the_grid_of_its_frames()
    {
        await _power.StartAsync("played", "COM7");
        var origin = _meter.Seconds;
        _meter.Measure(TimeSpan.FromSeconds(2), at => ((float)(at - origin), 100));
        var recording = _power.Record()!;
        var start = _meter.Seconds + 0.5;
        _meter.Measure(TimeSpan.FromSeconds(5), at => ((float)(at - origin), 100));

        var power = PowerMeasurement.Finish(recording, start, 3)!;

        // Value i belongs to i times the step after the first frame. The played device says its own time as its power.
        Assert.Equal((10, 301, 301, 301), (power.SampleMs, power.Gpu.Length, power.Cpu.Length, power.System.Length));
        Assert.Null(power.Problem);

        for (var index = 0; index < power.Gpu.Length; index++)
        {
            Assert.Equal(start - origin + (index * 0.01), power.Gpu[index], 0.006);
        }

        // Nothing more is kept for a capture that is done.
        _meter.Measure(TimeSpan.FromSeconds(1), _ => (1, 1));
        Assert.Equal(power.Gpu, PowerMeasurement.Finish(recording, start, 3)!.Gpu);
    }

    [Fact]
    public async Task A_measurement_that_ends_during_a_capture_is_told()
    {
        await _power.StartAsync("played", "COM7");
        _meter.Measure(TimeSpan.FromSeconds(1), _ => (300, 100));
        var recording = _power.Record()!;
        var start = _meter.Seconds;
        _meter.Measure(TimeSpan.FromSeconds(1), _ => (300, 100));

        var power = PowerMeasurement.Finish(recording, start, 4)!;
        Assert.Equal("The power measurement covers 0.0 s to 1.0 s of the capture; the rest repeats the nearest reading.", power.Problem);
        Assert.Equal(300, power.Gpu[^1]);

        var none = PowerMeasurement.Finish(_power.Record()!, _meter.Seconds + 60, 4)!;
        Assert.Empty(none.Gpu);
        Assert.Equal("The power measurement device sent nothing during the capture.", none.Problem);
    }

    [Fact]
    public async Task What_the_user_has_set_counts()
    {
        Assert.Empty((await _settings.ApplyAsync(new AppSettingsPatch(Power: new PowerSettingsPatch(SampleMs: 40, LogWithCaptures: false)))).Errors);
        await _power.StartAsync("played", "COM7");

        // The nearest the device knows; and no capture takes it in.
        Assert.Equal(50, _meter.Options!.SampleMilliseconds);
        Assert.Null(_power.Record());

        Assert.NotEmpty((await _settings.ApplyAsync(new AppSettingsPatch(Power: new PowerSettingsPatch(SampleMs: 5000)))).Errors);
        Assert.NotEmpty((await _settings.ApplyAsync(new AppSettingsPatch(Power: new PowerSettingsPatch(Port: new string('x', 65))))).Errors);
        await _settings.ApplyAsync(new AppSettingsPatch(Power: new PowerSettingsPatch(SampleMs: 0)));
        Assert.Equal(new PowerSettingsDto("played", "COM7", null, false, false), _settings.Current.Power);
    }

    [Fact]
    public void Without_a_device_it_could_speak_to_it_says_so()
    {
        var none = new PowerMeasurement([], _settings, _events, _time, NullLogger<PowerMeasurement>.Instance);

        Assert.Equal("Power measurement devices are supported on Windows only.", none.Availability.Reason);
        Assert.Empty(none.Status().Meters);
    }
}
