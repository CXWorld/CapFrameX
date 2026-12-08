using CapFrameX.Service.Application.Capture;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>
/// The automatic target selection, rule by rule, as CapFrameX 1.x applies it
/// (<c>CaptureTargetResolverTest</c> of the 1.x suite covers the same rules).
/// </summary>
public sealed class CaptureTargetResolverTests
{
    private static CaptureTargetCandidate Candidate(string name, int pid, double? gpu = 0.05, int idle = 0, string? mode = "Composed: Flip", bool generated = false) =>
        new(name, pid) { Activity = Activities.Of(gpuBusy: gpu, idleSeconds: idle, presentMode: mode, generated: generated) };

    [Fact]
    public void A_single_process_is_the_target_without_any_rule()
    {
        var resolution = CaptureTargetResolver.Resolve([Candidate("Game", 1)], 0, false);

        Assert.Equal(1, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.OnlyCandidate, resolution.Reason);
    }

    [Fact]
    public void Nothing_listed_is_no_target()
    {
        var resolution = CaptureTargetResolver.Resolve([], 0, false);

        Assert.Null(resolution.Target);
        Assert.Equal(CaptureTargetReason.NoCandidate, resolution.Reason);
    }

    [Fact]
    public void A_process_that_keeps_the_GPU_three_times_busier_wins()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("Browser", 1, gpu: 0.08), Candidate("Game", 2, gpu: 0.9)], 0, false);

        Assert.Equal(2, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.GpuDominant, resolution.Reason);
    }

    [Fact]
    public void An_unmeasured_candidate_suspends_GPU_dominance()
    {
        // It may be the game that has just started.
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("Browser", 1, gpu: 0.08), Candidate("Game", 2, gpu: 0.9), new CaptureTargetCandidate("New", 3)], 2, false);

        Assert.Equal(CaptureTargetReason.PreviousTarget, resolution.Reason);
    }

    [Fact]
    public void Below_the_minimum_share_nothing_dominates_and_the_previous_target_holds()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("A", 1, gpu: 0.01), Candidate("B", 2, gpu: 0.09)], 1, false);

        Assert.Equal(1, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.PreviousTarget, resolution.Reason);
    }

    [Fact]
    public void The_only_active_process_wins_over_an_idle_one()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("Paused", 1, idle: 10), Candidate("Running", 2)], 0, false);

        Assert.Equal(2, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.OnlyActive, resolution.Reason);
    }

    [Fact]
    public void The_only_known_game_wins()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("Tool", 1), Candidate("Cyberpunk2077", 2) with { IsKnownGame = true }], 0, false);

        Assert.Equal(2, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.KnownGame, resolution.Reason);
    }

    [Fact]
    public void The_only_process_that_presents_like_a_game_wins()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("Tool", 1), Candidate("Game", 2, mode: "Hardware: Independent Flip")], 0, false);

        Assert.Equal(2, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.PresentsLikeAGame, resolution.Reason);
    }

    [Fact]
    public void Generated_frames_present_like_a_game()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("Tool", 1), Candidate("Game", 2, generated: true)], 0, false);

        Assert.Equal(CaptureTargetReason.PresentsLikeAGame, resolution.Reason);
    }

    [Fact]
    public void Two_instances_of_one_executable_take_the_first()
    {
        var resolution = CaptureTargetResolver.Resolve([Candidate("Game", 1), Candidate("game", 2)], 0, false);

        Assert.Equal(1, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.SameExecutable, resolution.Reason);
    }

    [Fact]
    public void Two_games_at_once_are_left_to_the_user()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("A", 1) with { IsKnownGame = true }, Candidate("B", 2) with { IsKnownGame = true }], 0, false);

        Assert.Null(resolution.Target);
        Assert.Equal(CaptureTargetReason.Ambiguous, resolution.Reason);
    }

    [Fact]
    public void A_capture_request_takes_the_foreground_process()
    {
        var resolution = CaptureTargetResolver.Resolve(
            [Candidate("A", 1), Candidate("B", 2) with { IsForegroundNow = true }], 1, captureRequest: true);

        Assert.Equal(2, resolution.Target?.ProcessId);
        Assert.Equal(CaptureTargetReason.ForegroundAtCapture, resolution.Reason);
    }

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Cyberpunk 2077\bin\x64\Cyberpunk2077.exe", true)]
    [InlineData("/home/user/.steam/steam/steamapps/common/Doom/doom.x86_64", true)]
    [InlineData(@"C:\Program Files\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", false)]
    [InlineData(@"C:\Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient.exe", true)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.ZuneVideo\Video.UI.exe", false)]
    [InlineData(null, false)]
    public void Game_libraries_are_recognised_by_their_folder(string? path, bool expected)
    {
        Assert.Equal(expected, CaptureTargetResolver.IsGameLibraryPath(path));
    }
}
