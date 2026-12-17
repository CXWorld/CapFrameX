using System.Globalization;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// The load of an Intel GPU from what its clients used: the engine times in the processes'
/// fdinfo files.
/// </summary>
public sealed class DrmClientLoadTests
{
    private const string Card = "/gpu-intel/0000-00-02.0";
    private const string Core = Card + "/load/0";
    private const string Computing = Card + "/load/1";
    private const string Media = Card + "/load/2";

    private static readonly TimeSpan Half = TimeSpan.FromMilliseconds(500);

    [Fact]
    public async Task The_loads_are_listed_where_processes_show_their_files()
    {
        await using var source = Laptop().CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                $"{Core} | GPU Core | load | % | gpu.load | logged",
                $"{Computing} | GPU Computing | load | % | - | -",
                $"{Media} | GPU Media Engine | load | % | - | -",
                $"{Card}/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
            ];

        Assert.Equal(expected, sensors.Where(sensor => sensor.HardwareId == Card).Select(Catalogue.Line));
    }

    [Fact]
    public async Task Without_proc_there_is_no_load_to_offer()
    {
        // The machine as the other tests have it: no /proc/self/fdinfo.
        await using var source = Machines.IntelHybridLaptop().CreateSource();

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor is { HardwareId: Card, Type: "load" });
    }

    [Fact]
    public async Task The_load_is_what_all_clients_used_over_the_time_that_passed()
    {
        var machine = Laptop();
        Client(machine, process: 2343, file: 67, client: 59, render: 1_000_000_000);
        Client(machine, process: 5120, file: 12, client: 301, render: 500_000_000, video: 40_000_000);

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // The first read has nothing to be the difference to.
        Assert.Null(await source.ReadOneAsync(Core));

        machine.Time.Advance(Half);
        Client(machine, process: 2343, file: 67, client: 59, render: 1_050_000_000);
        Client(machine, process: 5120, file: 12, client: 301, render: 650_000_000, video: 140_000_000);

        var loads = await source.ReadByIdAsync([Core, Computing, Media]);

        // 50 ms and 150 ms of the render engine in 500 ms; 100 ms of two video engines.
        Assert.Equal(40, loads[Core]);
        Assert.Equal(40, loads[Computing]);
        Assert.Equal(10, loads[Media]);
    }

    [Fact]
    public async Task A_client_open_through_several_files_counts_once()
    {
        var machine = Laptop();
        Client(machine, process: 2343, file: 67, client: 59, render: 1_000_000_000);
        Client(machine, process: 2343, file: 68, client: 59, render: 1_000_000_000);
        Client(machine, process: 2487, file: 9, client: 59, render: 1_000_000_000);

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadOneAsync(Core);

        machine.Time.Advance(Half);

        foreach (var (process, file) in new[] { (2343, 67), (2343, 68), (2487, 9) })
        {
            Client(machine, process, file, client: 59, render: 1_100_000_000);
        }

        machine.Files.ForgetAccess();

        Assert.Equal(20, await source.ReadOneAsync(Core));

        // Once the files are known to be one client's, one of them is read.
        Assert.Single(machine.Files.Reads);
    }

    [Fact]
    public async Task A_client_that_appears_counts_from_the_next_look_on_and_one_that_closes_is_dropped()
    {
        var machine = Laptop();
        Client(machine, process: 2343, file: 67, client: 59, render: 0);

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadOneAsync(Core);

        // A game starts: a new process with the card open.
        machine.Time.Advance(Half);
        Client(machine, process: 7000, file: 30, client: 400, render: 5_000_000_000);
        Assert.Equal(0, await source.ReadOneAsync(Core));

        // The processes are looked at every five seconds; the read that finds the game has no
        // earlier value of it and counts nothing for it yet.
        machine.Time.Advance(TimeSpan.FromSeconds(5));
        Client(machine, process: 7000, file: 30, client: 400, render: 6_000_000_000);
        Assert.Equal(0, await source.ReadOneAsync(Core));

        machine.Time.Advance(Half);
        Client(machine, process: 7000, file: 30, client: 400, render: 6_200_000_000);
        Assert.Equal(40, await source.ReadOneAsync(Core));

        // The game ends.
        machine.Files.Delete("/proc/7000");
        machine.Time.Advance(Half);
        Assert.Equal(0, await source.ReadOneAsync(Core));
    }

    [Fact]
    public async Task Between_two_looks_only_the_known_files_are_read()
    {
        var machine = Laptop();
        Client(machine, process: 2343, file: 67, client: 59, render: 0);

        for (var process = 100; process < 140; process++)
        {
            machine.Files.Link($"/proc/{process}/fd/0", "/dev/null");
            machine.Files.Link($"/proc/{process}/fd/1", "socket:[4711]");
            machine.Text($"/proc/{process}/fdinfo/0", "pos:\t0", "flags:\t0100002");
            machine.Text($"/proc/{process}/fdinfo/1", "pos:\t0", "flags:\t02");
        }

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadOneAsync(Core);
        machine.Files.ForgetAccess();

        for (var read = 0; read < 4; read++)
        {
            machine.Time.Advance(Half);
            await source.ReadOneAsync(Core);
        }

        Assert.Empty(machine.Files.Listings);
        Assert.Equal(4, machine.Files.Reads.Count);
        Assert.All(machine.Files.Reads, path => Assert.Equal("/proc/2343/fdinfo/67", path));
    }

    [Fact]
    public async Task Asked_four_times_a_second_the_clients_are_read_twice_a_second()
    {
        var machine = Laptop();
        Client(machine, process: 2343, file: 67, client: 59, render: 0);

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadOneAsync(Core);
        machine.Files.ForgetAccess();

        long used = 0;
        var loads = new List<double?>();

        for (var read = 0; read < 8; read++)
        {
            machine.Time.Advance(TimeSpan.FromMilliseconds(250));
            Client(machine, process: 2343, file: 67, client: 59, render: used += 100_000_000);
            loads.Add(await source.ReadOneAsync(Core));
        }

        // 100 ms of every 250 ms: 40 %, taken over half a second and repeated in between.
        Assert.Equal([null, 40, 40, 40, 40, 40, 40, 40], loads);
        Assert.Equal(4, machine.Files.ReadCount("/proc/2343/fdinfo/67"));
    }

    [Fact]
    public async Task The_engine_times_of_another_card_are_not_this_card_s()
    {
        var machine = Laptop();
        Client(machine, process: 2343, file: 67, client: 59, render: 0);
        Client(machine, process: 2343, file: 70, client: 7, render: 0, card: "0000:03:00.0");

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadOneAsync(Core);

        machine.Time.Advance(Half);
        Client(machine, process: 2343, file: 67, client: 59, render: 25_000_000);
        Client(machine, process: 2343, file: 70, client: 7, render: 250_000_000, card: "0000:03:00.0");

        Assert.Equal(5, await source.ReadOneAsync(Core));
    }

    [Fact]
    public async Task The_xe_driver_s_cycles_are_a_share_of_the_cycles_that_passed()
    {
        var machine = Laptop();
        Cycles(machine, process: 2343, file: 67, client: 59, used: 1_000, available: 100_000);
        Cycles(machine, process: 5120, file: 12, client: 301, used: 0, available: 100_000);

        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadOneAsync(Core);

        machine.Time.Advance(Half);
        Cycles(machine, process: 2343, file: 67, client: 59, used: 3_000, available: 110_000);
        Cycles(machine, process: 5120, file: 12, client: 301, used: 4_500, available: 110_000);

        // 2000 and 4500 of the 10000 cycles the GPU's clock made.
        Assert.Equal(65, await source.ReadOneAsync(Core));
    }

    /// <summary>The laptop with a /proc that shows the files of its processes.</summary>
    private static LinuxMachine Laptop()
    {
        var machine = Machines.IntelHybridLaptop();

        machine.Files.CreateDirectory("/proc/self/fdinfo");

        // A process of another user: it is there, and its files cannot be listed.
        machine.Files.CreateDirectory("/proc/1");

        return machine;
    }

    private static void Client(LinuxMachine machine, int process, int file, int client, long render, long video = 0, string card = "0000:00:02.0")
    {
        machine.Files.Link($"/proc/{process}/fd/{file}", "/dev/dri/renderD128");
        machine.Text(
            $"/proc/{process}/fdinfo/{file}",
            "pos:\t0",
            "flags:\t02104002",
            "mnt_id:\t362",
            "ino:\t472",
            "drm-driver:\ti915",
            string.Create(CultureInfo.InvariantCulture, $"drm-client-id:\t{client}"),
            $"drm-pdev:\t{card}",
            "drm-total-system0:\t497496 KiB",
            "drm-resident-system0:\t216228 KiB",
            string.Create(CultureInfo.InvariantCulture, $"drm-engine-render:\t{render} ns"),
            "drm-engine-copy:\t0 ns",
            string.Create(CultureInfo.InvariantCulture, $"drm-engine-video:\t{video} ns"),
            "drm-engine-capacity-video:\t2",
            "drm-engine-video-enhance:\t0 ns");
    }

    private static void Cycles(LinuxMachine machine, int process, int file, int client, long used, long available)
    {
        machine.Files.Link($"/proc/{process}/fd/{file}", "/dev/dri/renderD128");
        machine.Text(
            $"/proc/{process}/fdinfo/{file}",
            "drm-driver:\txe",
            string.Create(CultureInfo.InvariantCulture, $"drm-client-id:\t{client}"),
            "drm-pdev:\t0000:00:02.0",
            string.Create(CultureInfo.InvariantCulture, $"drm-cycles-rcs:\t{used}"),
            string.Create(CultureInfo.InvariantCulture, $"drm-total-cycles-rcs:\t{available}"),
            "drm-cycles-bcs:\t0",
            string.Create(CultureInfo.InvariantCulture, $"drm-total-cycles-bcs:\t{available}"));
    }
}
