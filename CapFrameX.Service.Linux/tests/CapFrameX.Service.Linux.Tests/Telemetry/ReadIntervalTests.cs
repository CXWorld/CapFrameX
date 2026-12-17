namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// The slow kinds of hardware are read at most once per interval, whatever interval the sensors
/// are asked at: drives, memory modules, the chips behind firmware and on slow buses.
/// </summary>
public sealed class ReadIntervalTests
{
    private const string DriveTemperature = "/nvme/0000-02-00.0/temperature/1";
    private const string DiskTemperature = "/storage/drivetemp-0000-07-00.0/temperature/1";
    private const string BoardFan = "/motherboard/it8688-it87.2624/fan/1";

    private static readonly TimeSpan Quarter = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task The_catalogue_says_how_often_a_slow_sensor_is_read()
    {
        await using var source = Machines.NvidiaDesktop().CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.Equal(TimeSpan.FromSeconds(10), sensors.WithId(DriveTemperature).MinInterval);
        Assert.Equal(TimeSpan.FromSeconds(60), sensors.WithId(DiskTemperature).MinInterval);
        Assert.Equal(TimeSpan.FromSeconds(2), sensors.WithId(BoardFan).MinInterval);

        // A core's temperature is a register of that core: asking wakes a core that sleeps.
        Assert.Equal(TimeSpan.FromSeconds(1), sensors.WithId("/amdcpu/0/temperature/1").MinInterval);
        Assert.Equal(TimeSpan.FromSeconds(1), sensors.WithId("/amdcpu/0/temperature/1000").MinInterval);

        // What costs microseconds is read whenever it is asked.
        Assert.Null(sensors.WithId("/amdcpu/0/load/0").MinInterval);
        Assert.Null(sensors.WithId("/amdcpu/0/clock/0").MinInterval);
        Assert.Null(sensors.WithId("/memory/0/data/0").MinInterval);
    }

    [Fact]
    public async Task A_drive_s_temperature_is_one_command_to_the_drive_in_ten_seconds()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        var file = machine.Files.Reads.Count;

        Assert.Equal(41.85, await source.ReadOneAsync(DriveTemperature));

        var path = machine.Files.Reads[file];

        // Four reads a second for nine and a half seconds: the file is not opened again, and the
        // sensor repeats what it found.
        machine.Files.Write(path, "47850\n");

        for (var read = 0; read < 38; read++)
        {
            machine.Time.Advance(Quarter);
            Assert.Equal(41.85, await source.ReadOneAsync(DriveTemperature));
        }

        Assert.Equal(1, machine.Files.ReadCount(path));

        machine.Time.Advance(TimeSpan.FromMilliseconds(500));

        Assert.Equal(47.85, await source.ReadOneAsync(DriveTemperature));
        Assert.Equal(2, machine.Files.ReadCount(path));
    }

    [Fact]
    public async Task A_fan_behind_a_slow_chip_is_read_every_two_seconds()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        machine.Files.ForgetAccess();

        for (var read = 0; read < 40; read++)
        {
            Assert.Equal(934, await source.ReadOneAsync(BoardFan));
            machine.Time.Advance(Quarter);
        }

        // Ten seconds, five reads.
        Assert.Equal(5, machine.Files.Reads.Count);
    }

    [Fact]
    public async Task A_read_that_failed_is_not_repeated_before_its_interval_either()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        var before = machine.Files.Reads.Count;

        await source.ReadOneAsync(BoardFan);

        var path = machine.Files.Reads[before];

        machine.Files.Fail(path, CapFrameX.Service.Linux.Telemetry.FileSystem.FileReadStatus.Failed);
        machine.Time.Advance(TimeSpan.FromSeconds(2));
        machine.Files.ForgetAccess();

        for (var read = 0; read < 4; read++)
        {
            Assert.Null(await source.ReadOneAsync(BoardFan));
            machine.Time.Advance(Quarter);
        }

        Assert.Single(machine.Files.Reads);
    }
}
