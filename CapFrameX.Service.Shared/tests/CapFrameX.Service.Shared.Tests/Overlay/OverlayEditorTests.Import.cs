using System.Text.Json;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.OverlayEditor;

namespace CapFrameX.Service.Shared.Tests.Overlay;

// A design of another PC, and what becomes of it here.
public sealed partial class OverlayEditorTests
{
    /// <summary>A PC with a GeForce and a processor of two P-cores with two threads each and some E-cores.</summary>
    private static OverlayHardware Pc(int eCores = 2)
    {
        (string Type, string Name)[] cpu =
        [
            ("load", "CPU Total"), ("load", "Core #1 P Thread #1"), ("load", "Core #1 P Thread #2"), ("load", "Core #2 P Thread #1"), ("load", "Core #2 P Thread #2"),
            .. Enumerable.Range(3, eCores).Select(core => ("load", $"Core #{core} E")),
        ];
        (string Type, string Name)[] gpu = [("load", "GPU Core"), ("temperature", "GPU Core"), ("factor", "GPU Power Limit")];
        SensorDescriptor[] sensors =
        [
            .. cpu.Select((sensor, index) => new SensorDescriptor($"/cpu/{index}", sensor.Name, "Intel Core i5-13600K", "%") { HardwareId = "cpu", HardwareKind = SensorHardwareKinds.Cpu, Type = sensor.Type }),
            .. gpu.Select((sensor, index) => new SensorDescriptor($"/gpu/{index}", sensor.Name, "NVIDIA GeForce RTX 4060", "%") { HardwareId = "gpu", HardwareKind = SensorHardwareKinds.Gpu, Type = sensor.Type }),
        ];

        return new OverlayHardware(sensors, FrameMetrics.None, OverlaySources.Groups(sensors));
    }

    /// <summary>A design of these tiles that another PC's sensors are read by.</summary>
    private static string Reading(params (string Label, string Key)[] tiles) => Design(canvas: true, string.Join(", ", tiles.Select((tile, index) =>
        Tile(0, 48 * index, 200, 40, tile.Label).Replace("\"key\": \"fps\"", $"\"key\": \"{tile.Key}\"", StringComparison.Ordinal))));

    private static OverlayEditorTileDto[] Tiles(string json) =>
        [.. EditingSession.OpenAsync("fitted", json, renderer: null).GetAwaiter().GetResult().Describe().Tiles];

    [WithEditorFact]
    public void A_design_of_another_PC_reads_this_one_and_says_what_stays_empty()
    {
        var fit = EditingSession.Fit(
            Reading(
                ("Load", "sensor:NVIDIA%20GeForce%20RTX%205090%2Fload%2FGPU%20Core"),
                ("Limit", "sensor:NVIDIA%20GeForce%20RTX%205090%2Ffactor%2FGPU%20Power%20Limit"),
                ("Drive", "sensor:SSD%20990%2Ftemperature%2FTemperature"),
                ("Factor", "metric/FrameGenerationFactor")),
            Pc());

        Assert.True(fit.Import.Changed);
        Assert.Equal(["gpuLoad", "sensor:NVIDIA%20GeForce%20RTX%204060%2Ffactor%2FGPU%20Power%20Limit", "sensor:SSD%20990%2Ftemperature%2FTemperature", "metric/FrameGenerationFactor"],
            Tiles(fit.Json).Select(tile => tile.Fields.GetProperty("key").GetString()));
        Assert.Equal(
            [
                new("NVIDIA GeForce RTX 5090", "NVIDIA GeForce RTX 4060", null),
                new OverlayImportDeviceDto("SSD 990", null, "This PC does not have it."),
            ],
            fit.Import.Devices);
        Assert.Equal(
            [
                new("Drive", "Temperature", "This PC has no such device."),
                new OverlayImportMissingDto("Factor", "Frame generation factor", "This version of CapFrameX does not read it."),
            ],
            fit.Import.Missing);
    }

    /// <summary>The load is then that of the card the game runs on, whichever of them 1.x would have taken.</summary>
    [WithEditorFact]
    public void With_two_cards_here_it_says_which_readings_are_of_which()
    {
        var pc = Pc();
        pc = pc with
        {
            Sensors = [.. pc.Sensors, new SensorDescriptor("/igpu/0", "GPU Core", "Intel UHD Graphics 770", "%") { HardwareId = "igpu", HardwareKind = SensorHardwareKinds.Gpu, Type = "load" }],
        };
        const string load = "sensor:NVIDIA%20GeForce%20RTX%205090%2Fload%2FGPU%20Core", limit = "sensor:NVIDIA%20GeForce%20RTX%205090%2Ffactor%2FGPU%20Power%20Limit";

        Assert.Equal("the graphics card the game runs on", TargetOf(("Load", load)));
        Assert.Equal("NVIDIA GeForce RTX 4060", TargetOf(("Limit", limit)));
        Assert.Equal("the graphics card the game runs on, and NVIDIA GeForce RTX 4060", TargetOf(("Load", load), ("Limit", limit)));

        string? TargetOf(params (string, string)[] tiles) => Assert.Single(EditingSession.Fit(Reading(tiles), pc).Import.Devices).Target;
    }

