using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Contracts.Frames;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>
/// The renderer with 1.9's manager in it. The target is this process, which lives, and its frames never say DXGI: with that
/// the manager would bring the hook in. That is for <see cref="HookHostTests"/>.
/// </summary>
public sealed class InGameRendererTests : IDisposable
{
    private static readonly int Game = Environment.ProcessId;

    private readonly PublishedOverlay _published = new();
    private readonly FakeTimeProvider _time = new();
    private InGameRenderer _renderer;
    private VulkanLayerSighting _sighting = new(default, VulkanLayerPresence.Absent, 1_000_000, null);
    private string[] _foreign = [];
    private bool _hookInside;
    private string? _registration;
    private int _registrationAsked;

    public InGameRendererTests() => _renderer = Create();

    public void Dispose() => _renderer.Dispose();

    private InGameRenderer Create() => new(
        _published.Names.Visibility,
        configurationFolder: null,
        new LateEntry(DateTime.UnixEpoch, DateTime.UtcNow.AddDays(1))
        {
            StartOf = _ => DateTime.UtcNow, // after the service and before the overlay, whichever process it is
            HasHook = _ => _hookInside,
            DrawsThroughLayer = _ => false,
            ForeignOverlays = _ => _foreign,
        },
        _ => _sighting,
        () =>
        {
            _registrationAsked++;

            return _registration;
        },
        _time);

    private async Task Present(string runtime)
    {
        for (var i = 0; i < 5; i++)
        {
            _renderer.OnFrame(new FrameSample { ProcessId = Game, Runtime = runtime });
        }

        await Eventually.True(
            () =>
            {
                _renderer.Refresh();

                return _renderer.Status.Runtime is not null;
            },
            "the manager heard of no runtime");
    }

    [Fact]
    public async Task Switched_off_it_still_hears_what_kind_of_game_it_is()
    {
        _renderer.SetTarget(Game);
        _renderer.OnFrame(new FrameSample { ProcessId = Game, Runtime = "D3D9" });
        Assert.Equal(EHookOverlayStatus.Hidden, _renderer.Status.State);

        // Known at once when it is switched on, without another frame.
        _renderer.SetVisible(true);
        await Eventually.True(
            () =>
            {
                _renderer.Refresh();

                return _renderer.Status.Runtime is "D3D9";
            },
            "the frames that came before were lost");
    }

    [Fact]
    public async Task A_vulkan_game_is_the_layers()
    {
        _sighting = VulkanLayerWordsTests.Presents(VulkanCompositeState.Compositing);
        _renderer.SetTarget(Game);
        _renderer.SetVisible(true);
        await Present("Other");

        Assert.Equal((EHookOverlayStatus.Active, "Vulkan", "1920x1080"), (_renderer.Status.State, _renderer.Status.Runtime, _renderer.Status.RenderResolution));
        Assert.Equal(0, _registrationAsked);

        // The hook has no part in it, and its switch stays off.
        Assert.False(_published.Visible);
    }

    [Fact]
    public async Task A_game_without_the_layer_counts_as_one_after_a_while()
    {
        _registration = "The layer is not registered.";
        _renderer.SetTarget(Game);
        _renderer.SetVisible(true);
        await Present("Other");

        Assert.Equal((EHookOverlayStatus.Waiting, 0), (_renderer.Status.State, _registrationAsked));

        _time.Advance(InGameRenderer.ArrivalTimeout);
        _renderer.Refresh();
        _renderer.Refresh();

        Assert.Equal((EHookOverlayStatus.Blocked, _registration, 1), (_renderer.Status.State, _renderer.Status.Detail, _registrationAsked));

        _sighting = new(default, VulkanLayerPresence.Unknown, 1_000_000, "module snapshot failed (Win32 error 5)");
        _renderer.Refresh();

        Assert.Equal(EHookOverlayStatus.Error, _renderer.Status.State);
        Assert.Contains("Win32 error 5", _renderer.Status.Detail);

        // Loaded, but nothing drawn through Vulkan yet.
        _sighting = new(default, VulkanLayerPresence.Loaded, 1_000_000, null);
        _renderer.Refresh();

        Assert.Equal(EHookOverlayStatus.Waiting, _renderer.Status.State);
    }

    [Fact]
    public async Task Direct3D_9_is_named()
    {
        _renderer.SetTarget(Game);
        _renderer.SetVisible(true);
        await Present("D3D9");

        Assert.Equal(EHookOverlayStatus.Unavailable, _renderer.Status.State);
        Assert.Contains("Direct3D 9", _renderer.Status.Detail);
        Assert.DoesNotContain("hook-free", _renderer.Status.Detail); // 1.9 has another overlay for it, the service not yet
    }

