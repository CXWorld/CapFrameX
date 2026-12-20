using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>
/// What on one PC stands for the readings of another. <c>EditorParity</c> compares the same with 1.x's own import, for 13
/// PCs among each other.
/// </summary>
public sealed class OverlayTransferTests
{
    private static readonly string[] GeForce = ["load/GPU Core", "temperature/GPU Core", "power/GPU Power", "data/GPU Memory Used", "data/GPU Memory Dedicated", "factor/GPU Power Limit"];
    private static readonly string[] Radeon = ["load/GPU Core", "temperature/GPU Core", "temperature/GPU Hot Spot", "power/GPU TBP", "power/GPU Power", "data/GPU Memory Dedicated"];

    private static IEnumerable<SensorDescriptor> Device(string name, string kind, IEnumerable<string> sensors, string? id = null) =>
        sensors.Select((sensor, index) => new SensorDescriptor($"/{id ?? name}/{index}", sensor[(sensor.IndexOf('/') + 1)..], name, "")
        {
            HardwareId = id ?? name,
            HardwareKind = kind,
            Type = sensor[..sensor.IndexOf('/')],
        });

    private static IEnumerable<SensorDescriptor> Gpu(string name, IEnumerable<string> sensors, string? id = null) => Device(name, SensorHardwareKinds.Gpu, sensors, id);

    private static IEnumerable<SensorDescriptor> Cpu(string name, params string[] cores) =>
        Device(name, SensorHardwareKinds.Cpu, ["load/CPU Total", "temperature/CPU Package (Tctl/Tdie)", .. cores.Select(core => "load/Core " + core)]);

    private static string Key(string names) => SavedOverlayKeys.SensorKey(names);

    private static OverlayTransfer Transfer(IEnumerable<SensorDescriptor> here, params string[] keys) => new([.. here], keys, []);

    private static (string? Key, OverlayTransferProblem? Problem) Read(OverlayTransfer transfer, string key) => (transfer.Reading(key, out var problem), problem);

    [Fact]
    public void A_key_this_PC_knows_stays()
    {
        var own = Key("NVIDIA GeForce RTX 5090/load/GPU Core");
        var transfer = Transfer(Gpu("NVIDIA GeForce RTX 5090", GeForce), own, "fps", "gpuLoad", "metric/OnlineAverage", "role:cpu-loads/1");

        Assert.All([own, "fps", "gpuLoad", "metric/OnlineAverage", "role:cpu-loads/1"], key => Assert.Equal((key, null), Read(transfer, key)));
        Assert.Empty(transfer.Devices);
    }

    [Fact]
    public void What_has_a_meaning_is_written_by_it_and_the_rest_by_the_name_it_has_here()
    {
        string[] keys = [.. GeForce.Select(sensor => Key("NVIDIA GeForce RTX 5090/" + sensor)), Key("NVIDIA GeForce RTX 5090/load/GPU Bus")];
        var transfer = Transfer(Gpu("NVIDIA GeForce RTX 4060", GeForce), keys);

        Assert.Equal(
            [
                ("gpuLoad", null), ("gpuTemp", null), ("gpuPower", null),
                // "Used" is what the design reads; the meaning stands for "Dedicated", which this card has too.
                (Key("NVIDIA GeForce RTX 4060/data/GPU Memory Used"), null),
                ("vramUsed", null),
                (Key("NVIDIA GeForce RTX 4060/factor/GPU Power Limit"), null),
                (null, OverlayTransferProblem.NoReading),
            ],
            keys.Select(key => Read(transfer, key)));
        Assert.Equal([new("NVIDIA GeForce RTX 5090", "gpu", "NVIDIA", "NVIDIA GeForce RTX 4060", null, ByMeaning: true, ByName: true)], transfer.Devices);
    }