    [WithEditorFact]
    public void A_design_that_names_no_PC_is_the_same_text_afterwards()
    {
        var text = Reading(("Load", "gpuLoad"), ("FPS", "metric/OnlineAverage"));
        var fit = EditingSession.Fit(text, Pc());

        Assert.Same(text, fit.Json);
        Assert.False(fit.Import.Changed);
        Assert.Empty(fit.Import.Devices);
        Assert.Empty(fit.Import.Missing);
    }

    [WithEditorFact]
    public void Every_shipped_design_can_be_fitted_and_stays_a_design()
    {
        foreach (var preset in Presets.All)
        {
            var text = Presets.Read(preset.Id)!;
            var fit = EditingSession.Fit(text, Pc(eCores: 8));

            Assert.Equal(fit.Json != text, fit.Import.Changed);
            Assert.NotEmpty(Tiles(fit.Json));
        }
    }

    /// <summary>The design has room for eight E-cores and was made of another number of them.</summary>
    [WithEditorFact]
    public async Task A_group_takes_the_cores_of_this_processor_and_keeps_what_was_done_to_them()
    {
        var session = await OpenAsync(Canvas());
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.AddTile, string.Empty, Tile: new OverlayNewTileDto("group", "role:cpu-loads")));
        var path = session.Selection.Single();
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(1, Shown: false), new(2, Label: "Effi")]));
        var json = _profiles.Get(session.ProfileId).Profile is not null ? (await SavedAsync(session)) : throw new InvalidOperationException();

        // As 1.x saves it: with the sensors of the PC it was made on.
        var there = json
            .Replace("role:cpu-loads/1", "sensor:Intel%20Core%20i9%2Fload%2FCore%20%231%20P%20Thread%20%231", StringComparison.Ordinal)
            .Replace("role:cpu-loads/2", "sensor:Intel%20Core%20i9%2Fload%2FCore%20%231%20P%20Thread%20%232", StringComparison.Ordinal)
            .Replace("role:cpu-loads/3", "sensor:Intel%20Core%20i9%2Fload%2FCore%20%232%20E", StringComparison.Ordinal)
            .Replace("role:cpu-loads", "device:Cpu%2FIntel%20Core%20i9|device:Cpu%2FIntel%20Core%20i9/cpu-loads|%", StringComparison.Ordinal);

        var fit = EditingSession.Fit(there, Pc());
        var group = Assert.Single(Tiles(fit.Json), tile => tile.Kind == "group");

        Assert.Equal("role:cpu-loads", group.Group!.Readings.Key);
        Assert.Equal(
            [("role:cpu-loads/1", true), ("role:cpu-loads/2", false), ("role:cpu-loads/3", true), ("role:cpu-loads/4", true), ("role:cpu-loads/5", true), ("role:cpu-loads/6", true)],
            group.Group.Members.Select(member => (member.Key, member.Shown)));
        Assert.Equal([new(group.Fields.GetProperty("label").GetString()!, "CPU core / thread loads", 3, 6)], fit.Import.Groups);
        Assert.Equal([new("Intel Core i9", "Intel Core i5-13600K", null)], fit.Import.Devices);
        Assert.Empty(fit.Import.Missing);

        // A core has the name it was given where there is one of that number and type. Here the second is a P-core.
        Assert.DoesNotContain(group.Group.Members, member => member.Label == "Effi");

        // And the same once more: what every PC knows is only made longer or shorter.
        var larger = EditingSession.Fit(fit.Json, Pc(eCores: 4));
        Assert.Equal([6, 8], larger.Import.Groups.SelectMany(grown => new[] { grown.Before, grown.After }));
        Assert.False(Assert.Single(Tiles(larger.Json), tile => tile.Kind == "group").Group!.Members[1].Shown);
        Assert.False(EditingSession.Fit(larger.Json, Pc(eCores: 4)).Import.Changed);
    }

    [WithEditorFact]
    public void A_group_of_cores_this_processor_has_not_stays_and_says_so()
    {
        var blueline = Presets.Read("BLUELINE-Core-9")!;
        var fit = EditingSession.Fit(blueline, Pc(eCores: 16));

        Assert.Empty(fit.Import.Devices);
        Assert.Contains(new OverlayImportGroupDto("", "CPU core / thread loads, P-cores", 8, 4), fit.Import.Groups);
        Assert.Contains(fit.Import.Missing, missing => missing is { Reading: "CPU core / thread loads, LP-E-cores", Reason: "This processor has no cores of that type." });
        Assert.Contains("role:cpu-loads|LPE/4", fit.Json, StringComparison.Ordinal);
    }

    [WithEditorFact]
    public async Task The_editor_fits_with_the_sensors_it_is_given_and_leaves_what_it_does_not_open()
    {
        var fit = await Editor.FitAsync(Reading(("Load", "sensor:NVIDIA%20GeForce%20RTX%205090%2Fload%2FGPU%20Core")));

        Assert.Contains("\"gpuLoad\"", fit!.Json, StringComparison.Ordinal);
        Assert.Equal([new("NVIDIA GeForce RTX 5090", "Arc B580", null)], fit.Import.Devices);

        Assert.Null(await Editor.FitAsync("""{ "version": 1, "name": "By hand", "root": { "type": "panel", "children": [] } }"""));
    }

    private async Task<string> SavedAsync(OverlayEditorDto session)
    {
        Assert.Equal(OverlayEditorStatus.Ok, (await Editor.SaveAsync(session.Id, new SaveOverlayEditorRequest(session.Revision))).Status);

        return _profiles.Get(session.ProfileId).Profile!.Design.GetRawText();
    }
}