    [Fact]
    public void A_game_the_hook_must_not_join_is_kept_from_the_manager()
    {
        _foreign = ["GameOverlayRenderer64.dll"];
        _renderer.SetTarget(Game);
        _renderer.SetVisible(true);
        _renderer.Refresh();

        Assert.Equal(EHookOverlayStatus.Blocked, _renderer.Status.State);
        Assert.Contains("GameOverlayRenderer64.dll", _renderer.Status.Detail);

        // Whatever is said of it, this is what keeps the hook out.
        Assert.Equal(0, _renderer.ManagersTarget);

        // The hook is there after all, brought by a CapFrameX that ended meanwhile.
        _hookInside = true;
        _renderer.Refresh();
        Assert.Equal(Game, _renderer.ManagersTarget);
    }

    [Fact]
    public void The_manager_gets_each_target_only_if_the_hook_may_join_it()
    {
        // No process has this number: Windows gives out multiples of four. There is nothing the hook could be brought into.
        const int other = 4_000_001;

        _renderer.SetVisible(true);
        _renderer.SetTarget(Game);
        Assert.Equal(Game, _renderer.ManagersTarget);

        // From a game it may join to one it must not, and it lets go of the first.
        _foreign = ["GameOverlayRenderer64.dll"];
        _renderer.SetTarget(other);
        Assert.Equal((EHookOverlayStatus.Blocked, 0), (_renderer.Status.State, _renderer.ManagersTarget));

        // And back. What was said of the other game holds for that one.
        _foreign = [];
        _renderer.SetTarget(Game);
        Assert.Equal((EHookOverlayStatus.Waiting, Game), (_renderer.Status.State, _renderer.ManagersTarget));

        _renderer.SetTarget(0);
        Assert.Equal(0, _renderer.ManagersTarget);
    }

    [Fact]
    public void The_hooks_switch_is_there_while_the_renderer_is_and_is_left_as_it_is()
    {
        Assert.False(_published.Visible);

        using var held = EventWaitHandle.OpenExisting(_published.Names.Visibility);
        held.Set(); // 1.x has taken over
        _renderer.Dispose();

        Assert.True(held.WaitOne(0));

        // A design after the last one makes everything anew, any number of times.
        for (var i = 0; i < 3; i++)
        {
            _renderer = Create();
            _renderer.SetTarget(Game);
            _renderer.SetVisible(true);
            Assert.False(held.WaitOne(0)); // no game with Direct3D shows pictures
            _renderer.Dispose();
        }

        _renderer = Create();
    }

    [Fact]
    public void Without_a_safe_folder_for_its_copies_no_hook_goes_out_and_the_layer_still_draws()
    {
        const string reason = "The folder is a link, so CapFrameX brings nothing into games.";

        using var renderer = new InGameRenderer(
            _published.Names.Visibility + "_Barred", null, new LateEntry(DateTime.UtcNow, DateTime.UtcNow), _ => _sighting, () => null, _time, reason);
        renderer.SetVisible(true);
        renderer.SetTarget(Game);

        Assert.Equal((EHookOverlayStatus.Blocked, reason), (renderer.Status.State, renderer.Status.Detail));
        Assert.Equal(0, renderer.ManagersTarget); // 1.9's manager, which injects, never hears of it

        _sighting = VulkanLayerWordsTests.Presents(VulkanCompositeState.Compositing);
        renderer.Refresh();

        Assert.NotEqual(reason, renderer.Status.Detail);
    }

    [Fact]
    public void What_the_hook_learns_is_kept_beside_the_settings_and_not_in_version_1s_file()
    {
        var folder = Directory.CreateTempSubdirectory("CfxOverlayTest_");

        try
        {
            var legacy = Path.Combine(folder.FullName, HookLearnedProfileStore.FileName);
            File.WriteAllText(legacy, "1.9's");

            using (new InGameRenderer(
                _published.Names.Visibility + "_Folder", folder.FullName, new LateEntry(DateTime.UtcNow, DateTime.UtcNow),
                _ => _sighting, () => null, _time))
            {
            }

            Assert.Equal("1.9's", File.ReadAllText(legacy));

            // The user's own profiles, in the format of 1.9.
            Assert.True(File.Exists(Path.Combine(folder.FullName, InGameRenderer.FolderName, HookCompatibilityProfileCatalog.FileName)));
            Assert.Equal([legacy], Directory.GetFiles(folder.FullName));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
