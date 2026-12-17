namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>Why an Intel GPU's frequency is held down: the i915 driver's throttle reasons.</summary>
public sealed class IntelGpuLimitTests
{
    private const string Card = "/gpu-intel/0000-00-02.0";
    private const string Directory = Machines.IntelIntegrated + "/drm/card0/gt/gt0";

    [Fact]
    public async Task The_limits_are_listed_where_the_driver_has_its_reasons()
    {
        await using var source = Laptop().CreateSource();

        var limits = (await source.GetSensorsAsync()).Where(sensor => sensor is { HardwareId: Card, Type: "factor" }).Select(Catalogue.Line);

        Assert.Equal(
            [
                $"{Card}/factor/0 | GPU Power Limit | factor |  | - | -",
                $"{Card}/factor/1 | GPU Thermal Limit | factor |  | - | -",
            ],
            limits);
    }

    [Theory]
    [InlineData("pl1", 1, 0)]
    [InlineData("pl2", 1, 0)]
    [InlineData("pl4", 1, 0)]
    [InlineData("thermal", 0, 1)]
    [InlineData("prochot", 0, 1)]
    [InlineData("ratl", 0, 1)]
    [InlineData("vr_thermalert", 0, 1)]
    [InlineData("vr_tdc", 0, 0)]
    public async Task A_limit_reads_one_while_one_of_its_reasons_applies(string reason, double power, double thermal)
    {
        var machine = Laptop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        var idle = await source.ReadByIdAsync([$"{Card}/factor/0", $"{Card}/factor/1"]);

        Assert.Equal(0, idle[$"{Card}/factor/0"]);
        Assert.Equal(0, idle[$"{Card}/factor/1"]);

        machine.Attribute($"{Directory}/throttle_reason_{reason}", "1");

        var held = await source.ReadByIdAsync([$"{Card}/factor/0", $"{Card}/factor/1"]);

        Assert.Equal(power, held[$"{Card}/factor/0"]);
        Assert.Equal(thermal, held[$"{Card}/factor/1"]);
    }

    private static LinuxMachine Laptop()
    {
        var machine = Machines.IntelHybridLaptop();

        foreach (var reason in new[] { "status", "pl1", "pl2", "pl4", "thermal", "prochot", "ratl", "vr_thermalert", "vr_tdc" })
        {
            machine.Attribute($"{Directory}/throttle_reason_{reason}", "0");
        }

        return machine;
    }
}
