using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using Microsoft.Extensions.Logging.Abstractions;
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
    private readonly FakeFrames _frames = new();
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
        _frames,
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
        _time,
        NullLogger.Instance);

    private async Task Present(string runtime)
    {
        await Eventually.True(() => _frames.Read.Contains(Game), "nobody reads the game");
        _frames.Present(Game, runtime, 5);
        await Eventually.True(
            () =>
            {
                _renderer.Refresh();

                return _renderer.Status.Runtime is not null;
            },
            "the manager heard of no runtime");
    }

    [Fact]
    public async Task Frames_are_read_only_for_a_game_the_overlay_is_wanted_in()
    {
        _renderer.SetVisible(true);

        Assert.Equal(0, _frames.Subscriptions);

        _renderer.SetTarget(Game);
        await Eventually.True(() => _frames.Read is [var read] && read == Game, "nobody reads the game");

        // For hours, if need be.
        _time.Advance(TimeSpan.FromHours(3));
        _renderer.Refresh();
        await Task.Delay(50);
        Assert.Single(_frames.Read);

        _renderer.SetVisible(false);
        await Eventually.True(() => _frames.Read.Count == 0, "a game without the overlay is still read");

        _renderer.SetVisible(true);
        await Eventually.True(() => _frames.Read.Count == 1, "nobody reads the game again");

        _renderer.SetTarget(0);
        await Eventually.True(() => _frames.Read.Count == 0, "the game before is still read");

        _renderer.SetTarget(Game);
        await Eventually.True(() => _frames.Read.Count == 1, "nobody reads the game again");
        _renderer.Dispose();
        await Eventually.True(() => _frames.Read.Count == 0, "the end left the frames running");
        _renderer = Create();
    }

    [Fact]
    public async Task Switched_off_it_still_finds_the_way_into_a_game_that_starts_but_not_forever()
    {
        _renderer.SetTarget(Game);

        Assert.True(_renderer.Arriving);
        Assert.Equal(EHookOverlayStatus.Hidden, _renderer.Status.State);
        await Eventually.True(() => _frames.Read.Count == 1, "nobody reads the game");

        _time.Advance(InGameRenderer.EntryPatience);
        _renderer.Refresh();

        Assert.False(_renderer.Arriving);
        await Eventually.True(() => _frames.Read.Count == 0, "the game is read although nothing comes of it");
    }

    [Fact]
    public async Task Once_it_is_known_that_there_is_no_way_nobody_looks_any_longer()
    {
        _renderer.SetTarget(Game);
        await Eventually.True(() => _frames.Read.Count == 1, "nobody reads the game");
        _frames.Present(Game, "D3D9", 5);

        await Eventually.True(() => !_renderer.Arriving, "a game with Direct3D 9 is waited for");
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
    public async Task A_game_the_hook_must_not_join_is_kept_from_the_manager()
    {
        _foreign = ["GameOverlayRenderer64.dll"];
        _renderer.SetTarget(Game);
        _renderer.SetVisible(true);
        _renderer.Refresh();

        Assert.Equal(EHookOverlayStatus.Blocked, _renderer.Status.State);
        Assert.Contains("GameOverlayRenderer64.dll", _renderer.Status.Detail);
        Assert.Equal(0, _frames.Subscriptions);

        // Whatever is said of it, this is what keeps the hook out.
        Assert.Equal(0, _renderer.ManagersTarget);

        // The hook is there after all, brought by a CapFrameX that ended meanwhile.
        _hookInside = true;
        _renderer.Refresh();
        Assert.Equal(Game, _renderer.ManagersTarget);
        await Eventually.True(() => _frames.Read.Count == 1, "nobody reads the game");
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
    public void What_the_hook_learns_is_kept_beside_the_settings_and_not_in_version_1s_file()
    {
        var folder = Directory.CreateTempSubdirectory("CfxOverlayTest_");

        try
        {
            var legacy = Path.Combine(folder.FullName, HookLearnedProfileStore.FileName);
            File.WriteAllText(legacy, "1.9's");

            using (new InGameRenderer(
                _published.Names.Visibility + "_Folder", folder.FullName, _frames, new LateEntry(DateTime.UtcNow, DateTime.UtcNow),
                _ => _sighting, () => null, _time, NullLogger.Instance))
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
