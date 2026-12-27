using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>1.9's own texts go in, so that a change of theirs shows here.</summary>
public sealed class HookStatusWordsTests
{
    private const int Game = 4711;
    private const ulong Now = 1_000_000;

    private const NativeHookStatusFlags Live = NativeHookStatusFlags.Loaded | NativeHookStatusFlags.HooksArmed | NativeHookStatusFlags.PresentSeen;

    private static NativeHookStatusSnapshot Native(NativeHookStatusFlags flags, int technology = 0) => new()
    {
        Flags = flags,
        LastHeartbeatTickMs = (long)Now - 10,
        FgTechnology = technology,
        ResolutionX = 2560,
        ResolutionY = 1440,
    };

    private static HookOverlayStatus Evaluated(NativeHookStatusSnapshot native) => HookOverlayStatusEvaluator.EvaluateNative(Game, "DXGI", native, Now);

    private static HookOverlayStatus Say(HookOverlayStatus status, NativeHookStatusSnapshot? native = null, int dormantSeconds = 0) =>
        HookStatusWords.Describe(status, native, TimeSpan.FromSeconds(dormantSeconds));

    private static HookOverlayStatus Unavailable(string reason) => HookOverlayManager.CreateInGameUnavailableStatus(Game, "DXGI", visible: true, reason);

    [Fact]
    public void A_hook_that_draws_needs_no_words()
    {
        var native = Native(Live | NativeHookStatusFlags.Visible | NativeHookStatusFlags.RendererReady
            | NativeHookStatusFlags.MetricsConnected | NativeHookStatusFlags.Rendered);
        var said = Say(Evaluated(native), native);

        Assert.Equal((EHookOverlayStatus.Active, null, "2560x1440", "DXGI"), (said.State, said.Detail, said.RenderResolution, said.Runtime));
    }

    [Fact]
    public void Ways_are_tried_one_after_another()
    {
        var native = Native(Live | NativeHookStatusFlags.Visible);
        var second = HookOverlayStatusEvaluator.WithProbe(Evaluated(native), new HookProbeStatusView(true, 2, 4, "generic", 9000), overlayActive: true);
        var only = HookOverlayStatusEvaluator.WithProbe(Evaluated(native), new HookProbeStatusView(true, 1, 1, "generic", 9000), overlayActive: true);

        Assert.Equal(EHookOverlayStatus.Probing, Say(second, native).State);
        Assert.Contains(": 2 of 4.", Say(second, native).Detail);
        Assert.DoesNotContain("of 1", Say(only, native).Detail);
    }

    [Fact]
    public void A_restart_is_asked_for_where_it_helps()
    {
        var pending = new HookOverlayStatus(EHookOverlayStatus.RestartPending, Game, "DXGI", Unavailable("no queue").Detail);

        Assert.Equal(EHookOverlayStatus.RestartPending, Say(pending).State);
        Assert.Contains("Restart the game", Say(pending).Detail);
        Assert.Contains("frame generation", Say(pending, Native(Live | NativeHookStatusFlags.EarlyInjectionRequired)).Detail);
    }

    [Fact]
    public void A_failure_names_its_reason_and_nothing_of_1_9s_own()
    {
        var failed = Say(Unavailable("in-game hook injection failed (OpenProcess failed (5))"));

        Assert.Equal((EHookOverlayStatus.Unavailable, "The overlay could not be brought into the game: OpenProcess failed (5)."), (failed.State, failed.Detail));

        var exhausted = Say(Unavailable("every stage failed; the next launch probes again"));

        Assert.Equal("The overlay cannot draw in this game: every stage failed; the next launch probes again.", exhausted.Detail);

        var error = Native(NativeHookStatusFlags.Loaded | NativeHookStatusFlags.Error);
        error.LastError = 1;

        Assert.Equal("The overlay cannot draw in this game: DXGI hook installation failed.", Say(Evaluated(error), error).Detail);
        Assert.Equal("in-game injection blocked (x)", HookStatusWords.Reason(
            HookOverlayManager.CreateHookFreeFallbackStatus(Game, "DXGI", visible: true, "in-game injection blocked (x)").Detail));
    }

    [Fact]
    public void Frame_generation_that_shows_the_pictures_itself_is_named()
    {
        var native = Native(Live | NativeHookStatusFlags.ForeignPresenter, technology: 1);

        foreach (var said in new[] { Say(Evaluated(native), native), Say(Unavailable("the hook stood down"), native) })
        {
            Assert.Equal(EHookOverlayStatus.Unavailable, said.State);
            Assert.Contains("(DLSS-FG) shows the pictures itself", said.Detail);
        }

        // While other ways are tried, that is what counts.
        var probing = HookOverlayStatusEvaluator.WithProbe(Evaluated(native), new HookProbeStatusView(true, 1, 3, "generic", 9000), overlayActive: true);

        Assert.Equal(EHookOverlayStatus.Probing, Say(probing, native).State);
    }

    [Fact]
    public void A_hook_of_an_older_version_never_wakes_up_for_this_one()
    {
        var native = Native(Live | NativeHookStatusFlags.Dormant);

        // One of this version needs a moment to find a service that has just started.
        Assert.Equal(EHookOverlayStatus.Idle, Say(Evaluated(native), native, dormantSeconds: 3).State);

        var said = Say(Evaluated(native), native, dormantSeconds: 8);

        Assert.Equal(EHookOverlayStatus.Blocked, said.State);
        Assert.Contains("older CapFrameX", said.Detail);
        Assert.Contains("Restart the game", said.Detail);
    }

    [Fact]
    public void What_passes_by_itself_is_waited_for()
    {
        var old = Native(Live);
        old.LastHeartbeatTickMs = (long)Now - 5000;

        Assert.Equal((EHookOverlayStatus.Idle, HookStatusWords.NoPictures), (Say(Evaluated(old), old).State, Say(Evaluated(old), old).Detail));
        Assert.Equal(EHookOverlayStatus.Initializing, Say(new HookOverlayStatus(EHookOverlayStatus.Injecting, Game, "DXGI", "x")).State);

        // The hook says "hidden" for the moment between the switch and its next picture.
        Assert.Equal(EHookOverlayStatus.Waiting, Say(Evaluated(Native(Live)), Native(Live)).State);
        Assert.Contains("in 12 s", Say(new HookOverlayStatus(
            EHookOverlayStatus.Waiting, Game, "DXGI", $"PID {Game}, DXGI: compatibility profile x delays injection for 12 more seconds.")).Detail);
    }
}
