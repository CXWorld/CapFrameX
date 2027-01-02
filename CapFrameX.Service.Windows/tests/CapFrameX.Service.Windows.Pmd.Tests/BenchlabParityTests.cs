using System.Buffers.Binary;
using System.Globalization;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Windows;
using CapFrameX.Contracts.PMD;
using CapFrameX.PMD.Benchlab;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Pmd.Benchlab;
using CapFrameX.Service.Shared.Tests.Power;
using BenchlabSample = CapFrameX.PMD.Benchlab.SensorSample;

namespace CapFrameX.Service.Windows.Pmd.Tests;

/// <summary>
/// The same readings of a BENCHLAB by both ways: through its maker's service, as Windows has it, and from its bytes, as Linux does. Both have to show the same.
/// </summary>
/// <remarks>
/// The maker's service needs a device, so what it sends is made up here, with the names and sums the maker has published in benchlab-pytools (<c>CS_SHORT_NAME_MAP</c>
/// of <c>core/datasource.py</c>) and benchlab-pycore. The source of the service itself is not public, and nothing here is taken from it. From there on everything is real: 1.9's
/// protocol reads it, and the meter of Windows makes lines and powers of it.
/// </remarks>
public sealed class BenchlabParityTests
{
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

    [Theory]
    [MemberData(nameof(Firmwares))]
    public async Task Both_ways_show_the_same_lines_and_powers(int product, int firmware)
    {
        var contract = BenchlabContract.Of(product, firmware);
        var device = new PlayedBenchlab(contract);
        var random = new Random(product * 100 + firmware);

        for (var line = 0; line < contract.Lines; line++)
        {
            // Everything a line can say, a current that flows back included.
            device.Set(line, random.Next(0, 32_768), random.Next(-5_000, 60_000), random.Next(-60_000, 700_000));
        }

        var bytes = device.Answer(0x01);
        var service = new PlayedService();
        var samples = new List<PowerSample>();
        await using var measurement = await new BenchlabMeter(_ => service, typeof(BenchlabParityTests).Assembly.Location)
            .StartAsync(new PowerMeterOptions(null, 100), samples.Add, _ => { });
        service.Hear(Sent(bytes, contract));

        var reading = BenchlabLayout.For((byte)product, (byte)firmware)!.Read(bytes);
        var sample = Assert.Single(samples);

        Close(sample.Gpu, reading.Gpu);
        Close(sample.Cpu, reading.Cpu);
        Close(sample.System, reading.System);
        Assert.Equal(measurement.Rails.Select(rail => rail.Name), reading.Rails.Select(rail => rail.Name));

        foreach (var (windows, serial) in measurement.Rails.Zip(reading.Rails))
        {
            Assert.Equal((windows.Volts is null, windows.Amperes is null), (serial.Volts is null, serial.Amperes is null));
            Close(windows.Volts ?? 0, serial.Volts ?? 0);
            Close(windows.Amperes ?? 0, serial.Amperes ?? 0);
            Close(windows.Watts, serial.Watts);
        }

        // The maker's service reckons in single precision.
        static void Close(double windows, double serial) => Assert.InRange(serial, windows - 0.0005, windows + 0.0005);
    }

    /// <summary>The maker's service, about the same bytes.</summary>
    private static string Sent(byte[] bytes, BenchlabContract contract)
    {
        var names = new List<string> { "EPS1", "EPS2", "ATX3V", "ATX5V", "ATX5VSB", "ATX12V", "PCIE1", "PCIE2", "PCIE3", "HPWR1", "HPWR2" };
        names.AddRange(contract.Lines > names.Count ? from cable in new[] { "HPWR1", "HPWR2" } from wire in Enumerable.Range(1, 6) select $"{cable}_W{wire}" : []);

        int Of(int line, int field) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(contract.Powers + (line * contract.LineLength) + field));
        float Sum(int from, int to) => Enumerable.Range(from, to - from).Sum(line => Of(line, contract.Power)) / 1000f;

        var sensors = new List<object>();
        void Add(string shortName, SensorType type, double? value) =>
            sensors.Add(new { Id = sensors.Count, ShortName = shortName, Name = shortName.ToLower(CultureInfo.InvariantCulture), Type = (int)type, Value = value, IsValid = value is not null });

        Add("V1", SensorType.Voltage, 1.2);
        Add("V2", SensorType.Voltage, null);
        Add("TS1", SensorType.Temperature, 24.5);
        Add("SYS_P", SensorType.Power, Sum(0, 11));
        Add("CPU_P", SensorType.Power, Sum(0, 2));
        Add("GPU_P", SensorType.Power, Sum(6, 11));
        Add("MB_P", SensorType.Power, Sum(2, 6));

        for (var line = 0; line < names.Count; line++)
        {
            Add($"{names[line]}_V", SensorType.Voltage, (short)Of(line, contract.Voltage) / 1000f);
            Add($"{names[line]}_I", SensorType.Current, Of(line, contract.Current) / 1000f);
            Add($"{names[line]}_P", SensorType.Power, Of(line, contract.Power) / 1000f);
        }

        Add("FAN1_T", SensorType.Revolutions, 1200);

        return JsonSerializer.Serialize(new { Status = "CONNECTED", SensorsUpdated = true, Sensors = sensors }, JsonSerializerOptions.Web);
    }

    /// <summary>1.9's side of the pipe to that service, which reads what comes with 1.9's protocol.</summary>
    private sealed class PlayedService : IBenchlabService
    {
        private readonly Subject<BenchlabSample> _samples = new();

        public void Hear(string json)
        {
            var sensors = BenchlabProtocol.DeserializeSensors(json);
            Assert.True(BenchlabProtocol.TryGetPowerSensorIndices(sensors, out var cpu, out var gpu, out var mainboard, out var system));
            (CpuPowerSensorIndex, GpuPowerSensorIndex, MainboardPowerSensorIndex, SytemPowerSensorIndex) = (cpu, gpu, mainboard, system);
            _samples.OnNext(new BenchlabSample { TimeStamp = 1_000, Sensors = sensors });
        }

        public int SytemPowerSensorIndex { get; private set; }

        public int CpuPowerSensorIndex { get; private set; }

        public int GpuPowerSensorIndex { get; private set; }

        public int MainboardPowerSensorIndex { get; private set; }

        public int MonitoringInterval { get; set; }

        public int MinMonitoringInterval { get; set; } = 25;

        public bool IsServiceRunning { get; private set; }

        public IObservable<BenchlabSample> PmdSensorStream => _samples;

        public IObservable<EPmdServiceStatus> PmdServiceStatusStream { get; } = new Subject<EPmdServiceStatus>();

        public bool EnsureDemandStartMode() => true;

        public Task StartService()
        {
            IsServiceRunning = true;

            return Task.CompletedTask;
        }

        public void ShutDownService() => IsServiceRunning = false;

        public IEnumerable<Point> GetEPS12VPowerPmdDataPoints(IList<BenchlabSample> sensorData) => [];

        public IEnumerable<Point> GetPciExpressPowerPmdDataPoints(IList<BenchlabSample> sensorData) => [];
    }
}
