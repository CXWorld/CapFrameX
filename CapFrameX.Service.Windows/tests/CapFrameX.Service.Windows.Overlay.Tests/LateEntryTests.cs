namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>Whether the hook joins a running game: 1.9's rule, with what a new manager per design changes about it.</summary>
public sealed class LateEntryTests
{
    private const int Game = 4711;

    private static readonly DateTime Service = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Overlay = Service.AddHours(2);

    private static LateEntry Entry(DateTime? gameStarted, string[] foreign, bool hook = false, bool layer = false) => new(Service, Overlay)
    {
        StartOf = _ => gameStarted,
        ForeignOverlays = _ => foreign,
        HasHook = _ => hook,
        DrawsThroughLayer = _ => layer,
    };

    [Fact]
    public void A_running_game_with_another_overlay_in_it_is_left_alone()
    {
        var problem = Entry(Overlay.AddMinutes(-5), ["GameOverlayRenderer64.dll"]).Problem(Game);

        Assert.Contains("GameOverlayRenderer64.dll", problem);
        Assert.Contains("Restart the game", problem);
    }

    [Fact]
    public void Every_other_game_is_joined()
    {
        string[] steam = ["GameOverlayRenderer64.dll"];
        var running = Overlay.AddMinutes(-5);

        Assert.Null(Entry(running, []).Problem(Game));                          // nobody else in it
        Assert.Null(Entry(Overlay.AddMinutes(5), steam).Problem(Game));         // started with the overlay on
        Assert.Null(Entry(Service.AddMinutes(-5), steam).Problem(Game));        // the service started beside it
        Assert.Null(Entry(null, steam).Problem(Game));                          // nobody knows
        Assert.Null(Entry(running, steam, hook: true).Problem(Game));           // the hook of a design before, or of 1.x
        Assert.Null(Entry(running, steam, layer: true).Problem(Game));          // a Vulkan game: nothing is injected
    }
}
