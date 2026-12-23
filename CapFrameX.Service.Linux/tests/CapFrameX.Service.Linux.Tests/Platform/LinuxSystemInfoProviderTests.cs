using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.SystemInfo;
using CapFrameX.Service.Linux.Tests.Telemetry;

namespace CapFrameX.Service.Linux.Tests.Platform;

/// <summary>What the files of a Linux PC say about it. The files are made up in the form the kernel's documentation gives them.</summary>
public sealed class LinuxSystemInfoProviderTests
{
    private readonly LinuxMachine _pc = new();

    private async Task<SystemDescription> ReadAsync()
    {
        var known = new SystemDescription();

        await foreach (var part in new LinuxSystemInfoProvider(_pc.Files).ReadAsync())
        {
            known = known.With(part);
        }

        return known;
    }

    private LinuxMachine Blocks(string size, int online, int offline = 0)
    {
        _pc.Attribute("/sys/devices/system/memory/block_size_bytes", size).Attribute("/sys/devices/system/memory/auto_online_blocks", "online");

        for (var i = 0; i < online + offline; i++)
        {
            // They are not numbered through: a hole lies below 4 GiB.
            _pc.Attribute($"/sys/devices/system/memory/memory{(i < 16 ? i : i + 16)}/state", i < online ? "online" : "offline");
        }

        return _pc;
    }

    [Fact]
    public async Task A_desktop_is_named_in_the_words_of_1x()
    {
        Blocks("8000000", online: 256)
            .Attribute("/proc/sys/kernel/hostname", "gaming")
            .Attribute("/sys/class/dmi/id/board_vendor", "ASUSTeK COMPUTER INC.")
            .Attribute("/sys/class/dmi/id/board_name", "ROG STRIX X870E-E GAMING WIFI")
            .Kernel("6.18.2-3-cachyos")
            .Text("/etc/os-release", "NAME=\"CachyOS Linux\"", "PRETTY_NAME=\"CachyOS\"", "ID=cachyos")
            .Processor("AuthenticAMD", "AMD Ryzen 7 9800X3D 8-Core Processor", [new SimulatedCore(0, [0, 1])]);

        var pc = await ReadAsync();

        Assert.Equal("gaming", pc.DeviceName);
        Assert.Equal("ASUS ROG STRIX X870E-E GAMING WIFI", pc.Mainboard);
        Assert.Equal("32GB", pc.Memory);
        Assert.Equal("CachyOS Kernel 6.18.2-3-cachyos", pc.OperatingSystem);
        Assert.StartsWith("AMD Ryzen 7 9800X3D", pc.Processor);

        // What only Windows has, and what the layer and the sensors know better.
        Assert.Null(pc.GameMode);
        Assert.Null(pc.HardwareScheduling);
        Assert.Null(pc.GraphicsCard);
        Assert.Equal(new SystemDescription(), new LinuxSystemInfoProvider(_pc.Files).ReadChanging());
    }

    [Fact]
    public async Task Memory_that_is_switched_off_does_not_count()
    {
        // Two gigabytes a block.
        Blocks("80000000", online: 8, offline: 8);

        Assert.Equal("16GB", (await ReadAsync()).Memory);
    }

    [Fact]
    public async Task A_kernel_without_memory_blocks_says_its_total_which_is_a_little_less()
    {
        _pc.Text("/proc/meminfo", "MemTotal:       32562212 kB", "MemFree:         1234567 kB");

        Assert.Equal("32GB", (await ReadAsync()).Memory);
    }

    [Fact]
    public async Task A_board_whose_maker_left_the_texts_empty_has_no_name()
    {
        _pc.Attribute("/sys/class/dmi/id/board_vendor", "To Be Filled By O.E.M.").Attribute("/sys/class/dmi/id/board_name", "Default string");

        Assert.Null((await ReadAsync()).Mainboard);
    }

    [Fact]
    public async Task The_other_place_of_os_release_counts_as_well()
    {
        _pc.Text("/usr/lib/os-release", "ID=arch", "PRETTY_NAME='Arch Linux'").Kernel("6.18.2-arch1-1");

        Assert.Equal("Arch Linux Kernel 6.18.2-arch1-1", (await ReadAsync()).OperatingSystem);
    }

    [Fact]
    public async Task A_machine_that_says_nothing_is_Linux_and_no_more()
    {
        Assert.Equal(new SystemDescription { OperatingSystem = "Linux" }, await ReadAsync());
    }
}
