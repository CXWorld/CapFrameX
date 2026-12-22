using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Windows.Overlay.Tests;

public sealed class FrameRowFeedTests
{
    private const int Game = 4711;

    private readonly List<string[]> _rows = [];
    private readonly FrameRowFeed _feed;
    private bool _throughLayer;
    private int _asked;

    public FrameRowFeedTests()
    {
        _feed = new FrameRowFeed(_ =>
        {
            _asked++;

            return _throughLayer;
        });

        _feed.Rows.Subscribe(_rows.Add);
    }

    /// <param name="runtime">Another string every time, as a parser makes them.</param>
    /// <param name="frames">How many.</param>
    /// <param name="process">Whose.</param>
    private void Present(string runtime, int frames, int process = Game)
    {
        for (var i = 0; i < frames; i++)
        {
            _feed.Add(new FrameSample { ProcessId = process, Runtime = new string(runtime.AsSpan()) });
        }
    }

    [Fact]
    public void Frames_of_one_runtime_share_a_row()
    {
        _feed.Follow(Game);
        Present("DXGI", 500);
        Present("Other", 1);
        Present("DXGI", 500);

        Assert.Equal(["4711", "DXGI"], _rows[0]);
        Assert.Equal(["4711", "Other"], _rows[500]);
        Assert.Equal(2, _rows.Distinct(ReferenceEqualityComparer.Instance).Count());
    }

    [Fact]
    public void Nothing_is_allocated_for_a_frame()
    {
        var frame = new FrameSample { ProcessId = Game, Runtime = "DXGI" };
        var feed = new FrameRowFeed(_ => false);
        feed.Follow(Game);
        feed.Add(frame);
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < 10_000; i++)
        {
            feed.Add(frame);
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void A_game_the_layer_sees_is_a_vulkan_game()
    {
        _throughLayer = true;
        _feed.Follow(Game);
        Present("Other", 3);

        Assert.All(_rows, row => Assert.Equal("Vulkan", row[FrameRowFeed.RuntimeColumn]));
        Assert.Equal(1, _asked);

        // Asked again with the next look at the game, and not for every frame. A game with DXGI is one, whatever else it loads.
        _throughLayer = false;
        _feed.Follow(Game);
        Present("Other", 3);
        Present("DXGI", 3);

        Assert.Equal(["Other", "Other", "Other", "DXGI", "DXGI", "DXGI"], _rows[3..].Select(row => row[1]));
        Assert.Equal(2, _asked);
    }

    [Fact]
    public void Only_the_process_that_is_followed_makes_rows()
    {
        Present("DXGI", 1);
        _feed.Follow(Game);
        Present("DXGI", 1, process: Game + 1);
        Assert.Empty(_rows);

        Present("DXGI", 1);
        _feed.Follow(Game + 1);
        Present("DXGI", 1);
        Present("DXGI", 1, process: Game + 1);
        Assert.Equal(["4711", "4712"], _rows.Select(row => row[FrameRowFeed.ProcessColumn]));

        _feed.Follow(0);
        Present("DXGI", 1, process: Game + 1);
        _feed.Follow(Game);
        _feed.Complete();
        Present("DXGI", 1);
        Assert.Equal(2, _rows.Count);
    }
}
