#nullable enable

using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Telemetry;

// As in Stand-ins.cs: what 1.9's sensor tools ask for, under the names they know it by.

namespace CapFrameX.Monitoring.Contracts
{
    /// <summary>A sensor of this PC.</summary>
    public interface ISensorEntry
    {
        string Identifier { get; }

        string Name { get; }

        object? Value { get; }

        string SensorType { get; }

        string HardwareType { get; }

        string HardwareName { get; }

        bool IsPresentationDefault { get; }
    }

    /// <summary>Which sensors are read.</summary>
    public interface ISensorConfig
    {
        int SensorLoggingRefreshPeriod { get; }

        int SensorEntryCount { get; }

        IDisposable AcquireAllSensors();

        Dictionary<string, bool> GetSensorConfigCopy();
    }
}

namespace CapFrameX.Contracts.Sensor
{
    /// <summary>The sensors of this PC.</summary>
    public interface ISensorService
    {
        Task<IEnumerable<Monitoring.Contracts.ISensorEntry>> GetSensorEntries();

        string? GetCpuVendor();

        string? GetGpuVendor();

        string? GetCpuName();

        string? GetGpuName();

        string? GetGpuDriverVersion();

        IEnumerable<string> GetDetectedGpus();
    }

    /// <summary>The sensor hub for one request of a tool.</summary>
    /// <param name="hub">The sensors.</param>
    /// <param name="system">Knows the driver.</param>
    internal sealed class SensorsOfService(SensorHub hub, Service.Application.SystemInfo.SystemInformation system) : ISensorService, Monitoring.Contracts.ISensorConfig
    {
        // Loads and powers are the difference of two reads.
        private static readonly TimeSpan FirstValues = TimeSpan.FromMilliseconds(1200);

        private SensorsResponse? _catalog;
        private bool _live;

        public int SensorLoggingRefreshPeriod => Catalog().PollingIntervalMs;

        public int SensorEntryCount => Catalog().Devices.Sum(device => device.Sensors.Count);

        public IDisposable AcquireAllSensors()
        {
            _live = true;

            return new End(() => _live = false);
        }

        public Dictionary<string, bool> GetSensorConfigCopy() =>
            Catalog().Devices.SelectMany(device => device.Sensors).ToDictionary(sensor => sensor.Id, sensor => sensor.Logged);

        public async Task<IEnumerable<Monitoring.Contracts.ISensorEntry>> GetSensorEntries()
        {
            _catalog = await hub.GetCatalogAsync();

            if (!_live)
            {
                return Entries(_ => null);
            }

            var lease = await hub.Acquire(new SensorLeaseRequest(null, (int)SensorHub.LeaseLifetime.TotalSeconds));

            try
            {
                await hub.ReadNowAsync();
                await Task.Delay(FirstValues);
                await hub.ReadNowAsync();

                return Entries(id => hub.Statistics(id, SensorHub.ValueSpan).Now);
            }
            finally
            {
                if (lease.Lease is { } held)
                {
                    hub.Release(held.Id);
                }
            }
        }

        public string? GetCpuName() => Names("cpu").FirstOrDefault();

        public string? GetGpuName() => Names("gpu").FirstOrDefault();

        public string? GetCpuVendor() => Vendor(GetCpuName());

        public string? GetGpuVendor() => Vendor(GetGpuName());

        public string? GetGpuDriverVersion() => system.Now().GraphicsDriver;

        public IEnumerable<string> GetDetectedGpus() => Names("gpu");

        private static string? Vendor(string? name) => new[] { "NVIDIA", "AMD", "Intel" }.FirstOrDefault(vendor => name?.Contains(vendor, StringComparison.OrdinalIgnoreCase) == true);

        private SensorsResponse Catalog() => _catalog ??= hub.GetCatalogAsync().GetAwaiter().GetResult();

        private IEnumerable<string> Names(string kind) => Catalog().Devices.Where(device => device.Kind == kind).Select(device => device.Name);

        private Monitoring.Contracts.ISensorEntry[] Entries(Func<string, double?> value) => [.. Catalog().Devices.SelectMany(device => device.Sensors
            .Select(sensor => new Entry(sensor.Id, sensor.Name, value(sensor.Id), sensor.Type, device.Kind, device.Name, sensor.LoggedByDefault)))];

        private sealed record Entry(string Identifier, string Name, object? Value, string SensorType, string HardwareType, string HardwareName, bool IsPresentationDefault)
            : Monitoring.Contracts.ISensorEntry;

        private sealed class End(Action end) : IDisposable
        {
            public void Dispose() => end();
        }
    }
}
