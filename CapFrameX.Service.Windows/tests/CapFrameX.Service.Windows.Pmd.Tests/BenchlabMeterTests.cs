using System.Reactive.Subjects;
using System.Windows;
using CapFrameX.Contracts.PMD;
using CapFrameX.PMD.Benchlab;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using BenchlabSample = CapFrameX.PMD.Benchlab.SensorSample;

namespace CapFrameX.Service.Windows.Pmd.Tests;

/// <summary>What is made of 1.9's service for a BENCHLAB. That one has tests of its own there.</summary>
public sealed class BenchlabMeterTests
{
    private static readonly string Program = typeof(BenchlabMeterTests).Assembly.Location;

    private static Sensor Of(string shortName, SensorType type, double value) => new(0, shortName, shortName, type) { Value = value, IsValid = double.IsFinite(value) };

    [Fact]
    public async Task Its_readings_and_its_lines_are_handed_on()
    {
        var service = new Played();
        var samples = new List<PowerSample>();
        var meter = new BenchlabMeter(_ => service, Program);
        Assert.True(meter.Availability.IsAvailable);

        var measurement = await meter.StartAsync(new PowerMeterOptions(null, 50), samples.Add, _ => { });
        Assert.Equal(50, service.MonitoringInterval);

        service.Samples.OnNext(new BenchlabSample
        {
            TimeStamp = 12_345,
            Sensors = [Of("SYS_P", SensorType.Power, 500), Of("CPU_P", SensorType.Power, 125), Of("GPU_P", SensorType.Power, 300), Of("EPS1_V", SensorType.Voltage, 12.1),
                Of("EPS1_I", SensorType.Current, 10), Of("EPS1_P", SensorType.Power, 121), null!, Of("PCIE8_1_P", SensorType.Power, double.NaN), Of("TS1", SensorType.Temperature, 24)],
        });

        Assert.Equal([new PowerSample(12.345, 300, 125, 500)], samples);
        Assert.Equal(
            [new PowerRail("SYS", null, null, 500), new PowerRail("CPU", null, null, 125), new PowerRail("GPU", null, null, 300), new PowerRail("EPS1", 12.1, 10, 121)],
            measurement.Rails);

        await measurement.DisposeAsync();
        Assert.False(service.IsServiceRunning);
        service.Samples.OnNext(new BenchlabSample { Sensors = [] });
        Assert.Single(samples);
    }

    [Fact]
    public async Task Why_it_does_not_start_is_what_it_wrote_into_its_log()
    {
        var service = new Played { Error = new InvalidOperationException("The BENCHLAB service reported no connected device.") };
        var meter = new BenchlabMeter(log => { service.Log = log; return service; }, Program);

        var exception = await Assert.ThrowsAsync<PowerMeterException>(() => meter.StartAsync(new PowerMeterOptions(null, 100), _ => { }, _ => Assert.Fail("It never ran.")));

        Assert.Equal("The BENCHLAB service reported no connected device.", exception.Message);
        Assert.True(service.IsShutDown);
        Assert.False(new BenchlabMeter(_ => service, @"C:\NoSuchFolder-3f1c\BL_Service.exe").Availability.IsAvailable);
    }

    [Fact]
    public async Task An_end_that_nobody_asked_for_is_said()
    {
        var service = new Played();
        var ended = new List<string>();
        var measurement = await new BenchlabMeter(_ => service, Program).StartAsync(new PowerMeterOptions(null, 100), _ => { }, ended.Add);

        service.States.OnNext(EPmdServiceStatus.Error);
        await measurement.DisposeAsync();

        Assert.Equal(["The BENCHLAB stopped answering. Is it still connected?"], ended);
    }

    private sealed class Played : IBenchlabService
    {
        public Subject<BenchlabSample> Samples { get; } = new();

        public Subject<EPmdServiceStatus> States { get; } = new();

        public Exception? Error { get; init; }

        public ILogger? Log { get; set; }

        public bool IsShutDown { get; private set; }

        public int CpuPowerSensorIndex => 1;

        public int GpuPowerSensorIndex => 2;

        public int MainboardPowerSensorIndex => -1;

        public int SytemPowerSensorIndex => 0;

        public int MonitoringInterval { get; set; }

        public int MinMonitoringInterval { get; set; } = 25;

        public bool IsServiceRunning { get; private set; }

        public IObservable<BenchlabSample> PmdSensorStream => Samples;

        public IObservable<EPmdServiceStatus> PmdServiceStatusStream => States;

        public bool EnsureDemandStartMode() => true;

        public Task StartService()
        {
            States.OnNext(EPmdServiceStatus.Waiting);
            IsServiceRunning = Error is null;

            if (Error is not null)
            {
                Log?.LogError(Error, "Could not start BENCHLAB monitoring.");
                States.OnNext(EPmdServiceStatus.Error);
            }

            return Task.CompletedTask;
        }

        public void ShutDownService()
        {
            (IsServiceRunning, IsShutDown) = (false, true);
            States.OnNext(EPmdServiceStatus.Stopped);
        }

        public IEnumerable<Point> GetEPS12VPowerPmdDataPoints(IList<BenchlabSample> sensorData) => [];

        public IEnumerable<Point> GetPciExpressPowerPmdDataPoints(IList<BenchlabSample> sensorData) => [];
    }
}
