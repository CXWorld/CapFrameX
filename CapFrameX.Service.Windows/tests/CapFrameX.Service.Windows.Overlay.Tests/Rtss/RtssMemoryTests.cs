using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using CapFrameX.Service.Windows.Overlay.Rtss;

namespace CapFrameX.Service.Windows.Overlay.Tests.Rtss;

/// <summary>What is written into RTSS' memory and what is not, whatever that memory says about itself.</summary>
public sealed class RtssMemoryTests
{
    private const string Ours = "CapFrameX 2.0 (1000)";

    [Fact]
    public void A_text_goes_into_a_free_place_and_leaves_those_of_others_alone()
    {
        using var rtss = new FakeRtss();
        rtss.Take(0, "MSI Afterburner", "of Afterburner");
        rtss.Take(1, "somebody", "of somebody");
        var (first, second) = (rtss.Everything(0), rtss.Everything(1));

        Assert.Equal(RtssWriting.Written, rtss.Open().Write("hello"u8, [1, 2, 3, 4]));

        Assert.Equal((Ours, "hello"), (rtss.Owner(2), rtss.TextOf(2)));
        Assert.Equal([1, 2, 3, 4], rtss.ObjectsOf(2, 4));
        Assert.Equal((first, second), (rtss.Everything(0), rtss.Everything(1)), Pairs);
        Assert.Equal((1, 0), (rtss.Redraws, rtss.Busy));
        Assert.Equal(new byte[RtssMemory.PlaceBytes], rtss.Everything(3));
    }

    [Fact]
    public void The_first_place_is_for_afterburner_also_where_that_does_not_run()
    {
        using var rtss = new FakeRtss();

        rtss.Open().Write("hello"u8, []);

        Assert.Equal((string.Empty, Ours), (rtss.Owner(0), rtss.Owner(1)));
    }

    [Fact]
    public void The_next_text_takes_the_place_of_the_one_before_whatever_is_free_by_then()
    {
        using var rtss = new FakeRtss();
        rtss.Take(1, "somebody");
        var memory = rtss.Open();
        memory.Write("a longer text"u8, []);
        rtss.Take(1, string.Empty);

        memory.Write("short"u8, []);

        Assert.Equal((string.Empty, "short"), (rtss.Owner(1), rtss.TextOf(2)));
    }

    [Fact]
    public void Nothing_of_it_is_left_when_it_is_cleared()
    {
        using var rtss = new FakeRtss();
        rtss.Take(1, "somebody", "of somebody");
        var memory = rtss.Open();
        memory.Write("hello"u8, [1, 2, 3]);
        var redraws = rtss.Redraws;

        memory.Clear();

        Assert.Equal(new byte[RtssMemory.PlaceBytes], rtss.Everything(2));
        Assert.Equal(("somebody", "of somebody"), (rtss.Owner(1), rtss.TextOf(1)));
        Assert.Equal((redraws + 1, 0), (rtss.Redraws, rtss.Busy));

        // And nobody is bothered when there is nothing.
        memory.Clear();
        Assert.Equal(redraws + 1, rtss.Redraws);
    }

    [Fact]
    public void What_a_killed_service_left_is_cleared_and_what_a_running_one_shows_is_not()
    {
        using var rtss = new FakeRtss();
        rtss.Take(1, "CapFrameX 2.0 (77)", "of a killed one");
        rtss.Take(2, "CapFrameX 2.0 (88)", "of a running one");
        rtss.Take(3, "CapFrameX", "of 1.x");
        rtss.Take(4, "CapFrameX 2.0 (x)", "of nobody");
        rtss.Take(5, Ours, "of a killed one that had our number");

        rtss.Open().ClearAbandoned(process => process == 88);

        Assert.Equal([string.Empty, "CapFrameX 2.0 (88)", "CapFrameX", "CapFrameX 2.0 (x)", string.Empty], Enumerable.Range(1, 5).Select(rtss.Owner));
        Assert.Equal(string.Empty, rtss.TextOf(1));
    }

    [Fact]
    public void Where_every_place_is_taken_nothing_is_written()
    {
        using var rtss = new FakeRtss();
        rtss.TakeAll();

        Assert.Equal(RtssWriting.NoPlace, rtss.Open().Write("hello"u8, []));
        Assert.Equal(0, rtss.Redraws);
    }

    [Fact]
    public void Without_rtss_there_is_nothing_to_write_into()
    {
        var none = new RtssMemory($"CfxTestRtss{Guid.NewGuid():N}", 1);

        Assert.False(none.IsThere());
        Assert.Equal(RtssWriting.NotRunning, none.Write("hello"u8, []));
        Assert.Null(none.Find(5));
        none.Clear();

        // It takes its signature back when it ends, and a game holds on to the memory.
        using var rtss = new FakeRtss();
        rtss.Sign(0xDEAD);
        Assert.False(rtss.Open().IsThere());
        Assert.Equal(RtssWriting.NotRunning, rtss.Open().Write("hello"u8, []));
        Assert.Equal(string.Empty, rtss.Owner(1));
    }

