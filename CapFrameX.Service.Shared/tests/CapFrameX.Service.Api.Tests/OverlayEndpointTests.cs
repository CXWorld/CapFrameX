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