    /// <summary>1.x leaves these empty: there it would have to name a sensor of the other card.</summary>
    [Fact]
    public void A_card_of_another_maker_stands_in_for_what_has_a_meaning_and_for_nothing_else()
    {
        var load = Key("NVIDIA GeForce RTX 5090/load/GPU Core");
        var limit = Key("NVIDIA GeForce RTX 5090/factor/GPU Power Limit");
        var transfer = Transfer(Gpu("AMD Radeon RX 9070 XT", Radeon), load, limit);

        Assert.Equal(("gpuLoad", null), Read(transfer, load));
        Assert.Equal((null, OverlayTransferProblem.NoDevice), Read(transfer, limit));
        Assert.Equal([new("NVIDIA GeForce RTX 5090", "gpu", "NVIDIA", null, OverlayTransferProblem.NoDevice, ByMeaning: true, ByName: false)], transfer.Devices);
    }

    [Fact]
    public void The_two_cards_of_a_PC_stay_two()
    {
        var card = Key("NVIDIA GeForce RTX 5090/load/GPU Core");
        var inside = Key("AMD Radeon(TM) Graphics/load/GPU Core");

        // A meaning would show the card the game runs on in both tiles.
        var both = Transfer([.. Gpu("AMD Radeon 780M Graphics", Radeon), .. Gpu("NVIDIA GeForce RTX 4060", GeForce)], card, inside);
        Assert.Equal((Key("NVIDIA GeForce RTX 4060/load/GPU Core"), null), Read(both, card));
        Assert.Equal((Key("AMD Radeon 780M Graphics/load/GPU Core"), null), Read(both, inside));

        var one = Transfer(Gpu("NVIDIA GeForce RTX 4060", GeForce), card, inside);
        Assert.Equal((Key("NVIDIA GeForce RTX 4060/load/GPU Core"), null), Read(one, card));
        Assert.Equal((null, OverlayTransferProblem.NoDevice), Read(one, inside));

        // Also where one of the two is this PC's own.
        var own = Transfer(Gpu("NVIDIA GeForce RTX 5090", GeForce), card, inside);
        Assert.Equal((null, OverlayTransferProblem.NoDevice), Read(own, inside));
    }

    [Fact]
    public void Of_several_cards_the_one_that_reports_most_of_it_is_meant_and_a_tie_is_not_guessed()
    {
        var spot = Key("AMD Radeon RX 7900 XTX/temperature/GPU Hot Spot");
        var fan = Key("AMD Radeon RX 7900 XTX/flow/GPU Pump");
        var inside = Gpu("AMD Radeon(TM) Graphics", ["load/GPU Core"]);

        var card = Transfer([.. inside, .. Gpu("AMD Radeon RX 9070 XT", [.. Radeon, "flow/GPU Pump"])], spot, fan);
        Assert.Equal(("gpuHotSpot", null), Read(card, spot));
        Assert.Equal((Key("AMD Radeon RX 9070 XT/flow/GPU Pump"), null), Read(card, fan));

        var tie = Transfer([.. Gpu("AMD Radeon RX 9070", Radeon), .. Gpu("AMD Radeon RX 9070 XT", Radeon)], spot, fan);
        Assert.Equal((null, OverlayTransferProblem.SeveralDevices), Read(tie, fan));

        // Two alike are no tie: the model is named, and the overlay reads the one the game runs on.
        var twins = Transfer([.. Gpu("AMD Radeon RX 9070", [.. Radeon, "flow/GPU Pump"], "a"), .. Gpu("AMD Radeon RX 9070", [.. Radeon, "flow/GPU Pump"], "b")], spot, fan);
        Assert.Equal((Key("AMD Radeon RX 9070/flow/GPU Pump"), null), Read(twins, fan));
    }

    [Fact]
    public void A_drive_is_only_itself_and_a_device_without_a_name_is_unknown()
    {
        var drive = Key("Samsung SSD 990 PRO/temperature/Temperature");
        var transfer = Transfer(Device("WD_BLACK SN850X", "storage", ["temperature/Temperature"]), drive, "sensor-id:%2Fnvme%2F0%2Ftemperature%2F0");

        Assert.Equal((null, OverlayTransferProblem.NoDevice), Read(transfer, drive));
        Assert.Equal((null, OverlayTransferProblem.UnknownDevice), Read(transfer, "sensor-id:%2Fnvme%2F0%2Ftemperature%2F0"));
    }

