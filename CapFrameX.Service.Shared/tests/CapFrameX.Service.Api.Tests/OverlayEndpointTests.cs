using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;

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
    private sealed class SilentOverlayBackend : IOverlayBackend
    {
        public event Action? StateChanged
        {
            add { }
            remove { }
        }

        public string? Template { get; private set; }

        public PlatformAvailability Availability => PlatformAvailability.Available;

        public OverlayBackendState State => new(Template is null ? OverlayDelivery.Off : OverlayDelivery.Waiting);

        public ValueTask ApplyAsync(string? templateJson, CancellationToken cancellationToken = default)
        {
            Template = templateJson;

            return ValueTask.CompletedTask;
        }

        public ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<byte[]?> RenderPreviewAsync(string templateJson, int width, int height, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<byte[]?>(null);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
