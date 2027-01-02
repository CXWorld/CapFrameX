using System.Text.RegularExpressions;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// What the platform port promises, held against the Linux source: when the machine is touched,
/// which files a read reads, and what a sensor answers when its file does not.
/// </summary>
/// <remarks>
/// The machine is a file system in memory that records every read, so "only the requested files"
/// is counted and not assumed. What these tests cannot show is what a real kernel answers; no
/// test here ran against one.
/// </remarks>
public sealed partial class LinuxTelemetrySourceTests
{
    private const string GpuTemperature = "/gpu-amd/0000-03-00.0/temperature/0";
    private const string GpuTemperatureFile = Machines.RadeonCard + "/hwmon/hwmon2/temp1_input";

    [Fact]
    public void Creating_the_source_touches_nothing()
    {
        var machine = Machines.AmdDesktop();

        var source = machine.CreateSource();

        Assert.True(source.Availability.IsAvailable);
        Assert.Equal("Linux · hwmon, sysfs, procfs", source.Description);
        Assert.Empty(source.Readers);
        Assert.Empty(machine.Files.Reads);
        Assert.Empty(machine.Files.Listings);
    }

    [Fact]
    public async Task Before_the_catalogue_was_asked_for_a_read_knows_no_sensor_and_reads_no_file()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();

        var samples = await source.ReadAsync([GpuTemperature, "/amdcpu/0/load/0"]);

