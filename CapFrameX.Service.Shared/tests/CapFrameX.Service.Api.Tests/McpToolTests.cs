using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.Service.Shared.Tests.Power;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>The MCP tools of a host that has everything: captures, sensors, a power measurement device and the overlay.</summary>
public sealed class McpToolTests : IAsyncLifetime
{
    private const int Game = 4242;

    private readonly CaptureApiFactory _factory;
    private PlayedMeter? _meter;
    private McpCaller? _client;

    public McpToolTests() => _factory = new CaptureApiFactory
    {
        Overlay = true,
        OverlayBackend = new OverlayEndpointTests.SilentOverlayBackend(),
        PreviewRenderer = new OverlayEndpointTests.ScriptedPreviewRenderer(),
        Telemetry = new CountingTelemetrySource(),
        PowerMeter = time => _meter = new PlayedMeter(time),
    };

    private McpCaller Client => _client!;

    public async Task InitializeAsync()
    {
        await _factory.InitializeAsync();
        using var window = _factory.CreateCaller();
        _client = McpCaller.With(_factory.CreateCaller(token: null), await McpCaller.EnableAsync(window));
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Every_tool_is_described_for_this_service()
    {
        if (!OverlayEditorExtensions.IsBuiltIn)
        {
            return;
        }

        var tools = (await Client.AskAsync("tools/list"))["result"]!["tools"]!.AsArray();
        var names = tools.Select(tool => tool!["name"]!.GetValue<string>()).ToHashSet();

        Assert.Superset(
            new HashSet<string> { "cfx_start_capture", "cfx_get_live_sensor_snapshot", "cfx_start_pmd", "cfx_get_config", "cfx_diagnose_general", "cfx_edit_tile_profile", "cfx_set_record_comment" },
            names);
        Assert.DoesNotContain("cfx_open_tile_editor", names);

        // What a tool lets an assistant do is asked and answered before it is there (route review).
        var review = Regex.Matches(RouteReviewTests.Review, @"^\| ((?:`cfx_[a-z_]+`(?:, )?)+) \|", RegexOptions.Multiline).SelectMany(row => row.Groups[1].Value.Split(", ")).Select(name => name.Trim('`')).ToArray();
        Assert.Equal(review.Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));

        var guide = (await Client.UseAsync("cfx_get_tile_design_guide")).Content[0]!["text"]!.GetValue<string>();

        foreach (var text in tools.Select(tool => tool!.ToJsonString()).Append(guide))
        {
            // No tool that is not there, and nothing that is 1.9's alone.
            Assert.Empty(Regex.Matches(text, "cfx_[a-z_]+").Select(match => match.Value).Where(name => !names.Contains(name)));
            Assert.All(["AppSettings", "file path", "absolute path", "Analysis tab", "classic", "HookFree", "openInEditor"], word => Assert.DoesNotContain(word, text));
        }

        Assert.Contains("cfx_set_config {\"overlay\"", guide);
    }

