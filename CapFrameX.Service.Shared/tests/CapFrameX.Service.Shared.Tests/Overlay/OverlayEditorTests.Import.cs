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

    /// <summary>They name no PC, so there is nothing to fit, whatever processor this one has. What it has not is said.</summary>
    [WithEditorFact]
    public void A_shipped_design_is_the_same_text_on_every_PC()
    {
        foreach (var preset in Presets.All)
        {
            var text = Presets.Read(preset.Id)!;

            foreach (var eCores in (int[])[2, 8, 40])
            {
                var fit = EditingSession.Fit(text, Pc(eCores));

                Assert.Same(text, fit.Json);
                Assert.Empty(fit.Import.Devices);
            }
        }

        var missing = EditingSession.Fit(Presets.Read("BLUELINE-Core-9")!, Pc(eCores: 16)).Import.Missing;
        Assert.Contains(missing, missing => missing is { Reading: "CPU core / thread loads, LP-E-cores", Reason: "This processor has no cores of that type." });
        Assert.DoesNotContain(missing, missing => missing.Reading is "CPU core / thread loads, P-cores" or "CPU core / thread loads, E-cores");
    }

    [WithEditorFact]
    public async Task A_group_of_another_PC_keeps_what_was_done_to_it()
    {
        var session = await OpenAsync(Canvas());
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.AddTile, string.Empty, Tile: new OverlayNewTileDto("group", "role:cpu-loads")));
        var path = session.Selection.Single();
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(1, Shown: false), new(2, Label: "Effi")]));

        // As 1.x saves it: with the sensors of the PC it was made on.
        var there = InOneOf1x(await SavedAsync(session));
        var fit = EditingSession.Fit(there, Pc());
        var group = Assert.Single(Tiles(fit.Json), tile => tile.Kind == "group").Group!;

        Assert.Equal("role:cpu-loads", group.Readings.Key);
        Assert.Equal([("role:cpu-loads/1", "P C1 T1", true), ("role:cpu-loads/2", "P C1 T2", false), ("role:cpu-loads/3", "Effi", true)], group.Members.Select(member => (member.Key, member.Label, member.Shown)));
        Assert.Equal([new("Intel Core i9", "Intel Core i5-13600K", null)], fit.Import.Devices);
        Assert.Empty(fit.Import.Missing);

        // The file is the same on every PC, with every tile where it was.
        Assert.Equal(fit.Json, EditingSession.Fit(there, Pc(eCores: 16)).Json);
        Assert.Same(fit.Json, EditingSession.Fit(fit.Json, Pc()).Json);
        Assert.Equal(Tiles(there).Select(tile => tile.Frame), Tiles(fit.Json).Select(tile => tile.Frame));

        // Where it is shown, a core has the name it was given if there is one of that number and type. The second is a P-core here.
        Assert.Equal(
            [("P C1 T1", true), ("P C1 T2", false), ("P C2 T1", true), ("P C2 T2", true), ("E C3", true), ("E C4", true)],
            Group(Tiles(EditingSession.LayOut(fit.Json, Pc().Sensors)), "role:cpu-loads").Tile.Group!.Members.Select(member => (member.Label, member.Shown)));

        // One that hides a type of core beside the one it shows is a group of that one.
        session = (await Editor.GetAsync(session.Id)).Value!;
        session = await EditAsync(session, new OverlayEditOperation(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(2, Shown: false)]));
        group = Assert.Single(Tiles(EditingSession.Fit(InOneOf1x(await SavedAsync(session)), Pc()).Json), tile => tile.Kind == "group").Group!;
        Assert.Equal([("role:cpu-loads|P/1", true), ("role:cpu-loads|P/2", false)], group.Members.Select(member => (member.Key, member.Shown)));

        static string InOneOf1x(string json) => json
            .Replace("role:cpu-loads/1", "sensor:Intel%20Core%20i9%2Fload%2FCore%20%231%20P%20Thread%20%231", StringComparison.Ordinal)
            .Replace("role:cpu-loads/2", "sensor:Intel%20Core%20i9%2Fload%2FCore%20%231%20P%20Thread%20%232", StringComparison.Ordinal)
            .Replace("role:cpu-loads/3", "sensor:Intel%20Core%20i9%2Fload%2FCore%20%232%20E", StringComparison.Ordinal)
            .Replace("role:cpu-loads", "device:Cpu%2FIntel%20Core%20i9|device:Cpu%2FIntel%20Core%20i9/cpu-loads|%", StringComparison.Ordinal);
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
