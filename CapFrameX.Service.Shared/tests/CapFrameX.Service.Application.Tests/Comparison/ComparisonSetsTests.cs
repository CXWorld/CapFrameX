using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CapFrameX.Service.Application.Tests.Comparison;

/// <summary>
/// The saved sets below the API: what every change announces, the clock its timestamps come from,
/// and what a set whose stored options cannot be read comes back as.
/// </summary>
public sealed class ComparisonSetsTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "cfx-sets-" + Guid.NewGuid().ToString("N"));
    private readonly Events _events = new();
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
    private CapFrameXDbContext _context = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        _context = new CapFrameXDbContext(new DbContextOptionsBuilder<CapFrameXDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_directory, "capframex.db")}")
            .Options);
        await _context.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }

    private ComparisonSets Sets() => new(_context, _events, _clock);

    [Fact]
    public async Task Every_change_is_announced_so_another_window_lists_the_same_sets()
    {
        var sets = Sets();
        var created = (await sets.CreateAsync(new CreateComparisonSetRequest("A", [new ComparisonSetItemRequest(Guid.NewGuid())]))).Value!;

        await sets.UpdateAsync(created.Id, new UpdateComparisonSetRequest(Name: "B"));
        var copy = (await sets.DuplicateAsync(created.Id, new DuplicateComparisonSetRequest("C"))).Value!;
        await sets.DeleteAsync(created.Id);

        Assert.All(_events.Published, published => Assert.Equal(BridgeEventTypes.ComparisonsChanged, published.Type));
        Assert.Equal(
            [new ComparisonsChangedDto(created.Id, "created"), new ComparisonsChangedDto(created.Id, "updated"), new ComparisonsChangedDto(copy.Id, "created"), new ComparisonsChangedDto(created.Id, "deleted")],
            _events.Published.Select(published => published.Payload));
    }

    [Fact]
    public async Task A_refused_change_announces_nothing()
    {
        var sets = Sets();

        var outcome = await sets.CreateAsync(new CreateComparisonSetRequest(" ", [new ComparisonSetItemRequest(Guid.NewGuid())]));

        Assert.Equal(ComparisonOutcomeStatus.Invalid, outcome.Status);
        Assert.Equal("A set needs a name.", outcome.Error);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task The_timestamps_are_the_clock_s()
    {
        var sets = Sets();
        var created = (await sets.CreateAsync(new CreateComparisonSetRequest("A", [new ComparisonSetItemRequest(Guid.NewGuid())]))).Value!;

        _clock.Now = _clock.Now.AddHours(1);
        var updated = (await sets.UpdateAsync(created.Id, new UpdateComparisonSetRequest(Description: "later"))).Value!;

        Assert.Equal(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero), updated.CreatedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 13, 0, 0, TimeSpan.Zero), updated.UpdatedAt);
    }

    [Fact]
    public async Task Options_that_cannot_be_read_come_back_as_the_view_s_defaults()
    {
        var sets = Sets();
        var created = (await sets.CreateAsync(new CreateComparisonSetRequest("A", [new ComparisonSetItemRequest(Guid.NewGuid())]))).Value!;

        await _context.ComparisonSets.ExecuteUpdateAsync(set => set.SetProperty(row => row.OptionsJson, "{not json"));

        var read = await Sets().GetAsync(created.Id);

        Assert.True(read.IsSuccess);
        Assert.Equal(new ComparisonOptionsDto(), read.Value!.Options);
    }

    [Fact]
    public async Task An_empty_note_clears_the_note()
    {
        var sets = Sets();
        var created = (await sets.CreateAsync(new CreateComparisonSetRequest("A", [new ComparisonSetItemRequest(Guid.NewGuid())], "a note"))).Value!;

        var cleared = (await sets.UpdateAsync(created.Id, new UpdateComparisonSetRequest(Description: ""))).Value!;

        Assert.Null(cleared.Description);
    }

    private sealed class Events : IBridgeEventPublisher
    {
        public List<(string Type, object Payload)> Published { get; } = [];

        public void Publish(string type, object payload, int version = 1) => Published.Add((type, payload));
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
