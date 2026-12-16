using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// Following the kernel's links to the device behind a number.
/// </summary>
/// <remarks>
/// The links are written as sysfs writes them, relative to the directory they really sit in. That
/// is the case a join of path and target gets wrong, and it is every link under <c>/sys/class</c>.
/// </remarks>
public sealed class LinuxFileSystemTests
{
    private const string Device = "/sys/devices/pci0000:00/0000:00:18.3";

    private static InMemoryLinuxFileSystem Sysfs()
    {
        var files = new InMemoryLinuxFileSystem();

        files.Write($"{Device}/hwmon/hwmon3/name", "k10temp\n");
        files.Write($"{Device}/hwmon/hwmon3/temp1_input", "58625\n");
        files.Link("/sys/class/hwmon/hwmon3", "../../devices/pci0000:00/0000:00:18.3/hwmon/hwmon3");
        files.Link($"{Device}/hwmon/hwmon3/device", "../../../0000:00:18.3");

        return files;
    }

    [Fact]
    public void A_class_link_leads_to_the_device_directory()
    {
        Assert.Equal($"{Device}/hwmon/hwmon3", Sysfs().Canonicalize("/sys/class/hwmon/hwmon3"));
    }

    [Fact]
    public void A_link_below_a_link_is_relative_to_where_it_really_sits()
    {
        // Joined to the path it was reached by, "../../../0000:00:18.3" would end at /sys/0000:00:18.3.
        Assert.Equal(Device, Sysfs().Canonicalize("/sys/class/hwmon/hwmon3/device"));
    }

    [Fact]
    public void A_file_is_read_through_the_links_on_its_path()
    {
        var files = Sysfs();

        Assert.Equal("58625", files.ReadTrimmed("/sys/class/hwmon/hwmon3/temp1_input"));
        Assert.Equal(58625, files.ReadInteger("/sys/class/hwmon/hwmon3/device/hwmon/hwmon3/temp1_input"));
        Assert.Equal(new[] { $"{Device}/hwmon/hwmon3/temp1_input", $"{Device}/hwmon/hwmon3/temp1_input" }, files.Reads);
    }

    [Fact]
    public void An_absolute_link_starts_over_at_the_root()
    {
        var files = Sysfs();
        files.Link("/sys/class/hwmon/hwmon9", "/sys/devices/virtual/hwmon/hwmon9");

        Assert.Equal("/sys/devices/virtual/hwmon/hwmon9", files.Canonicalize("/sys/class/hwmon/hwmon9"));
    }

    [Theory]
    [InlineData("/sys/devices/../devices/./pci0000:00//0000:00:18.3/", Device)]
    [InlineData("/../..", "/")]
    [InlineData("/proc/stat", "/proc/stat")]
    public void Dots_and_doubled_slashes_are_taken_out(string path, string expected)
    {
        Assert.Equal(expected, Sysfs().Canonicalize(path));
    }

    [Fact]
    public void A_path_that_does_not_exist_is_kept_as_it_is()
    {
        var files = Sysfs();

        Assert.Equal("/sys/class/hwmon/hwmon7/device", files.Canonicalize("/sys/class/hwmon/hwmon7/device"));
        Assert.False(files.Exists("/sys/class/hwmon/hwmon7/device"));
    }

    [Fact]
    public void Links_that_lead_in_a_circle_end()
    {
        var files = new InMemoryLinuxFileSystem();
        files.Link("/a", "b");
        files.Link("/b", "a");

        // Whatever it ends at: it ends, and nothing is thrown.
        Assert.StartsWith("/", files.Canonicalize("/a/name"));
    }

    [Fact]
    public void A_file_that_is_not_a_number_reads_as_none()
    {
        var files = Sysfs();
        files.Fail($"{Device}/hwmon/hwmon3/temp2_input", FileReadStatus.Failed);

        Assert.Null(files.ReadInteger("/sys/class/hwmon/hwmon3/name"));
        Assert.Null(files.ReadInteger("/sys/class/hwmon/hwmon3/temp2_input"));
        Assert.Null(files.ReadInteger("/sys/class/hwmon/hwmon3/temp9_input"));
        Assert.Equal(FileReadStatus.Failed, files.ReadText("/sys/class/hwmon/hwmon3/temp2_input").Status);
        Assert.Equal(FileReadStatus.NotFound, files.ReadText("/sys/class/hwmon/hwmon3/temp9_input").Status);
    }

    [Fact]
    public void The_real_file_system_answers_what_is_not_there_without_throwing()
    {
        // On the machine the tests run on there is no such path, on Windows nor on Linux; what
        // counts is that every member answers instead of throwing.
        var files = new LinuxFileSystem();
        const string Missing = "/sys/class/hwmon/hwmon-capframex-test/temp1_input";

        Assert.False(files.ReadText(Missing).IsOk);
        Assert.Null(files.ReadText(Missing).Text);
        Assert.Empty(files.ListDirectory("/sys/class/hwmon/hwmon-capframex-test"));
        Assert.False(files.Exists(Missing));
        Assert.Null(files.ReadLink(Missing));
        Assert.Null(files.ReadInteger(Missing));
    }

    [Fact]
    public void The_real_file_system_reads_lists_and_finds_what_is_there()
    {
        var directory = Path.Combine(Path.GetTempPath(), "cfx-telemetry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var file = Path.Combine(directory, "temp1_input");
            File.WriteAllText(file, "58625\n");

            var files = new LinuxFileSystem();

            Assert.Equal(FileReadResult.Ok("58625\n"), files.ReadText(file));
            Assert.Equal(58625, files.ReadInteger(file));
            Assert.Equal(new[] { "temp1_input" }, files.ListDirectory(directory));
            Assert.True(files.Exists(file));
            Assert.True(files.Exists(directory));
            Assert.Null(files.ReadLink(file));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
