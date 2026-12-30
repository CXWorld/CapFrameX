using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Platform;

/// <summary>
/// A mainboard sensor whose meaning is estimated has a note behind its name. New board tables can confirm the name, and
/// what somebody chose before has to find the sensor afterwards, as in 1.9.4.
/// </summary>
public sealed class SensorIdentityTests
{
    private static SensorDescriptor Vrm(string name) => new("/lpc/nct6798d/0/temperature/1", name, "Nuvoton NCT6798D", "°C")
    {
        HardwareId = "/lpc/nct6798d/0",
        HardwareKind = SensorHardwareKinds.Motherboard,
        Type = "temperature",
    };

    [Fact]
    public void The_note_of_an_estimate_is_no_part_of_the_identity()
    {
        Assert.Equal("Nuvoton NCT6798D/temperature/Mainboard VRM", SensorIdentity.Names(Vrm("Mainboard VRM (est.)")));
        Assert.Equal(SensorIdentity.Names(Vrm("Mainboard VRM (est.)")), SensorIdentity.Names(Vrm("Mainboard VRM")));
        Assert.Equal("Core/temperature/CPU Package (Tctl/Tdie)", SensorIdentity.Names("Core", "Temperature", "CPU Package (Tctl/Tdie)"));
    }

    [Theory]
    [InlineData("Mainboard VRM (est.)", "Mainboard VRM")]
    [InlineData("Mainboard VRM", "Mainboard VRM (est.)")]
    public void A_design_finds_the_sensor_whether_or_not_it_is_still_an_estimate(string saved, string now)
    {
        var key = OverlaySources.List([Vrm(saved)], FrameMetrics.None).Single(source => source.Device is not null).Key;

        var source = Assert.Single(OverlayBinding.Create([key], [Vrm(now)], FrameMetrics.None, targetGpu: null).Sources);
        Assert.Equal("/lpc/nct6798d/0/temperature/1", source.Value.Value);
    }

    [Fact]
    public void A_capture_says_which_chip_an_estimated_sensor_is_of()
    {
        var entry = new SessionSensorEntry("Mainboard VRM (est.)", "Temperature") { StableIdentifier = CaptureSensorData.StableIdentifier(Vrm("Mainboard VRM (est.)")) };

        Assert.Equal("Nuvoton NCT6798D/temperature/Mainboard VRM", entry.StableIdentifier);
        Assert.Equal("Nuvoton NCT6798D", CaptureSensorStatistics.HardwareNameOf(entry));
    }

    [Theory]
    [InlineData("Mainboard VRM (est.)", "VRM")]
    [InlineData("Mainboard Chipset", "Chipset")]
    [InlineData("Mainboard CPU Fan (est.)", "CPU Fan")]
    [InlineData("Mainboard +12V", "+12V")]
    [InlineData("Mainboard CPU (est.)", "MB CPU")]
    [InlineData("Mainboard System", "MB System")]
    [InlineData("CPU Package", "CPU Package")]
    public void A_tile_gets_the_short_name_of_1x(string sensor, string label) => Assert.Equal(label, OverlaySources.LabelOf(sensor));
}
