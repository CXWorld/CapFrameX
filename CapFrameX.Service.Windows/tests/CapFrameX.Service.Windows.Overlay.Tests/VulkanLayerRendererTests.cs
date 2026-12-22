using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Windows.Overlay.Tests;

public sealed class VulkanLayerRendererTests : IDisposable
{
    private const int Game = 4711;
    private const ulong Now = 1_000_000;

    private readonly PublishedOverlay _published = new();
    private readonly FakeTimeProvider _time = new();
    private readonly VulkanLayerRenderer _renderer;
    private VulkanLayerSighting _sighting = new(default, VulkanLayerPresence.Absent, Now, null);
    private string? _registration;
    private int _registrationAsked;

    public VulkanLayerRendererTests()
    {
        _renderer = new VulkanLayerRenderer(
            _published.Names.Visibility,
            _ => _sighting,
            () =>
            {
                _registrationAsked++;

                return _registration;
            },
            _time);
    }

    public void Dispose() => _renderer.Dispose();

    private static VulkanLayerSighting Presents(VulkanCompositeState state, long at = (long)Now - 5, int preferred = 0) => new(
        new VulkanActivitySnapshot
        {
            IsLayerLoaded = true,
            LastVulkanPresentTickMs = at,
            PreferredBackend = preferred,
            ResolutionX = 1920,
            ResolutionY = 1080,
            CompositeState = state,
        },
        VulkanLayerPresence.Loaded,
        Now,
        null);

    private EHookOverlayStatus Look(VulkanLayerSighting sighting)
    {
        _sighting = sighting;
        _renderer.SetTarget(Game);
        _renderer.SetVisible(true);
        _renderer.Refresh();

        return _renderer.Status.State;
    }

    [Fact]
    public void The_layer_says_that_it_draws_and_how_large_the_picture_is()
    {
        Assert.Equal(EHookOverlayStatus.Active, Look(Presents(VulkanCompositeState.Compositing)));
        Assert.Equal(("1920x1080", Game, "Vulkan"), (_renderer.Status.RenderResolution, _renderer.Status.ProcessId, _renderer.Status.Runtime));
    }

    [Fact]
    public void What_keeps_the_layer_from_drawing()
    {
        Assert.Equal(EHookOverlayStatus.Unavailable, Look(Presents(VulkanCompositeState.UnsupportedQueueFamily)));
        Assert.Equal(EHookOverlayStatus.Unavailable, Look(Presents(VulkanCompositeState.Compositing, preferred: VulkanActivityProbe.PreferDxgiBackend)));
        Assert.Equal(EHookOverlayStatus.Idle, Look(Presents(VulkanCompositeState.Compositing, at: (long)Now - 2001)));
        Assert.Equal(EHookOverlayStatus.Waiting, Look(Presents(VulkanCompositeState.Unknown)));
        Assert.Equal(EHookOverlayStatus.Waiting, Look(Presents(VulkanCompositeState.Unknown, at: 0)));
    }

    [Fact]
    public void A_game_without_the_layer_counts_as_one_after_a_while()
    {
        Assert.Equal(EHookOverlayStatus.Waiting, Look(new(default, VulkanLayerPresence.Absent, Now, null)));

        _time.Advance(VulkanLayerRenderer.ArrivalTimeout);
        _renderer.Refresh();

        Assert.Equal(EHookOverlayStatus.Blocked, _renderer.Status.State);
        Assert.Contains("does not use Vulkan", _renderer.Status.Detail);

        // Loaded, but nothing drawn through Vulkan: a Direct3D game that starts Vulkan for something else.
        Assert.Equal(EHookOverlayStatus.Waiting, Look(new(default, VulkanLayerPresence.Loaded, Now, null)));

        Assert.Equal(EHookOverlayStatus.Error, Look(new(default, VulkanLayerPresence.Unknown, Now, "module snapshot failed (Win32 error 5)")));
        Assert.Contains("Win32 error 5", _renderer.Status.Detail);
    }

    [Fact]
    public void The_registration_is_asked_once_per_game_and_only_where_the_layer_is_missing()
    {
        _registration = "not registered";
        Look(Presents(VulkanCompositeState.Compositing));
        _time.Advance(TimeSpan.FromMinutes(1));
        _renderer.Refresh();

        Assert.Equal(0, _registrationAsked);

        _sighting = new(default, VulkanLayerPresence.Absent, Now, null);
        _renderer.Refresh();
        _renderer.Refresh();

        Assert.Equal(("not registered", 1), (_renderer.Status.Detail, _registrationAsked));
    }

    [Fact]
    public void The_hooks_switch_follows_and_is_left_as_it_is_at_the_end()
    {
        Assert.False(_published.Visible);

        Look(Presents(VulkanCompositeState.Compositing));

        Assert.True(_published.Visible);

        _renderer.SetVisible(false);

        Assert.False(_published.Visible);
        Assert.Equal(EHookOverlayStatus.Hidden, _renderer.Status.State);

        // A game, or version 1, holds the same event.
        _renderer.SetVisible(true);
        using var held = EventWaitHandle.OpenExisting(_published.Names.Visibility);
        _renderer.Dispose();

        Assert.True(held.WaitOne(0));
    }
}