    [Fact]
    public void One_without_the_long_text_is_too_old()
    {
        using var old = new FakeRtss(version: 0x00020013);
        using var small = new FakeRtss(placeSize: RtssMemory.TextAt);

        Assert.Equal(RtssWriting.TooOld, old.Open().Write("hello"u8, []));
        Assert.Equal(RtssWriting.TooOld, small.Open().Write("hello"u8, []));
        Assert.Equal((string.Empty, string.Empty), (old.Owner(1), small.Owner(1)));
    }

    [Fact]
    public void A_text_that_is_too_long_ends_where_its_place_does()
    {
        using var rtss = new FakeRtss();
        rtss.Take(2, "the next one", "of the next one");
        var next = rtss.Everything(2);

        rtss.Open().Write(Enumerable.Repeat((byte)'x', 50000).ToArray(), new byte[300000]);

        Assert.Equal(RtssMemory.TextBytes - 1, rtss.TextOf(1).Length);
        Assert.Equal(next, rtss.Everything(2));
    }

    // Any program of the user can make a memory of that name while RTSS does not run, and the service is an administrator.
    [Theory]
    [InlineData(24, 0xFFFFFFF0u)] // where the places are
    [InlineData(24, 5_000_000u)]
    [InlineData(20, 0xFFFFFFFFu)] // how large one is
    [InlineData(20, 0u)]
    [InlineData(28, 0xFFFFFFFFu)] // how many there are
    [InlineData(12, 0xFFFFFFF0u)] // where the games are
    [InlineData(8, 0xFFFFFFFFu)]
    [InlineData(16, 0xFFFFFFFFu)]
    public void Nothing_the_memory_says_leads_out_of_it(int field, uint lie)
    {
        using var rtss = new FakeRtss();
        rtss.AddGame(0, 4711, 100, 100);
        rtss.Write(field, lie);
        var memory = rtss.Open();

        _ = memory.Write("hello"u8, [1, 2, 3]);
        _ = memory.Find(1234567);
        memory.Clear();
        memory.ClearAbandoned(_ => false);
    }

    [Fact]
    public void Places_that_reach_over_the_end_are_not_used()
    {
        // Two whole ones, though it says eight.
        using var rtss = new FakeRtss(length: FakeRtss.PlacesAt + (2L * RtssMemory.PlaceBytes) + 70000);
        rtss.Take(1, "somebody");

        Assert.Equal(RtssWriting.NoPlace, rtss.Open().Write("hello"u8, []));
        Assert.Equal("somebody", rtss.Owner(1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(39)]
    public void A_memory_without_even_a_head_is_none(int length)
    {
        var name = $"CfxTestRtss{Guid.NewGuid():N}";
        using var file = MemoryMappedFile.CreateNew(name, length);
        var memory = new RtssMemory(name, 1);

        Assert.False(memory.IsThere());
        Assert.Equal(RtssWriting.NotRunning, memory.Write("hello"u8, []));
    }

    [Fact]
    public void A_memory_that_is_only_reserved_does_no_harm()
    {
        var name = $"CfxTestRtss{Guid.NewGuid():N}";
        using var file = MemoryMappedFile.CreateNew(name, 6_000_000, MemoryMappedFileAccess.ReadWrite, MemoryMappedFileOptions.DelayAllocatePages, HandleInheritability.None);

        Assert.False(new RtssMemory(name, 1).IsThere());
    }

    [Fact]
    public async Task While_rtss_reads_it_is_waited_for()
    {
        using var rtss = new FakeRtss { Busy = 1 };
        var watch = Stopwatch.StartNew();
        var written = Task.Run(() => rtss.Open().Write("hello"u8, []));

        await Task.Delay(30);
        var meanwhile = rtss.TextOf(1);

        // On a busy PC the short pause may have been a long one, after which the lock counts as abandoned.
        if (watch.Elapsed < RtssMemory.Patience)
        {
            Assert.Equal(string.Empty, meanwhile);
        }

        rtss.Busy = 0;

        Assert.Equal(RtssWriting.Written, await written);
        Assert.Equal(("hello", 0), (rtss.TextOf(1), rtss.Busy));
    }

    [Fact]
    public void A_lock_whose_owner_is_gone_is_opened()
    {
        using var rtss = new FakeRtss { Busy = 1 };
        var watch = Stopwatch.StartNew();

        Assert.Equal(RtssWriting.Written, rtss.Open().Write("hello"u8, []));

        Assert.InRange(watch.Elapsed, RtssMemory.Patience - TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(3));
        Assert.Equal(("hello", 0), (rtss.TextOf(1), rtss.Busy));
    }

    [Fact]
    public void It_knows_the_games_rtss_is_in()
    {
        using var rtss = new FakeRtss();
        rtss.AddGame(3, 4711, 2560, 1440);
        rtss.AddGame(5, 4712);

        Assert.Equal(new RtssGame(2560, 1440), rtss.Open().Find(4711));
        Assert.Equal(new RtssGame(0, 0), rtss.Open().Find(4712));
        Assert.Null(rtss.Open().Find(4713));

        // An empty entry has the number of no process.
        Assert.Null(rtss.Open().Find(0));
    }

    private static readonly IEqualityComparer<(byte[], byte[])> Pairs =
        EqualityComparer<(byte[], byte[])>.Create((a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2), pair => pair.Item1.Length);
}
