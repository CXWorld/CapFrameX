using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Application.Tests.Report;

/// <summary>Which sensor a report column reads: 1.x's rules over the sensor statistics.</summary>
public sealed class ReportSensorsTests
{
    [Fact]
    public void Every_sensor_column_reads_the_sensor_the_desktop_report_reads()
    {
        var statistics = Statistics(
            Device("/intelcpu/0", "cpu",
                Sensor("CPU Total", "load", 41),
                Sensor("CPU Max", "load", 88),
                Sensor("CPU Max", "clock", 5410),
                Sensor("CPU Package", "power", 118.4),
                Sensor("CPU Package", "temperature", 71)),
            Device("/gpu-nvidia/0", "gpu",
                Sensor("GPU Core", "temperature", 66),
                Sensor("GPU Core", "load", 97),
                Sensor("GPU Core", "clock", 2805),
                Sensor("GPU Power", "power", 412.3),
                Sensor("GPU TBP Sim", "power", 430.1)));

        var values = ReportSensors.Read(statistics);

        Assert.Equal(88, values[ReportColumns.CpuMaxThreadLoad]);
        Assert.Equal(5410, values[ReportColumns.CpuClock]);
        Assert.Equal(118.4, values[ReportColumns.CpuPower]);
        Assert.Equal(71, values[ReportColumns.CpuTemperature]);
        Assert.Equal(97, values[ReportColumns.GpuLoad]);
        Assert.Equal(2805, values[ReportColumns.GpuClock]);
        Assert.Equal(412.3, values[ReportColumns.GpuPower]);
        Assert.Equal(430.1, values[ReportColumns.GpuTbpSim]);
        Assert.Equal(66, values[ReportColumns.GpuTemperature]);
    }

    [Fact]
    public void The_cpu_clock_is_the_sensor_named_cpu_max_and_no_other()
    {
        // 1.x compares the clock's name for equality, the thread load's for containment.
        var values = ReportSensors.Read(Statistics(Device("/amdcpu/0", "cpu",
            Sensor("CPU Max Thread", "load", 77),
            Sensor("CPU Max Effective", "clock", 4100),
            Sensor("CPU Max", "clock", 5150))));

        Assert.Equal(77, values[ReportColumns.CpuMaxThreadLoad]);
        Assert.Equal(5150, values[ReportColumns.CpuClock]);
    }

    [Fact]
    public void The_board_power_is_read_before_intels_core_power()
    {
        var withTotal = ReportSensors.Read(Statistics(Device("/gpu-intel-integrated/0", "gpu",
            Sensor("GPU TDP", "power", 31.2),
            Sensor("GPU Total", "power", 48.9))));
        var coreOnly = ReportSensors.Read(Statistics(Device("/gpu-intel-integrated/0", "gpu",
            Sensor("GPU TDP", "power", 31.2))));

        Assert.Equal(48.9, withTotal[ReportColumns.GpuPower]);
        Assert.Equal(31.2, coreOnly[ReportColumns.GpuPower]);
    }

    [Fact]
    public void A_capture_without_sensor_data_fills_no_sensor_column()
    {
        Assert.Empty(ReportSensors.Read(null));
        Assert.Empty(ReportSensors.Read(Statistics()));
    }

    [Fact]
    public void A_matching_sensor_without_readings_gives_nothing_rather_than_the_next_one()
    {
        var values = ReportSensors.Read(Statistics(Device("/gpu-amd/0", "gpu",
            Sensor("GPU Core", "load", null),
            Sensor("GPU Core Secondary", "load", 50))));

        Assert.False(values.ContainsKey(ReportColumns.GpuLoad));
    }

    private static RecordSensorsResponse Statistics(params RecordSensorDeviceDto[] devices) =>
        new(Guid.NewGuid(), 1, devices);

    private static RecordSensorDeviceDto Device(string id, string kind, params RecordSensorStatisticsDto[] sensors) =>
        new(id, id, kind, sensors);

    private static RecordSensorStatisticsDto Sensor(string name, string type, double? average) =>
        new($"/x/{name}/{type}", name, type, string.Empty, average, average, average, average is null ? 0 : 10);
}
