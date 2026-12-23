using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;

namespace CapFrameX.Service.Windows.Overlay.Tests;

public sealed class VulkanLayerWordsTests
{
    private const int Game = 4711;
    private const ulong Now = 1_000_000;

    internal static VulkanLayerSighting Presents(VulkanCompositeState state, long at = (long)Now - 5, int preferred = 0) => new(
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

    private static EHookOverlayStatus Of(VulkanLayerSighting sighting) => VulkanLayerWords.Describe(Game, sighting).State;

    [Fact]
    public void The_layer_says_that_it_draws_and_how_large_the_picture_is()
    {
        var status = VulkanLayerWords.Describe(Game, Presents(VulkanCompositeState.Compositing));

        Assert.Equal(
            (EHookOverlayStatus.Active, "1920x1080", Game, "Vulkan"),
            (status.State, status.RenderResolution, status.ProcessId, status.Runtime));
    }

    [Fact]
    public void What_keeps_the_layer_from_drawing()
    {
        Assert.Equal(EHookOverlayStatus.Unavailable, Of(Presents(VulkanCompositeState.UnsupportedQueueFamily)));
        Assert.Equal(EHookOverlayStatus.Unavailable, Of(Presents(VulkanCompositeState.Compositing, preferred: VulkanActivityProbe.PreferDxgiBackend)));
        Assert.Equal(EHookOverlayStatus.Idle, Of(Presents(VulkanCompositeState.Compositing, at: (long)Now - 2001)));
        Assert.Equal(EHookOverlayStatus.Waiting, Of(Presents(VulkanCompositeState.Unknown)));
        Assert.Equal(EHookOverlayStatus.Waiting, Of(Presents(VulkanCompositeState.Unknown, at: 0)));
    }
}