    [Fact]
    public void The_memory_of_a_PC_is_that_of_this_one_whatever_it_is_called()
    {
        var used = Key("Total Memory/data/Memory Used");
        var game = Key("Total Memory/data/RAM Game Used");
        var transfer = Transfer([.. Device("G.Skill F5-6000 (#1)", "memory", ["temperature/Temperature"]), .. Device("Memory", "memory", ["data/Memory Used"])], used, game);

        Assert.Equal(("ramUsed", null), Read(transfer, used));
        Assert.Equal((null, OverlayTransferProblem.NoReading), Read(transfer, game));
        Assert.Equal([new("Total Memory", "memory", null, "Memory", null, ByMeaning: true, ByName: false)], transfer.Devices);
    }

    [Fact]
    public void A_sensor_with_a_slash_in_its_name_is_read_whole()
    {
        var package = Key("AMD Ryzen 7 9800X3D/temperature/CPU Package (Tctl/Tdie)");

        Assert.Equal("CPU Package (Tctl/Tdie)", OverlaySources.NameOf(package));
        Assert.Equal(("cpuTemp", null), Read(Transfer(Cpu("AMD Ryzen 5 7600X"), package), package));
    }

    /// <summary>1.x writes the device twice into the key of a group, and the type of its cores behind the unit.</summary>
    [Fact]
    public void A_group_of_1x_has_the_name_of_its_readings()
    {
        Assert.Equal("CPU core / thread loads, P-cores", OverlaySources.GroupNameOf("device:Cpu%2FCore%20i9|device:Cpu%2FCore%20i9/cpu-loads|%|P"));
        Assert.Equal("CPU core clocks", OverlaySources.GroupNameOf("device:Cpu%2FCore%20i9|device:Cpu%2FCore%20i9/cpu-clocks|MHz"));
        Assert.Equal("CPU core / thread loads, LP-E-cores", OverlaySources.GroupNameOf("role:cpu-loads|LPE"));
    }

    public static TheoryData<string, string[], string, int[]> Groups => new()
    {
        // the types it shows there, the cores there, the role, the places of those that belong to it
        { "P", ["#1 P", "#2 P", "#3 E"], "role:cpu-loads|P", [0, 1] },
        { "P,E", ["#1 P", "#2 E"], "role:cpu-loads", [0, 1] },
        { "P,LPE", ["#1 P", "#2 E", "#3 LPE"], "role:cpu-loads", [0, 1, 2] },
        { "E", ["#1 E", "#2 E"], "role:cpu-loads|E", [0, 1] },
        { "", ["#1 Thread #1", "#1 Thread #2"], "role:cpu-loads", [0, 1] },
    };

    /// <summary>Whatever cores this processor has: which of them there are is asked where the design is shown.</summary>
    [Theory]
    [MemberData(nameof(Groups))]
    public void A_group_becomes_its_role(string shown, string[] there, string role, int[] places)
    {
        var types = shown.Split(',');
        var members = there.Select(core => new OverlayTransferMember(Key("Intel Core i9-14900K/load/Core " + core), null, types.Contains(TypeOf(core)))).ToArray();

        foreach (var here in (string[][])[["#1 P", "#2 E"], ["#1 Thread #1", "#1 Thread #2"], []])
        {
            var transfer = new OverlayTransfer([.. Cpu("AMD Ryzen AI 9 HX 370", here)], members.Select(member => member.Key), []);
            var found = transfer.Group(members)!;

            Assert.Equal(role, found.Key);
            Assert.Equal(places, found.Members);
            Assert.Equal(here.Length > 0, Assert.Single(transfer.Devices).ByMeaning);
        }

        static string TypeOf(string core) => core.Split(' ') is [_, var type, ..] && type is "P" or "E" or "LPE" ? type : "";
    }

    [Fact]
    public void A_group_of_anything_but_cores_has_no_role()
    {
        var fans = new[] { Key("Nuvoton NCT6798D/fan/Fan #1"), Key("Nuvoton NCT6798D/fan/Fan #2") };

        Assert.Null(new OverlayTransfer([.. Cpu("AMD Ryzen AI 9 HX 370", ["#1 P"])], fans, []).Group([.. fans.Select(fan => new OverlayTransferMember(fan, null, true))]));
    }
}
