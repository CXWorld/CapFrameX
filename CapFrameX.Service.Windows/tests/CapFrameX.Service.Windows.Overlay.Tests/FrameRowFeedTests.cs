using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Overlay.Tests;

public sealed class FrameRowFeedTests : IDisposable
{
    private const int Game = 4711;

    private readonly FakeFrames _source = new();
    private readonly List<string[]> _rows = [];
    private readonly FrameRowFeed _feed;
    private bool _throughLayer;
    private int _asked;

    public FrameRowFeedTests()
    {
        _feed = new FrameRowFeed(
            _source,
            _ =>
            {
                _asked++;

                return _throughLayer;
            },
            NullLogger.Instance);

        _feed.Rows.Subscribe(new Rows(_rows));
    }

    public void Dispose() => _feed.Dispose();

    private sealed class Rows(List<string[]> rows) : IObserver<string[]>
    {
        public void OnCompleted() { }

        public void OnError(Exception error) => throw error;

        public void OnNext(string[] value)
        {
            lock (rows)
            {
                rows.Add(value);
            }
        }
    }

    private async Task Present(string runtime, int frames)
    {
        var before = _rows.Count;
        await Eventually.True(() => _source.Read.Contains(Game), "nobody reads the game");
        _source.Present(Game, runtime, frames);
        await Eventually.True(() => _rows.Count == before + frames, "frames went missing");
    }

    [Fact]
    public async Task Frames_of_one_runtime_share_a_row()
    {
        _feed.Follow(Game);
        await Present("DXGI", 500);
        await Present("Other", 1);
        await Present("DXGI", 500);

        Assert.Equal(["4711", "DXGI"], _rows[0]);
        Assert.Equal(["4711", "Other"], _rows[500]);

        // Nothing is made for a frame: a thousand of them are two rows.
        Assert.Equal(2, _rows.Distinct(ReferenceEqualityComparer.Instance).Count());
    }

    [Fact]
    public async Task A_game_the_layer_sees_is_a_vulkan_game()
    {
        _throughLayer = true;
        _feed.Follow(Game);
        await Present("Other", 3);

        Assert.All(_rows, row => Assert.Equal("Vulkan", row[FrameRowFeed.RuntimeColumn]));
        Assert.Equal(1, _asked);

        // Asked again with the next look at the game, and not for every frame. A game with DXGI is one, whatever else it loads.
        _throughLayer = false;
        _feed.Follow(Game);
        await Present("Other", 3);
        await Present("DXGI", 3);

        Assert.Equal(["Other", "Other", "Other", "DXGI", "DXGI", "DXGI"], _rows[3..].Select(row => row[1]));
        Assert.Equal(2, _asked);
    }

    [Fact]
    public async Task One_game_is_read_at_a_time_and_again_after_the_source_ended()
    {
        _feed.Follow(Game);
        await Eventually.True(() => _source.Read is [Game], "nobody reads the game");
        _feed.Follow(Game);
        _feed.Follow(Game + 1);
        await Eventually.True(() => _source.Read is [Game + 1], "the game before is still read");

        Assert.Equal(2, _source.Subscriptions);

        _source.End();
        await Eventually.True(() => _source.Read.Count == 0, "the end was not seen");
        await Task.Delay(50);
        _feed.Follow(Game + 1);
        await Eventually.True(() => _source.Read is [Game + 1], "nobody reads the game again");

        _feed.Follow(0);
        await Eventually.True(() => _source.Read.Count == 0, "the game is still read");
    }
}
