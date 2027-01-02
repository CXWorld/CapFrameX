using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.OverlayEditor;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Tests;

/// <summary>The overlay's routes, as a host with an overlay and one without serve them.</summary>
public sealed class OverlayEndpointTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<CaptureApiFactory> HostAsync(IOverlayBackend? backend = null, bool withOverlay = true)
    {
        var factory = new CaptureApiFactory { Overlay = withOverlay, OverlayBackend = backend };
        await factory.InitializeAsync();

        return factory;
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, object request) => client.PostAsJsonAsync("/api/overlay/active", request, Json);

    [Fact]
    public async Task A_shipped_design_is_listed_applied_hidden_and_ended()
    {
        var backend = new SilentOverlayBackend();
        var factory = await HostAsync(backend);

        try
        {
            using var client = factory.CreateCaller();

            var presets = await client.GetFromJsonAsync<OverlayPresetsResponse>("/api/overlay/presets", Json);
            Assert.Contains(presets!.Presets, preset => preset is { Id: "Capture-Session", Name: "Capture Session" });
            Assert.Equal(OverlayStates.Off, (await client.GetFromJsonAsync<OverlayStateDto>("/api/overlay/state", Json))!.State);

            var applied = await Post(client, new { profileId = "Capture-Session" });
            Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
            var state = await applied.Content.ReadFromJsonAsync<OverlayStateDto>(Json);
            Assert.Equal(("Capture-Session", true, OverlayStates.Waiting), (state!.ProfileId, state.Visible, state.State));
            Assert.NotNull(backend.Template);

            state = await (await Post(client, new { visible = false })).Content.ReadFromJsonAsync<OverlayStateDto>(Json);
            Assert.Equal(("Capture-Session", false, OverlayStates.Hidden), (state!.ProfileId, state.Visible, state.State));

            state = await (await Post(client, new { profileId = "" })).Content.ReadFromJsonAsync<OverlayStateDto>(Json);
            Assert.Equal((null, OverlayStates.Off), (state!.ProfileId, state.State));
            Assert.Null(backend.Template);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_profile_is_made_from_a_shipped_design_shown_changed_and_deleted()
    {
        var backend = new SilentOverlayBackend();
        var factory = await HostAsync(backend);

        try
        {
            using var client = factory.CreateCaller();
            const string route = "/api/overlay/profiles";

            Assert.Empty((await client.GetFromJsonAsync<OverlayProfilesResponse>(route, Json))!.Profiles);

            var created = await client.PostAsJsonAsync(route, new { name = "My session", copyOf = "Capture-Session" }, Json);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.EndsWith(route + "/My-session", created.Headers.Location!.AbsolutePath, StringComparison.Ordinal);

            var profile = await client.GetFromJsonAsync<OverlayProfileDto>(route + "/My-session", Json);
            Assert.Equal(("My-session", "My session"), (profile!.Id, profile.Name));
            Assert.Equal("My session", profile.Design.GetProperty("name").GetString());

            Assert.Equal(HttpStatusCode.OK, (await Post(client, new { profileId = "My-session" })).StatusCode);

            // What a client read it can send back, changed.
            var changed = await client.PatchAsJsonAsync(
                route + "/My-session",
                new { name = "Yours", design = Design("metric/OnlineAverage"), expectedRevision = profile.Revision },
                Json);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.Contains("metric/OnlineAverage", backend.Template);
            Assert.Equal("Yours", (await client.GetFromJsonAsync<OverlayStateDto>("/api/overlay/state", Json))!.ProfileName);

            var late = await client.PatchAsJsonAsync(route + "/My-session", new { name = "Late", expectedRevision = profile.Revision }, Json);
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(route + "/My-session")).StatusCode);
            Assert.Null(backend.Template);
            Assert.Equal(OverlayStates.Off, (await client.GetFromJsonAsync<OverlayStateDto>("/api/overlay/state", Json))!.State);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(route + "/My-session")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(route + "/My-session")).StatusCode);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task What_cannot_be_a_profile_is_refused_with_the_reason()
    {
        var factory = await HostAsync(new SilentOverlayBackend());

        try
        {
            using var client = factory.CreateCaller();
            const string route = "/api/overlay/profiles";

            (object Request, HttpStatusCode Answer)[] requests =
            [
                (new { }, HttpStatusCode.BadRequest),
                (new { name = "x", design = (object?)null }, HttpStatusCode.BadRequest),
                (new { name = "x", design = new { } }, HttpStatusCode.BadRequest),
                (new { name = "a/b", design = Design("fps") }, HttpStatusCode.BadRequest),
                (new { name = "x", copyOf = "nothing" }, HttpStatusCode.NotFound),
                (new { name = "x", design = Design("fps") }, HttpStatusCode.Created),
                (new { name = "X", design = Design("fps") }, HttpStatusCode.Conflict),
            ];

            foreach (var (request, answer) in requests)
            {
                var response = await client.PostAsJsonAsync(route, request, Json);

                Assert.True(answer == response.StatusCode, $"{JsonSerializer.Serialize(request)}: {response.StatusCode}");
                Assert.True(response.IsSuccessStatusCode
                    || (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString() is { Length: > 10 });
            }

            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(route + "/..%2FOverlaySelection")).StatusCode);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("Capture-Session", true)]
    [InlineData("gone", false)]
    public async Task The_service_starts_with_the_overlay_it_ended_with(string last, bool shown)
    {
        var backend = new SilentOverlayBackend();
        var factory = new CaptureApiFactory { Overlay = true, OverlayBackend = backend, LastOverlay = last };
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateCaller();

            for (var attempt = 0; attempt < 100 && shown && backend.Template is null; attempt++)
            {
                await Task.Delay(50);
            }

            Assert.Equal(shown, backend.Template is not null);

            var state = await client.GetFromJsonAsync<OverlayStateDto>("/api/overlay/state", Json);
            Assert.Equal(shown ? last : null, state!.ProfileId);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    /// <summary>The profiles are files of the user's, whatever this machine can show.</summary>
    [Fact]
    public async Task A_host_that_cannot_show_an_overlay_keeps_profiles_all_the_same()
    {
        var factory = await HostAsync();

        try
        {
            using var client = factory.CreateCaller();

            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/overlay/profiles", new { design = Design("fps") }, Json)).StatusCode);
            Assert.Single((await client.GetFromJsonAsync<OverlayProfilesResponse>("/api/overlay/profiles", Json))!.Profiles);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(client, new { profileId = "Mine" })).StatusCode);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    private static object Design(string key) =>
        new { version = 1, name = "Mine", root = new { type = "panel", children = new[] { new { type = "metric", key } } } };

    [Fact]
    public async Task An_unknown_design_is_not_found()
    {
        var factory = await HostAsync(new SilentOverlayBackend());

        try
        {
            using var client = factory.CreateCaller();

            Assert.Equal(HttpStatusCode.NotFound, (await Post(client, new { profileId = "nothing" })).StatusCode);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_without_an_overlay_says_so_and_refuses(bool registered)
    {
        var factory = await HostAsync(withOverlay: registered);

        try
        {
            using var client = factory.CreateCaller();

            var state = await client.GetFromJsonAsync<OverlayStateDto>("/api/overlay/state", Json);
            Assert.False(state!.Available);
            Assert.NotNull(state.UnavailableReason);

            var refused = await Post(client, new { profileId = "Capture-Session" });
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(state.UnavailableReason, await refused.Content.ReadAsStringAsync());

            var capabilities = await client.GetFromJsonAsync<JsonElement>("/api/capabilities", Json);
            var overlay = capabilities.GetProperty("capabilities").EnumerateArray()
                .Where(capability => capability.GetProperty("id").GetString() == CapabilityIds.Overlay)
                .ToList();

            Assert.Equal(registered ? 1 : 0, overlay.Count);
            Assert.All(overlay, capability => Assert.Equal(CapabilityStates.Unavailable, capability.GetProperty("state").GetString()));
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task The_overlay_is_the_callers_of_this_service_alone()
    {
        var factory = await HostAsync(new SilentOverlayBackend());

        try
        {
            using var stranger = factory.CreateCaller(token: null);

            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(stranger, new { profileId = "Capture-Session" })).StatusCode);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    /// <summary>An overlay that takes everything and reports nothing.</summary>
    [Fact]
    public async Task A_preview_is_a_picture_of_a_shipped_design_a_profile_or_an_open_one()
    {
        var renderer = new ScriptedPreviewRenderer();
        var factory = new CaptureApiFactory { Overlay = true, PreviewRenderer = renderer };
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateCaller();
            const string route = "/api/overlay/preview";

            // No overlay on this machine, and a preview all the same.
            Assert.False((await client.GetFromJsonAsync<OverlayStateDto>("/api/overlay/state", Json))!.Available);
            Assert.Equal(CapabilityStates.Available, await PreviewCapability(client));

            var picture = await client.PostAsJsonAsync(route, new { profileId = "Capture-Session" }, Json);
            Assert.Equal((HttpStatusCode.OK, "image/png"), (picture.StatusCode, picture.Content.Headers.ContentType!.MediaType));
            Assert.Equal(ScriptedPreviewRenderer.Png, await picture.Content.ReadAsByteArrayAsync());

            // The readings are sample ones, the frames their charts as well, and the template has nothing of the designer.
            var scene = renderer.Scene!;
            Assert.Equal((1d, null, null, 0, false), (scene.Zoom, scene.Width, scene.Height, scene.Margin, scene.Checkerboard));
            Assert.DoesNotContain("\"editor\"", scene.TemplateJson, StringComparison.Ordinal);
            Assert.NotEmpty(scene.Frames);
            using (var values = JsonDocument.Parse(scene.ValuesJson))
            {
                Assert.True(values.RootElement.GetProperty("fps").GetDouble() > 60);
                Assert.StartsWith("RH1", values.RootElement.GetProperty("runHistoryTable").GetString(), StringComparison.Ordinal);
            }

            // A design nobody saved, with what the caller knows better.
            var design = JsonDocument.Parse("""{"version":1,"root":{"type":"panel","children":[{"type":"metric","key":"fps"},{"type":"metric","key":"gpuTemp"},{"type":"metric","key":"cpuTemp"}]}}""").RootElement;
            picture = await client.PostAsJsonAsync(
                route,
                new
                {
                    design,
                    zoomPercent = 150,
                    width = 320,
                    height = 200,
                    margin = 8,
                    background = "checkerboard",
                    stress = true,
                    time = 4.5,
                    values = new Dictionary<string, object?> { ["fps"] = 12.5, ["gpuTemp"] = null, ["cpuTemp"] = "hot" },
                },
                Json);
            Assert.Equal(HttpStatusCode.OK, picture.StatusCode);
            scene = renderer.Scene!;
            Assert.Equal((1.5, 320, 200, 8, true), (scene.Zoom, scene.Width, scene.Height, scene.Margin, scene.Checkerboard));
            Assert.Equal("""{"cpuTemp":"hot","fps":12.5}""", scene.ValuesJson);

            // The system is the one the service runs on.
            design = JsonDocument.Parse("""{"version":1,"root":{"type":"panel","children":[{"type":"metric","key":"osVersion"}]}}""").RootElement;
            await client.PostAsJsonAsync(route, new { design }, Json);
            Assert.Equal("""{"osVersion":"Test OS 1.0"}""", renderer.Scene!.ValuesJson);

            // As RTSS gets it: rows of the same readings, without the pictures and without an edge of its own.
            await client.PostAsJsonAsync(route, new { profileId = "Performance-Strip", rows = true }, Json);
            scene = renderer.Scene!;
            Assert.DoesNotContain("\"image\"", scene.TemplateJson, StringComparison.Ordinal);
            Assert.DoesNotContain("fullWidth", scene.TemplateJson, StringComparison.Ordinal);
            Assert.Contains("\"fps1pctLow\"", scene.TemplateJson, StringComparison.Ordinal);
            Assert.Contains("\"fps1pctLow\"", scene.ValuesJson, StringComparison.Ordinal);
            foreach (var (rows, spans) in new[] { (true, false), (false, true) })
            {
                var strip = await (await client.PostAsJsonAsync(route + "/layout", new { profileId = "Performance-Strip", rows }, Json)).Content.ReadFromJsonAsync<OverlayPreviewLayoutDto>(Json);
                Assert.Equal((spans, spans ? "bottom" : null), (strip!.FullWidth, strip.Edge));
            }

            // Where the tiles lie, for the same request.
            var layout = await (await client.PostAsJsonAsync(route + "/layout", new { design }, Json)).Content.ReadFromJsonAsync<OverlayPreviewLayoutDto>(Json);
            Assert.Equal((40, 30, 1d), (layout!.Width, layout.Height, layout.Scale));
            Assert.Equal(new OverlayPreviewBoundsDto(1, 2, 3, 4), Assert.Single(layout.Tiles));
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    /// <summary>A design of another PC: what fitting it comes to, and the fitted one or the file as it is.</summary>
    [Fact]
    public async Task A_design_of_another_PC_is_looked_at_and_imported_fitted_or_as_it_is()
    {
        var factory = new CaptureApiFactory { Overlay = true, Telemetry = new OneCard() };
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateCaller();
            const string foreign = "sensor:NVIDIA%20GeForce%20RTX%205090%2Fload%2FGPU%20Core";

            // As 1.x's designer saves it; without its editor this service cannot fit anything and imports the file.
            var fits = OverlayEditorExtensions.IsBuiltIn;
            var begun = await (await client.PostAsJsonAsync("/api/overlay/profiles", new { name = "Template", copyOf = "Performance-Strip" }, Json)).Content.ReadFromJsonAsync<OverlayProfileDto>(Json);
            var design = JsonDocument.Parse(begun!.Design.GetRawText().Replace("\"fps1pctLow\"", $"\"{foreign}\"", StringComparison.Ordinal)).RootElement;

            var looked = await (await client.PostAsJsonAsync("/api/overlay/import", new { design }, Json)).Content.ReadFromJsonAsync<OverlayImportDto>(Json);
            Assert.Equal(("Template", fits), (looked!.Name, looked.Changed));
            Assert.Equal(fits ? [new("NVIDIA GeForce RTX 5090", "Arc B580", null)] : Array.Empty<OverlayImportDeviceDto>(), looked.Devices);

            var fitted = await (await client.PostAsJsonAsync("/api/overlay/profiles", new { design, fit = true }, Json)).Content.ReadFromJsonAsync<OverlayProfileDto>(Json);
            Assert.Equal(fits, !fitted!.Design.GetRawText().Contains(foreign, StringComparison.Ordinal));

            var kept = await (await client.PostAsJsonAsync("/api/overlay/profiles", new { design }, Json)).Content.ReadFromJsonAsync<OverlayProfileDto>(Json);
            Assert.Contains(foreign, kept!.Design.GetRawText(), StringComparison.Ordinal);

            // A design the editor does not open is imported as before, and what is none says so.
            looked = await (await client.PostAsJsonAsync("/api/overlay/import", new { design = Design("fps") }, Json)).Content.ReadFromJsonAsync<OverlayImportDto>(Json);
            Assert.False(looked!.Changed);
            var refused = await client.PostAsJsonAsync("/api/overlay/import", new { design = new { } }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.NotEmpty((await refused.Content.ReadFromJsonAsync<ProblemDetails>(Json))!.Detail!);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    /// <summary>A design says "the E-cores". How many there are is up to the PC that shows it, and no file is changed for that.</summary>
    [Fact]
    public async Task A_shipped_design_is_shown_with_the_cores_of_this_PC_and_handed_on_as_it_is()
    {
        var renderer = new ScriptedPreviewRenderer();
        var factory = new CaptureApiFactory { Overlay = true, PreviewRenderer = renderer, Telemetry = new OneCard() };
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateCaller();
            var last = OverlayEditorExtensions.IsBuiltIn ? 3 : 16;
            var copy = await (await client.PostAsJsonAsync("/api/overlay/profiles", new { name = "Cores", copyOf = "RTX-50-Core-Ultra-FUSION-ARL" }, Json)).Content.ReadFromJsonAsync<OverlayProfileDto>(Json);

            foreach (var profileId in (string[])["RTX-50-Core-Ultra-FUSION-ARL", copy!.Id])
            {
                Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/overlay/preview", new { profileId }, Json)).StatusCode);
                Assert.Contains($"\"role:cpu-loads|E/{last}\"", renderer.Scene!.TemplateJson, StringComparison.Ordinal);
                Assert.DoesNotContain($"\"role:cpu-loads|E/{last + 1}\"", renderer.Scene!.TemplateJson, StringComparison.Ordinal);
            }

            var design = (await client.GetFromJsonAsync<OverlayProfileDto>($"/api/overlay/profiles/{copy!.Id}", Json))!.Design;
            Assert.Contains("\"role:cpu-loads|E/16\"", design.GetRawText(), StringComparison.Ordinal);

            var looked = await (await client.PostAsJsonAsync("/api/overlay/import", new { design }, Json)).Content.ReadFromJsonAsync<OverlayImportDto>(Json);
            Assert.False(looked!.Changed);
            Assert.Empty(looked.Devices);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_live_preview_shows_what_this_PC_reads_and_names_the_game()
    {
        var renderer = new ScriptedPreviewRenderer();
        var factory = new CaptureApiFactory { Overlay = true, PreviewRenderer = renderer, Telemetry = new OneCard() };
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateCaller();
            using var design = JsonDocument.Parse("""{"version":1,"root":{"type":"panel","children":[{"type":"metric","key":"gpuLoad"},{"type":"metric","key":"fps"}]}}""");
            var request = new { design = design.RootElement, live = true };
            HttpResponseMessage? picture = null;

            // The hardware is looked for with the first question, which does not wait for it.
            for (var attempt = 0; attempt < 200 && renderer.Scene?.ValuesJson != """{"gpuLoad":57}"""; attempt++)
            {
                picture = await client.PostAsJsonAsync("/api/overlay/preview", request, Json);
                Assert.Equal(HttpStatusCode.OK, picture.StatusCode);
                await Task.Delay(10);
            }

            // Without a game there is no frame rate, and nobody invents one.
            Assert.Equal("""{"gpuLoad":57}""", renderer.Scene!.ValuesJson);
            Assert.Empty(renderer.Scene.Frames);
            Assert.Equal([""], picture!.Headers.GetValues(OverlayPreviewHeaders.Game));

            // The page is of another origin, whose script a browser shows such a header only if it is named.
            using var asked = new HttpRequestMessage(HttpMethod.Post, "/api/overlay/preview") { Content = JsonContent.Create(request, options: Json) };
            asked.Headers.Add("Origin", "http://localhost:4200");
            picture = await client.SendAsync(asked);
            Assert.Contains(OverlayPreviewHeaders.Game, Assert.Single(picture.Headers.GetValues("Access-Control-Expose-Headers")).Split(','));

            picture = await client.PostAsJsonAsync("/api/overlay/preview", new { design = design.RootElement }, Json);
            Assert.False(picture.Headers.Contains(OverlayPreviewHeaders.Game));
            Assert.NotEmpty(renderer.Scene.Frames);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    /// <summary>A PC whose graphics card has one sensor.</summary>
    private sealed class OneCard : ITelemetrySource
    {
        public PlatformAvailability Availability => PlatformAvailability.Available;

        public PlatformAvailability LowLevelAvailability => PlatformAvailability.Available;

        public string? Description => "One card";

        public ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<SensorDescriptor>>(
            [
                new SensorDescriptor("/gpu/load", "GPU Core", "Arc B580", "%") { HardwareKind = "gpu", Type = "load" },
                .. ((string[])["Core #1 P", "Core #2 P", "Core #3 E", "Core #4 E", "Core #5 E"]).Select((core, index) =>
                    new SensorDescriptor($"/cpu/{index}", core, "Core i3", "%") { HardwareKind = "cpu", Type = "load" }),
            ]);

        public ValueTask<IReadOnlyList<SensorSample>> ReadAsync(IReadOnlyCollection<string> sensorIds, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<SensorSample>>([.. sensorIds.Select(id => new SensorSample(id, 57, DateTimeOffset.UtcNow))]);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>The way of a design through the editor; the rules are tested where they are.</summary>
    [Fact]
    public async Task A_design_is_edited_previewed_and_saved()
    {
        const string route = "/api/overlay/editor";
        var renderer = new ScriptedPreviewRenderer();
        var factory = new CaptureApiFactory { Overlay = true, PreviewRenderer = renderer };
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateCaller();
            var editor = await Capability(client, CapabilityIds.OverlayEditor);
            var profile = (await (await client.PostAsJsonAsync("/api/overlay/profiles", new { copyOf = "Capture-Session", name = "Mine" }, Json)).Content.ReadFromJsonAsync<OverlayProfileDto>(Json))!;
            var opened = await client.PostAsJsonAsync(route, new { profileId = profile.Id }, Json);

            if (!OverlayEditorExtensions.IsBuiltIn)
            {
                Assert.Equal(CapabilityStates.Unavailable, editor);
                Assert.Equal(HttpStatusCode.Conflict, opened.StatusCode);

                return;
            }

            Assert.Equal(CapabilityStates.Available, editor);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(route, new { profileId = "Capture-Session" }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(route, new { profileId = "nobody" }, Json)).StatusCode);

            var session = (await opened.Content.ReadFromJsonAsync<OverlayEditorDto>(Json))!;
            var frame = session.Tiles[0].Frame;
            var landing = (await (await client.PostAsJsonAsync($"{route}/{session.Id}/snap", new { path = "0", gesture = "move", frame = frame with { Y = frame.Y + 3 } }, Json)).Content.ReadFromJsonAsync<OverlaySnapDto>(Json))!;
            var edit = new { revision = session.Revision, operations = new object[] { new { op = "placeTile", path = "0", frame = landing.Frame with { X = 24 } }, new { op = "updateTile", path = "0/1", values = new { label = "Moved" } } } };
            var edited = (await (await client.PostAsJsonAsync($"{route}/{session.Id}/edit", edit, Json)).Content.ReadFromJsonAsync<OverlayEditorDto>(Json))!;
            Assert.Equal((24d, "Moved", true), (edited.Tiles[0].Frame.X, edited.Tiles[0].Children[1].Fields.GetProperty("label").GetString(), edited.Dirty));

            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{route}/{session.Id}/edit", edit, Json)).StatusCode);
            var refused = await client.PostAsJsonAsync($"{route}/{session.Id}/edit", new { revision = edited.Revision, operations = new[] { new { op = "removeTile", path = "99" } } }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Contains("no tile", (await refused.Content.ReadFromJsonAsync<ProblemDetails>(Json))!.Detail, StringComparison.Ordinal);

            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/overlay/preview", new { editorId = session.Id }, Json)).StatusCode);
            Assert.DoesNotContain("\"editor\"", renderer.Scene!.TemplateJson, StringComparison.Ordinal);

            var undone = (await (await client.PostAsJsonAsync($"{route}/{session.Id}/undo", new { revision = edited.Revision }, Json)).Content.ReadFromJsonAsync<OverlayEditorDto>(Json))!;
            Assert.Equal((frame.X, false, true), (undone.Tiles[0].Frame.X, undone.Dirty, undone.CanRedo));
            var again = (await (await client.PostAsJsonAsync($"{route}/{session.Id}/redo", new { revision = undone.Revision }, Json)).Content.ReadFromJsonAsync<OverlayEditorDto>(Json))!;
            var saved = await client.PostAsJsonAsync($"{route}/{session.Id}/save", new { revision = again.Revision }, Json);
            Assert.False((await saved.Content.ReadFromJsonAsync<OverlayEditorDto>(Json))!.Dirty);
            Assert.NotEqual(profile.Revision, (await client.GetFromJsonAsync<OverlayProfileDto>($"/api/overlay/profiles/{profile.Id}", Json))!.Revision);

            Assert.Equal(new OverlayEditorSummaryDto(session.Id, profile.Id, false), Assert.Single((await client.GetFromJsonAsync<OverlayEditorsResponse>(route, Json))!.Sessions));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{route}/{session.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{route}/{session.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{route}/{session.Id}")).StatusCode);

            // What a tile can read is said without a sensor as well, and a deleted design is not edited any more.
            var sources = (await client.GetFromJsonAsync<OverlaySourcesResponse>("/api/overlay/sources", Json))!.Sources;
            Assert.True(sources.Single(source => source.Key == "fps").Available);
            Assert.False(sources.Single(source => source.Key == "gpuTemp").Available);

            // So are the fonts the overlay draws; a host that does not say has those of both systems.
            var fonts = (await client.GetFromJsonAsync<OverlayFontsResponse>("/api/overlay/fonts", Json))!.Fonts;
            Assert.Contains(new OverlayFontDto("Segoe UI", true), fonts);

            // A new design begins with a template.
            var templates = (await client.GetFromJsonAsync<OverlayTemplatesResponse>($"{route}/templates", Json))!.Templates;
            Assert.Equal("empty", templates[0].Id);
            var begun = await client.PostAsJsonAsync("/api/overlay/profiles", new { name = "From nothing", template = "empty" }, Json);
            Assert.Equal(HttpStatusCode.Created, begun.StatusCode);
            Assert.Equal("From nothing", (await begun.Content.ReadFromJsonAsync<OverlayProfileDto>(Json))!.Name);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/overlay/profiles", new { name = "None", template = "nobody" }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/overlay/profiles", new { name = "Two", template = "empty", copyOf = profile.Id }, Json)).StatusCode);

            // Or takes tiles of another one, whose tiles are told first.
            var contents = (await client.GetFromJsonAsync<OverlayContentsDto>($"{route}/contents/Scoreboard", Json))!;
            Assert.NotEmpty(contents.Tiles);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{route}/contents/nobody")).StatusCode);
            var joined = (await (await client.PostAsJsonAsync(route, new { profileId = profile.Id }, Json)).Content.ReadFromJsonAsync<OverlayEditorDto>(Json))!;
            var merge = new { revision = joined.Revision, operations = new object[] { new { op = "mergeProfile", profile = "Scoreboard", parts = new[] { 0 } }, new { op = "placeIntoContainer", paths = new[] { "1" } } } };
            joined = (await (await client.PostAsJsonAsync($"{route}/{joined.Id}/edit", merge, Json)).Content.ReadFromJsonAsync<OverlayEditorDto>(Json))!;
            Assert.Equal((2, "container"), (joined.Tiles.Count, joined.Tiles[1].Kind));
            await client.DeleteAsync($"{route}/{joined.Id}");

            await client.PostAsJsonAsync(route, new { profileId = profile.Id }, Json);
            Assert.Single((await client.GetFromJsonAsync<OverlayEditorsResponse>(route, Json))!.Sessions);
            await client.DeleteAsync($"/api/overlay/profiles/{profile.Id}");
            Assert.Empty((await client.GetFromJsonAsync<OverlayEditorsResponse>(route, Json))!.Sessions);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_preview_that_cannot_be_drawn_says_why()
    {
        var renderer = new ScriptedPreviewRenderer();
        var factory = new CaptureApiFactory { Overlay = true, PreviewRenderer = renderer };
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateCaller();
            const string route = "/api/overlay/preview";
            const string id = "Capture-Session";

            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(route, new { profileId = "no-such-design" }, Json)).StatusCode);

            object[] wrong =
            [
                new { },
                new { profileId = id, design = new { version = 1 } },
                new { design = new { version = 1 } },
                new { design = "text" },
                new { profileId = id, zoomPercent = 49 },
                new { profileId = id, zoomPercent = 301 },
                new { profileId = id, width = 8 },
                new { profileId = id, height = 5000 },
                new { profileId = id, width = 4096, height = 4096 },
                new { profileId = id, margin = -1 },
                new { profileId = id, background = "pink" },
                new { profileId = id, time = -1 },
                new { profileId = id, values = new { fps = new[] { 1 } } },
            ];

            foreach (var request in wrong)
            {
                var answer = await client.PostAsJsonAsync(route, request, Json);
                Assert.Equal((HttpStatusCode.BadRequest, JsonSerializer.Serialize(request)), (answer.StatusCode, JsonSerializer.Serialize(request)));
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(route + "/layout", request, Json)).StatusCode);
            }

            Assert.Null(renderer.Scene);

            // What only the renderer finds out.
            renderer.Refusal = "The overlay's renderer does not accept the design.";
            var refused = await client.PostAsJsonAsync(route, new { profileId = id }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("does not accept", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_service_without_a_renderer_has_a_reason_in_place_of_a_preview()
    {
        foreach (var withOverlay in new[] { true, false })
        {
            var factory = await HostAsync(withOverlay: withOverlay);

            try
            {
                using var client = factory.CreateCaller();
                var answer = await client.PostAsJsonAsync("/api/overlay/preview", new { profileId = "Capture-Session" }, Json);

                Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
                Assert.NotEmpty(JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("detail").GetString()!);
                Assert.Equal(withOverlay ? CapabilityStates.Unavailable : null, await PreviewCapability(client));
            }
            finally
            {
                await factory.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Size_and_place_are_settings_the_overlay_takes_over_at_once()
    {
        var backend = new SilentOverlayBackend();
        var factory = await HostAsync(backend);

        try
        {
            using var client = factory.CreateCaller();

            var settings = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json);
            Assert.Equal(new OverlaySettingsDto(100, false, OverlaySettingValues.TopLeft, 30, 30), settings!.Overlay);

            await Post(client, new { profileId = "Capture-Session" });
            Assert.Equal(new OverlayOptions(), backend.Options);

            var changed = await client.PatchAsJsonAsync("/api/settings", new { overlay = new { zoomPercent = 130, anchor = "topRight" } }, Json);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            settings = await changed.Content.ReadFromJsonAsync<AppSettingsDto>(Json);
            Assert.Equal(new OverlaySettingsDto(130, false, OverlaySettingValues.TopRight, 30, 30), settings!.Overlay);
            Assert.True(
                SpinWait.SpinUntil(() => backend.Options == new OverlayOptions(130, OverlayAnchor.TopRight), TimeSpan.FromSeconds(5)),
                $"The overlay has {backend.Options}.");

            var refused = await client.PatchAsJsonAsync("/api/settings", new { overlay = new { zoomPercent = 10, marginX = 5 } }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(settings.Overlay, (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Overlay);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task The_ways_of_the_overlay_are_the_backends()
    {
        var backend = new SilentOverlayBackend();
        var factory = await HostAsync(backend);

        try
        {
            using var client = factory.CreateCaller();

            Task<HttpResponseMessage> Choose(object overlay) => client.PatchAsJsonAsync("/api/settings", new { overlay }, Json);
            async Task<string> Ways() => await client.GetStringAsync("/api/overlay/ways");

            Assert.Equal("""{"deliveries":["inGame","off"],"displays":[]}""", await Ways());

            // One it does not have is refused, not taken for another.
            var refused = await Choose(new { delivery = "hookFree" });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("no window above the game", await refused.Content.ReadAsStringAsync());

            refused = await Choose(new { delivery = "rtss" });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("RTSS is not installed", await refused.Content.ReadAsStringAsync());

            backend.Ways = [OverlayWay.InGame, OverlayWay.HookFree, OverlayWay.Rtss];
            Assert.Equal("""{"deliveries":["inGame","hookFree","rtss","off"],"displays":[]}""", await Ways());
            backend.Ways = [OverlayWay.InGame, OverlayWay.HookFree];
            backend.Displays = [new OverlayDisplay("1", "DISPLAY1", 1920, 1200, true)];
            Assert.Equal(
                """{"deliveries":["inGame","hookFree","off"],"displays":[{"id":"1","name":"DISPLAY1","width":1920,"height":1200,"primary":true}]}""", await Ways());

            await Post(client, new { profileId = "Capture-Session" });
            Assert.Equal(HttpStatusCode.OK, (await Choose(new { delivery = "hookFree", display = "1" })).StatusCode);
            Assert.True(SpinWait.SpinUntil(() => backend.Options is { Way: OverlayWay.HookFree, Display: "1" }, TimeSpan.FromSeconds(5)), $"The overlay has {backend.Options}.");

            Assert.Equal(HttpStatusCode.OK, (await Choose(new { delivery = "off" })).StatusCode);
            Assert.True(SpinWait.SpinUntil(() => backend.Template is null, TimeSpan.FromSeconds(5)), "It is still there.");
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    private static Task<string?> PreviewCapability(HttpClient client) => Capability(client, CapabilityIds.OverlayPreview);

    private static async Task<string?> Capability(HttpClient client, string id)
    {
        using var answer = JsonDocument.Parse(await client.GetStringAsync("/api/capabilities"));

        return answer.RootElement.GetProperty("capabilities").EnumerateArray()
            .Where(capability => capability.GetProperty("id").GetString() == id)
            .Select(capability => capability.GetProperty("state").GetString())
            .SingleOrDefault();
    }

    internal sealed class ScriptedPreviewRenderer : IOverlayPreviewRenderer
    {
        public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47];

        public OverlayPreviewScene? Scene { get; private set; }

        public string? Refusal { get; set; }

        public PlatformAvailability Availability => PlatformAvailability.Available;

        public async Task<OverlayPreviewPicture> RenderAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default) =>
            new(Png, await MeasureAsync(scene, cancellationToken));

        public Task<OverlayPreviewLayout> MeasureAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default)
        {
            if (Refusal is not null)
            {
                throw new OverlaySceneException(Refusal);
            }

            Scene = scene;

            return Task.FromResult(new OverlayPreviewLayout(40, 30, 1, new OverlayPreviewBounds(0, 0, 40, 30), [new OverlayPreviewBounds(1, 2, 3, 4)], null));
        }
    }

    internal sealed class SilentOverlayBackend : IOverlayBackend
    {
        public event Action? StateChanged
        {
            add { }
            remove { }
        }

        public string? Template { get; private set; }

        public OverlayOptions? Options { get; private set; }

        public IReadOnlyList<OverlayWay> Ways { get; set; } = [OverlayWay.InGame];

        public IReadOnlyList<OverlayDisplay> Displays { get; set; } = [];

        public PlatformAvailability Availability => PlatformAvailability.Available;

        public OverlayBackendState State => new(Template is null ? OverlayDelivery.Off : OverlayDelivery.Waiting);

        public ValueTask ApplyAsync(string? templateJson, CancellationToken cancellationToken = default)
        {
            Template = templateJson;

            return ValueTask.CompletedTask;
        }

        public ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default)
        {
            Options = options;

            return ValueTask.CompletedTask;
        }

        public ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