        Assert.Equal(new[] { GpuTemperature, "/amdcpu/0/load/0" }, samples.Select(sample => sample.SensorId));
        Assert.All(samples, sample => Assert.Null(sample.Value));
        Assert.Empty(machine.Files.Reads);
    }

    [Fact]
    public async Task Discovering_the_hardware_reads_names_and_labels_but_no_reading()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.NotEmpty(sensors);

        // A reading can wake a sleeping graphics card or take milliseconds on a slow bus. The
        // exceptions are the RAPL counter, since whether it may be read is only known by trying, and
        // the mainboard's chip, whose unused inputs only their values tell.
        Assert.DoesNotContain(machine.Files.Reads, path => Reading().IsMatch(path) && !path.StartsWith("/sys/devices/platform/nct6775.656/", StringComparison.Ordinal));
        Assert.Contains(machine.Files.Reads, path => path.EndsWith("/intel-rapl:0/energy_uj", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_sensor_has_an_id_of_its_own()
    {
        foreach (var machine in new[] { Machines.AmdDesktop(raplReadable: true), Machines.IntelHybridLaptop(), Machines.NvidiaDesktop() })
        {
            await using var source = machine.CreateSource();

            var sensors = await source.GetSensorsAsync();

            Assert.Equal(sensors.Count, sensors.Select(sensor => sensor.Id).Distinct(StringComparer.Ordinal).Count());
            Assert.All(sensors, sensor => Assert.Matches(@"^/[a-z0-9._-]+/[a-z0-9._-]+/[a-z]+/\d+$", sensor.Id));
            Assert.All(sensors, sensor => Assert.StartsWith(sensor.HardwareId + "/", sensor.Id));
            Assert.All(sensors, sensor => Assert.Contains(sensor.HardwareKind, SensorHardwareKinds.Order));
            Assert.All(sensors, sensor => Assert.NotEqual(string.Empty, sensor.Unit));
        }
    }

    [Fact]
    public async Task A_read_reads_the_one_file_behind_the_one_sensor_it_was_asked_for()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        machine.Files.ForgetAccess();

        var samples = await source.ReadAsync([GpuTemperature]);

        Assert.Equal(52, samples[0].Value);
        Assert.Equal(new[] { GpuTemperatureFile }, machine.Files.Reads);
        Assert.Empty(machine.Files.Listings);
    }

    [Fact]
    public async Task Sensors_that_share_a_file_read_it_once()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        machine.Files.ForgetAccess();

        // Total, the busiest and two threads: all from /proc/stat. Two lines of /proc/meminfo.
        await source.ReadAsync(["/amdcpu/0/load/0", "/amdcpu/0/load/1", "/amdcpu/0/load/2", "/amdcpu/0/load/10", "/memory/0/data/0", "/memory/0/data/1"]);

        Assert.Equal(new[] { "/proc/stat", "/proc/meminfo" }, machine.Files.Reads);
    }

    [Fact]
    public async Task The_highest_clock_reads_the_clocks_of_its_cores_and_shares_them_with_theirs()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        machine.Files.ForgetAccess();

        await source.ReadAsync(["/amdcpu/0/clock/0", "/amdcpu/0/clock/1", "/amdcpu/0/clock/8"]);

        Assert.Equal(16, machine.Files.Reads.Count);
        Assert.Equal(16, machine.Files.Reads.Distinct().Count());
        Assert.All(machine.Files.Reads, path => Assert.EndsWith("/cpufreq/scaling_cur_freq", path));

        machine.Files.ForgetAccess();

        // One core alone: its two threads and nothing else.
        await source.ReadAsync(["/amdcpu/0/clock/2"]);

        Assert.Equal(
            new[] { "/sys/devices/system/cpu/cpu1/cpufreq/scaling_cur_freq", "/sys/devices/system/cpu/cpu9/cpufreq/scaling_cur_freq" },
            machine.Files.Reads);
    }

    [Fact]
    public async Task Reading_everything_reads_no_file_twice()
    {
        foreach (var machine in new[] { Machines.AmdDesktop(raplReadable: true), Machines.IntelHybridLaptop(), Machines.NvidiaDesktop() })
        {
            await using var source = machine.CreateSource();
            var sensors = await source.GetSensorsAsync();
            machine.Files.ForgetAccess();

            var samples = await source.ReadAsync([.. sensors.Select(sensor => sensor.Id)]);

            Assert.Equal(sensors.Select(sensor => sensor.Id), samples.Select(sample => sample.SensorId));
            Assert.Equal(machine.Files.Reads.Count, machine.Files.Reads.Distinct().Count());
            Assert.Empty(machine.Files.Listings);
        }
    }

    [Fact]
    public async Task Reading_nothing_reads_nothing()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        machine.Files.ForgetAccess();

        Assert.Empty(await source.ReadAsync([]));
        Assert.Empty(machine.Files.Reads);
    }

    [Fact]
    public async Task An_id_the_source_does_not_know_comes_back_without_a_value()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        machine.Files.ForgetAccess();

        var samples = await source.ReadAsync(["/gone/0/load/0", GpuTemperature, "", GpuTemperature]);

        // Not omitted, in the order asked, and once per time it was asked for.
        Assert.Equal(new[] { "/gone/0/load/0", GpuTemperature, "", GpuTemperature }, samples.Select(sample => sample.SensorId));
        Assert.Equal(new double?[] { null, 52, null, 52 }, samples.Select(sample => sample.Value));
        Assert.All(samples, sample => Assert.Equal(machine.Time.GetUtcNow(), sample.Timestamp));
        Assert.Single(machine.Files.Reads);
    }

    [Fact]
    public async Task A_file_that_vanished_since_the_discovery_costs_its_sensor_the_value_and_nothing_else()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // The amdgpu driver is unloaded: its hwmon chip is gone with every file in it.
        machine.Files.Delete("/sys/class/hwmon/hwmon2");
        machine.Files.Delete($"{Machines.RadeonCard}/hwmon");

        var values = await source.ReadByIdAsync([GpuTemperature, "/gpu-amd/0000-03-00.0/fan/0", "/gpu-amd/0000-03-00.0/load/0", "/amdcpu/0/temperature/1"]);

        Assert.Null(values[GpuTemperature]);
        Assert.Null(values["/gpu-amd/0000-03-00.0/fan/0"]);
        Assert.Equal(97, values["/gpu-amd/0000-03-00.0/load/0"]);
        Assert.Equal(58.625, values["/amdcpu/0/temperature/1"]);
    }

    [Theory]
    [InlineData(FileReadStatus.Failed)]
    [InlineData(FileReadStatus.AccessDenied)]
    public async Task A_file_the_driver_answers_with_an_error_reads_as_no_value(FileReadStatus status)
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // A graphics card that sleeps answers EPERM, a fan header nothing is plugged into ENODATA.
        machine.Files.Fail(GpuTemperatureFile, status);

        Assert.Null(await source.ReadOneAsync(GpuTemperature));

        machine.Files.Write(GpuTemperatureFile, "53000\n");

        Assert.Equal(53, await source.ReadOneAsync(GpuTemperature));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("N/A\n")]
    [InlineData("12.5\n")]
    [InlineData("99999999999999999999999\n")]
    public async Task A_file_that_holds_no_whole_number_reads_as_no_value(string content)
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        machine.Files.Write(GpuTemperatureFile, content);

        Assert.Null(await source.ReadOneAsync(GpuTemperature));
    }

    [Fact]
    public async Task Asking_for_the_hardware_again_finds_a_chip_under_its_new_number()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // The driver was reloaded: the chip of the same card is now hwmon7.
        machine.Files.Delete("/sys/class/hwmon/hwmon2");
        machine.Files.Delete($"{Machines.RadeonCard}/hwmon");
        machine.Hwmon(Machines.RadeonCard, "amdgpu", ("temp1_input", "71000"), ("temp1_label", "edge"));

        Assert.Null(await source.ReadOneAsync(GpuTemperature));

        var sensors = await source.GetSensorsAsync();

        Assert.Contains(sensors, sensor => sensor.Id == GpuTemperature);
        Assert.DoesNotContain(sensors, sensor => sensor.Id == "/gpu-amd/0000-03-00.0/fan/0");
        Assert.Equal(71, await source.ReadOneAsync(GpuTemperature));
    }

    [Fact]
    public async Task Asking_for_the_hardware_again_does_not_cost_a_load_its_next_value()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync(["/amdcpu/0/load/0"]);

        await source.GetSensorsAsync();
        machine.CpuTimes([.. Enumerable.Range(0, 16).Select(cpu => (cpu, 10_025L, 90_075L))]);

        // The times of the read before the second discovery are still what this one is compared with.
        Assert.Equal(25, await source.ReadOneAsync("/amdcpu/0/load/0"));
    }

    [Fact]
    public async Task Reads_from_several_callers_at_once_all_answer()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        var sensors = await source.GetSensorsAsync();
        string[] ids = [.. sensors.Select(sensor => sensor.Id)];

        var reads = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => source.ReadAsync(ids).AsTask()));

        Assert.All(reads, samples => Assert.Equal(ids.Length, samples.Count));
        Assert.All(reads, samples => Assert.Equal(52, samples.Single(sample => sample.SensorId == GpuTemperature).Value));
    }

    [Fact]
    public async Task A_disposed_source_says_so()
    {
        var machine = Machines.AmdDesktop();
        var source = machine.CreateSource();
        await source.GetSensorsAsync();

        await source.DisposeAsync();
        await source.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await source.ReadAsync([GpuTemperature]));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await source.GetSensorsAsync());
    }

    [Fact]
    public async Task A_machine_that_shows_nothing_has_no_sensors_and_says_why_power_is_missing()
    {
        // No /proc, no /sys: what the real file system of a Windows machine looks like to the source.
        var files = new InMemoryLinuxFileSystem();
        await using var source = new CapFrameX.Service.Linux.Telemetry.LinuxTelemetrySource(files);

        var sensors = await source.GetSensorsAsync();

        Assert.Empty(sensors);
        Assert.True(source.Availability.IsAvailable);
        Assert.False(source.LowLevelAvailability.IsAvailable);
        Assert.Contains("no RAPL energy counters", source.LowLevelAvailability.Reason);
        Assert.Equal("Linux · hwmon, sysfs, procfs", source.Description);
        Assert.Contains(source.Readers, reader => reader is { Reader: "cpu", Availability.IsAvailable: false });
        Assert.Contains(source.Readers, reader => reader is { Reader: "memory", Availability.IsAvailable: false });
    }

    // The files that are readings: a discovery must not read one of them.
    [GeneratedRegex(@"_(input|average)$|/pwm\d+$|scaling_cur_freq$|_busy_percent$|/mem_info_|^/proc/stat$|freq_mhz$|act_freq$")]
    private static partial Regex Reading();
}
