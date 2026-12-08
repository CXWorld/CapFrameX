using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

public sealed class SensorCatalogTests
{
    private static SensorDescriptor Sensor(string id, string hardwareId, string kind, bool loggedByDefault = false) =>
        new(id, id, hardwareId + " name", "W")
        {
            HardwareId = hardwareId,
            HardwareKind = kind,
            Type = "power",
            LoggedByDefault = loggedByDefault,
        };

    private static readonly SensorSettingsDto Defaults = new(250, new Dictionary<string, bool>());

    [Fact]
    public void Hardware_is_listed_by_kind_and_within_a_kind_in_the_order_the_source_found_it()
    {
        var catalog = SensorCatalog.Describe(
            [
                Sensor("drive", "/nvme/0", SensorHardwareKinds.Storage),
                Sensor("gpu1", "/gpu/1", SensorHardwareKinds.Gpu),
                Sensor("cpu", "/cpu/0", SensorHardwareKinds.Cpu),
                Sensor("gpu0", "/gpu/0", SensorHardwareKinds.Gpu),
                Sensor("gpu1-fan", "/gpu/1", SensorHardwareKinds.Gpu),
                Sensor("odd", "/odd/0", "toaster"),
            ],
            Defaults,
            PlatformAvailability.Available,
            PlatformAvailability.Available,
            "source");

        Assert.Equal(new[] { "/cpu/0", "/gpu/1", "/gpu/0", "/nvme/0", "/odd/0" }, catalog.Devices.Select(device => device.Id));
        Assert.Equal(new[] { "gpu1", "gpu1-fan" }, catalog.Devices[1].Sensors.Select(sensor => sensor.Id));
        Assert.Equal(SensorHardwareKinds.Other, catalog.Devices[^1].Kind);
        Assert.Equal("/gpu/1 name", catalog.Devices[1].Name);
        Assert.Equal("source", catalog.Source);
    }

    [Fact]
    public void A_sensor_is_logged_as_the_source_says_unless_the_user_changed_it()
    {
        var on = Sensor("on", "/cpu/0", SensorHardwareKinds.Cpu, loggedByDefault: true);
        var off = Sensor("off", "/cpu/0", SensorHardwareKinds.Cpu);
        var changed = new Dictionary<string, bool> { ["on"] = false, ["off"] = true };

        Assert.True(SensorCatalog.IsLogged(on, Defaults.Logged));
        Assert.False(SensorCatalog.IsLogged(off, Defaults.Logged));
        Assert.False(SensorCatalog.IsLogged(on, changed));
        Assert.True(SensorCatalog.IsLogged(off, changed));
    }

    [Fact]
    public void Access_carries_the_reason_only_where_something_is_unavailable()
    {
        var catalog = SensorCatalog.Describe(
            [],
            Defaults,
            PlatformAvailability.Available,
            PlatformAvailability.Unavailable("PawnIO is not installed."),
            null);

        Assert.Equal(new SensorAccessDto("available"), catalog.Telemetry);
        Assert.Equal(new SensorAccessDto("unavailable", "PawnIO is not installed."), catalog.LowLevel);
    }

    [Fact]
    public void A_per_thread_reading_says_where_it_sits()
    {
        var thread = new SensorDescriptor("t", "Core #3 E", "CPU", "%")
        {
            Topology = new CpuTopology("E", 3),
        };

        var described = SensorCatalog.Describe(thread, Defaults.Logged);

        Assert.Equal(("E", 3, (int?)null), (described.CoreType, described.Core, described.Thread));
    }
}