    [Fact]
    public async Task A_game_is_found_captured_for_a_time_and_its_record_read()
    {
        Assert.Contains("draws no frames", await Client.RefusedAsync("cfx_start_capture", new { processName = "Game.exe" }));
        _factory.Source.Processes.Add(new PresentingProcess(Game, "Game", "DXGI"));

        var listed = (await Client.CallAsync("cfx_list_processes"))["processes"]!.AsArray();
        Assert.Equal((Game, "DXGI"), (listed.Single()!["pid"]!.GetValue<int>(), listed.Single()!["graphicsApi"]!.GetValue<string>()));
        var capture = _factory.Services.GetRequiredService<CaptureOrchestrator>();
        await Until(() => capture.Status.State == CaptureStates.Armed && _factory.Source.IsSubscribed(Game));

        var started = await Client.CallAsync("cfx_start_capture", new { processName = "game.exe", captureSeconds = 2, comment = "by the assistant" });
        Assert.Contains("\"started\":true", started.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(CaptureStates.Capturing, (await Client.CallAsync("cfx_get_capture_status"))["status"]!["state"]!.GetValue<string>());
        Assert.NotEmpty(await Client.RefusedAsync("cfx_start_capture", new { processName = "Game" }));

        // The user's own time for a capture is another one and stays.
        Assert.Equal(20, (await Client.CallAsync("cfx_get_config", new { section = "capture" }))["captureTimeSeconds"]!.GetValue<double>());

        var waiting = Client.CallAsync("cfx_wait_for_capture_completion", new { timeoutSec = 30 });
        _factory.Source.Present(Game, 10, TimeSpan.FromSeconds(6));
        var done = await waiting;
        Assert.False(done["timedOut"]!.GetValue<bool>(), done.ToJsonString());
        var id = done["recordId"]!.GetValue<string>();

        var record = await Client.CallAsync("cfx_get_record", new { id });
        Assert.Contains("by the assistant", record.ToJsonString());
        Assert.Contains("""{"metric":"Average","value":100.0,""", (await Client.CallAsync("cfx_get_metrics", new { id })).ToJsonString());
        Assert.NotEmpty((await Client.CallAsync("cfx_get_capture_timeline", new { sinceMinutes = 60_000_0 }))["events"]!.AsArray());
        Assert.NotEmpty(await Client.RefusedAsync("cfx_stop_capture"));
    }

    [Fact]
    public async Task The_settings_are_read_and_changed_but_not_where_captures_lie_nor_who_gets_in()
    {
        var all = await Client.CallAsync("cfx_get_config");
        Assert.NotNull(all["capture"]);
        Assert.Null(all["mcp"]);

        var changed = await Client.CallAsync("cfx_set_config", new { changes = """{"capture":{"captureTimeSeconds":33}}""" });
        Assert.Equal(33, changed["capture"]!["captureTimeSeconds"]!.GetValue<double>());
        Assert.Single(changed.AsObject());

        // As the object it is, too; some clients send its text.
        changed = await Client.CallAsync("cfx_set_config", new { changes = new { capture = new { captureTimeSeconds = 33 }, overlay = new { anchor = "topRight" } } });
        Assert.Equal(("topRight", 2), (changed["overlay"]!["anchor"]!.GetValue<string>(), changed.AsObject().Count));

        foreach (var refused in new[] { """{"mcp":{"renewToken":true}}""", """{"paths":{"captureDirectory":"C:\\"}}""", """{"capture":{"captureTimeSeconds":-5}}""", "{", "[]", """{"nothing":{}}""" })
        {
            Assert.NotEmpty(await Client.RefusedAsync("cfx_set_config", new { changes = refused }));
        }

        Assert.Equal(33, (await Client.CallAsync("cfx_get_config", new { section = "Capture" }))["captureTimeSeconds"]!.GetValue<double>());
        Assert.Contains("There is no section", await Client.RefusedAsync("cfx_get_config", new { section = "mcp" }));
    }

    [Fact]
    public async Task Sensors_are_read_and_chosen_for_the_log()
    {
        Assert.Contains("42.5", (await Client.CallAsync("cfx_get_live_sensor_snapshot", new { filter = "GPU Core" })).ToJsonString());
        Assert.NotEmpty((await Client.CallAsync("cfx_list_sensor_sources")).ToJsonString());

        var chosen = await Client.CallAsync("cfx_set_logged_sensors", new { identifiers = new[] { "/gpu/0/fan/0", "/gpu/9/fan/0" } });
        Assert.Contains("/gpu/9/fan/0", chosen.AsObject().Single(property => property.Key.Equals("missing", StringComparison.OrdinalIgnoreCase)).Value!.ToJsonString());
        var logged = (await Client.CallAsync("cfx_get_logged_sensors")).ToJsonString();
        Assert.Matches("(?i)GPU Fan[^}]*(isSelected|logged|selected)[^}]*true", logged);

        Assert.Contains("GeForce", (await Client.CallAsync("cfx_diagnose_general")).ToJsonString() + (await Client.CallAsync("cfx_get_live_sensor_snapshot")).ToJsonString());
        Assert.NotEmpty((await Client.CallAsync("cfx_get_current_system")).AsObject());
    }

    [Fact]
    public async Task A_power_measurement_device_is_started_read_and_stopped()
    {
        Assert.Contains("COM7", (await Client.CallAsync("cfx_get_pmd_status")).ToJsonString());
        Assert.Contains("COM9", await Client.RefusedAsync("cfx_start_pmd", new { device = "played", port = "COM9" }));

        await Client.CallAsync("cfx_start_pmd", new { device = "played", port = "COM7" });
        _meter!.Measure(TimeSpan.FromSeconds(1), _ => (300, 120));
        var status = await Client.CallAsync("cfx_get_pmd_status");
        Assert.Equal(300, status["readings"]!["gpu"]!["now"]!.GetValue<double>());

        Assert.Null((await Client.CallAsync("cfx_stop_pmd"))["readings"]);
    }

    [Fact]
    public async Task An_overlay_design_is_written_drawn_edited_shown_and_deleted()
    {
        if (!OverlayEditorExtensions.IsBuiltIn)
        {
            return;
        }

        object document = new
        {
            layout = "canvas",
            width = 320,
            tiles = new object[]
            {
                new { kind = "metric", key = "fps", label = "FPS", valueSize = 36 },
                new { kind = "gauge", key = "gpuTemp", label = "GPU", unit = "°C" },
                new { kind = "chart", key = "frametimes", columnSpan = 2, frameHeight = 120 },
            },
        };

        var made = await Client.CallAsync("cfx_create_tile_profile", new { name = "Mine", document, activate = true });
        var id = made["profile"]!["id"]!.GetValue<string>();
        Assert.Equal(("Mine", "canvas", 3), (made["profile"]!["name"]!.GetValue<string>(), made["profile"]!["layout"]!.GetValue<string>(), made["profile"]!["tileCount"]!.GetValue<int>()));
        Assert.True(made["activated"]!.GetValue<bool>());
        Assert.Contains("already a profile", await Client.RefusedAsync("cfx_create_tile_profile", new { name = "mine", document }), StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(await Client.RefusedAsync("cfx_create_tile_profile", new { name = "Broken", document = new { layout = "canvas", tiles = new[] { new { kind = "unheard" } } } }));

        // The window has the same one, and it fits every PC: the temperature is the one of the graphics card, whichever that is.
        using var window = _factory.CreateCaller();
        var kept = await window.GetStringAsync($"/api/overlay/profiles/{id}");
        Assert.Contains("gpuTemp", kept);
        Assert.DoesNotContain("/gpu/0/temperature", kept);
        Assert.Contains($"\"profileId\":\"{id}\"", await window.GetStringAsync("/api/overlay/state"));

        var (drawn, refused) = await Client.UseAsync("cfx_render_tile_profile", new { profile = "mine" });
        Assert.False(refused, drawn.ToJsonString());
        Assert.Equal(("image", "image/png"), (drawn[0]!["type"]!.GetValue<string>(), drawn[0]!["mimeType"]!.GetValue<string>()));
        Assert.Equal(OverlayEndpointTests.ScriptedPreviewRenderer.Png, Convert.FromBase64String(drawn[0]!["data"]!.GetValue<string>()));

        var edited = await Client.CallAsync("cfx_edit_tile_profile", new
        {
            profile = id,
            operations = new object[]
            {
                new { op = "updateTile", path = "0", values = new { valueSize = 40, color = "#FFB000FF" } },
                new { op = "addTile", tile = new { kind = "metric", key = "nothingHere", label = "?" } },
            },
        });
        Assert.Equal(4, edited["profile"]!["tileCount"]!.GetValue<int>());
        Assert.Contains("nothingHere", edited["warnings"]!.ToJsonString());
        var whole = await Client.CallAsync("cfx_get_tile_profile", new { profile = id });
        Assert.Contains("\"valueSize\":40", whole.ToJsonString());

        // All of the operations or none.
        Assert.NotEmpty(await Client.RefusedAsync("cfx_edit_tile_profile", new { profile = id, operations = new object[] { new { op = "removeTile", path = "0" }, new { op = "removeTile", path = "9" } } }));
        Assert.Equal(whole.ToJsonString(), (await Client.CallAsync("cfx_get_tile_profile", new { profile = id })).ToJsonString());

        // A document that was read can be written back, and changes nothing but what it says.
        var tiles = whole["document"]!["tiles"]!.AsArray();
        tiles.RemoveAt(3);
        Assert.Equal(3, (await Client.CallAsync("cfx_update_tile_profile", new { profile = id, document = whole["document"] }))["profile"]!["tileCount"]!.GetValue<int>());

        Assert.Equal("Yours", (await Client.CallAsync("cfx_rename_tile_profile", new { profile = id, name = "Yours" })).AsObject().First(property => property.Key is "name" or "profile").Value is { } renamed
            ? renamed is System.Text.Json.Nodes.JsonObject ? renamed["name"]!.GetValue<string>() : renamed.GetValue<string>() : null);
        Assert.Equal(id, (await Client.CallAsync("cfx_list_tile_profiles"))["activeProfileId"]!.GetValue<string>());
        Assert.Null((await Client.CallAsync("cfx_deactivate_tile_profile"))["activeProfileId"]);
        Assert.Empty((await Client.CallAsync("cfx_delete_tile_profile", new { profile = "yours" }))["profiles"]!.AsArray());
        Assert.Contains("There is no tile profile", await Client.RefusedAsync("cfx_get_tile_profile", new { profile = id }));
    }

    [Fact]
    public async Task A_design_comes_from_a_template_a_copy_or_a_file_and_an_open_one_is_left_to_the_user()
    {
        if (!OverlayEditorExtensions.IsBuiltIn)
        {
            return;
        }

        var template = (await Client.CallAsync("cfx_list_tile_templates"))["templates"]!.AsArray()[0]!["id"]!.GetValue<string>();
        var first = await Client.CallAsync("cfx_create_tile_profile", new { name = "First", templateId = template });
        var id = first["profile"]!["id"]!.GetValue<string>();
        await Client.CallAsync("cfx_create_tile_profile", new { name = "Second", copyFromProfile = "First" });
        Assert.Contains("There is no template", await Client.RefusedAsync("cfx_create_tile_profile", new { name = "Third", templateId = "unheard" }));

        // What the window exports, taken in again.
        using var window = _factory.CreateCaller();
        var design = System.Text.Json.Nodes.JsonNode.Parse(await window.GetStringAsync($"/api/overlay/profiles/{id}"))!["design"]!;
        var imported = await Client.CallAsync("cfx_import_tile_profile", new { design, name = "Third" });
        Assert.Equal("Third", imported["profile"]!["name"]!.GetValue<string>());
        Assert.NotEmpty(await Client.RefusedAsync("cfx_import_tile_profile", new { design = new { tiles = Array.Empty<object>() }, name = "Fourth" }));

        // The user edits it in the window and has not saved.
        using var opened = await window.PostAsJsonAsync("/api/overlay/editor", new { profileId = id });
        opened.EnsureSuccessStatusCode();
        var editor = System.Text.Json.Nodes.JsonNode.Parse(await opened.Content.ReadAsStringAsync())!;
        using var changed = await window.PostAsJsonAsync($"/api/overlay/editor/{editor["id"]!.GetValue<string>()}/edit", new { revision = editor["revision"]!.GetValue<int>(), operations = new[] { new { op = "duplicateTile", path = "0" } } });
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());

        object operations = new[] { new { op = "duplicateTile", path = "0" } };
        Assert.Contains("not saved", await Client.RefusedAsync("cfx_edit_tile_profile", new { profile = id, operations }));
        Assert.Contains("not saved", await Client.RefusedAsync("cfx_delete_tile_profile", new { profile = id }));
        await Client.CallAsync("cfx_edit_tile_profile", new { profile = "Second", operations });
        Assert.True((await Client.CallAsync("cfx_list_tile_profiles"))["editorHasUnsavedChanges"]!.GetValue<bool>());
    }

    [Fact]
    public async Task The_readings_are_listed_by_what_they_mean_first()
    {
        if (!OverlayEditorExtensions.IsBuiltIn)
        {
            return;
        }

        var found = await Client.CallAsync("cfx_list_tile_sources", new { search = "gpu", limit = 50 });
        var keys = found["sources"]!.AsArray().Select(source => source!["key"]!.GetValue<string>()).ToList();

        Assert.Contains("gpuTemp", keys);
        var sensor = keys.FindIndex(key => key.StartsWith("sensor:", StringComparison.Ordinal));
        Assert.True(sensor > keys.IndexOf("gpuTemp"), string.Join(", ", keys));
    }

    [Fact]
    public async Task A_family_of_readings_keeps_the_name_every_PC_knows()
    {
        if (!OverlayEditorExtensions.IsBuiltIn)
        {
            return;
        }

        var factory = new CaptureApiFactory { Overlay = true, Telemetry = new HybridProcessor() };
        await factory.InitializeAsync();

        try
        {
            using var window = factory.CreateCaller();
            using var client = McpCaller.With(factory.CreateCaller(token: null), await McpCaller.EnableAsync(window));
            var listed = await client.CallAsync("cfx_list_tile_sources", new { limit = 1000 });
            var family = Assert.Single(listed["groups"]!.AsArray())!;
            var key = family["key"]!.GetValue<string>();
            Assert.Equal("role:cpu-loads", key);
            Assert.Equal(["P", "E"], family["coreTypes"]!.AsArray().Select(type => type!.GetValue<string>()));
            Assert.Equal(4, listed["sources"]!.AsArray().Count(source => source!["key"]!.GetValue<string>().StartsWith("role:", StringComparison.Ordinal)));

            var made = await client.CallAsync("cfx_create_tile_profile", new
            {
                name = "Cores",
                includeDocument = true,
                document = new { layout = "canvas", width = 400, tiles = new[] { new { kind = "group", groupKey = key }, new { kind = "group", groupKey = key + "|P" } } },
            });
            var tiles = made["document"]!["tiles"]!.AsArray();
            Assert.Equal([key, key + "|P"], tiles.Select(tile => tile!["groupKey"]!.GetValue<string>()));
            Assert.Equal([4, 2], tiles.Select(tile => tile!["groupMembers"]!.AsArray().Count));

            // The first P-core of every PC, and not its first core.
            Assert.Equal(key + "|P/1", tiles[1]!["groupMembers"]![0]!["key"]!.GetValue<string>());

            // Written back and edited, it is the same family.
            var id = made["profile"]!["id"]!.GetValue<string>();
            await client.CallAsync("cfx_update_tile_profile", new { profile = id, document = made["document"] });
            var edited = await client.CallAsync("cfx_edit_tile_profile", new { profile = id, includeDocument = true, operations = new[] { new { op = "addTile", tile = new { kind = "group", groupKey = key + "|E" } } } });
            Assert.Equal([key, key + "|P", key + "|E"], edited["document"]!["tiles"]!.AsArray().Select(tile => tile!["groupKey"]!.GetValue<string>()));
            Assert.DoesNotContain("matches no", edited["warnings"]?.ToJsonString() ?? string.Empty);

            // The command that changes the readings names the type beside the family.
            edited = await client.CallAsync("cfx_edit_tile_profile", new { profile = id, includeDocument = true, operations = new[] { new { op = "setGroupReadings", path = "0", groupKey = key, coreType = "E" } } });
            Assert.Equal((key + "|E", key + "|E/1"), (edited["document"]!["tiles"]![0]!["groupKey"]!.GetValue<string>(), edited["document"]!["tiles"]![0]!["groupMembers"]![0]!["key"]!.GetValue<string>()));

            var kept = await window.GetStringAsync($"/api/overlay/profiles/{id}");
            Assert.DoesNotContain("|%", kept);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    /// <summary>Two fast cores and two efficient ones.</summary>
    private sealed class HybridProcessor : ITelemetrySource
    {
        private static readonly SensorDescriptor[] Sensors = [.. Enumerable.Range(0, 4).Select(core => new SensorDescriptor(
            $"/cpu/0/load/{core}", $"Core #{core + 1} {(core < 2 ? "P" : "E")} Thread #1", "Core Ultra 9 285K", "%")
        {
            HardwareId = "/cpu/0", HardwareKind = SensorHardwareKinds.Cpu, Type = "load", Topology = new CpuTopology(core < 2 ? "P" : "E", core + 1, 1),
        })];

        public PlatformAvailability Availability => PlatformAvailability.Available;

        public PlatformAvailability LowLevelAvailability => Availability;

        public string? Description => null;

        public ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<SensorDescriptor>>(Sensors);

        public ValueTask<IReadOnlyList<SensorSample>> ReadAsync(IReadOnlyCollection<string> sensorIds, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<SensorSample>>([.. sensorIds.Select(id => new SensorSample(id, 50, DateTimeOffset.UtcNow))]);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the condition never held");
            await Task.Delay(5);
        }
    }
}
