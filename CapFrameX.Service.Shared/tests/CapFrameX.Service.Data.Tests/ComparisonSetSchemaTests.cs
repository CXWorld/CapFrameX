using CapFrameX.Service.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace CapFrameX.Service.Data.Tests;

/// <summary>
/// The saved comparison sets against the real schema, where the constraints are: the in-memory
/// provider knows neither unique indexes nor collations nor foreign keys.
/// </summary>
public sealed class ComparisonSetSchemaTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "cfx-db-" + Guid.NewGuid().ToString("N"));

    public ComparisonSetSchemaTests() => Directory.CreateDirectory(_directory);

    private CapFrameXDbContext Context() =>
        new(new DbContextOptionsBuilder<CapFrameXDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_directory, "capframex.db")}")
            .Options);

    private static ComparisonSet Set(string name, params Guid[] records)
    {
        var id = Guid.NewGuid();

        return new ComparisonSet
        {
            Id = id,
            Name = name,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Items = [.. records.Select((record, position) => new ComparisonSetItem { Id = Guid.NewGuid(), SetId = id, Position = position, RecordId = record })],
        };
    }

    [Fact]
    public async Task A_set_names_records_the_library_does_not_have()
    {
        // No foreign key to the sessions: a record deleted from the library must not take its
        // place in every set with it.
        await using var context = Context();
        await context.Database.MigrateAsync();

        context.ComparisonSets.Add(Set("Gone records", Guid.NewGuid(), Guid.NewGuid()));
        await context.SaveChangesAsync();

        Assert.Equal(2, await context.ComparisonSetItems.CountAsync());
    }

    [Fact]
    public async Task Two_sets_cannot_share_a_name_in_any_case()
    {
        await using var context = Context();
        await context.Database.MigrateAsync();

        context.ComparisonSets.Add(Set("Driver test", Guid.NewGuid()));
        await context.SaveChangesAsync();
        context.ComparisonSets.Add(Set("DRIVER TEST", Guid.NewGuid()));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Deleting_a_set_takes_its_items_with_it()
    {
        await using (var writer = Context())
        {
            await writer.Database.MigrateAsync();
            writer.ComparisonSets.Add(Set("Short lived", Guid.NewGuid(), Guid.NewGuid()));
            await writer.SaveChangesAsync();
        }

        await using var context = Context();
        context.ComparisonSets.Remove(await context.ComparisonSets.SingleAsync());
        await context.SaveChangesAsync();

        Assert.Equal(0, await context.ComparisonSetItems.CountAsync());
    }

    [Fact]
    public async Task One_place_in_a_set_holds_one_record()
    {
        await using var context = Context();
        await context.Database.MigrateAsync();

        var set = Set("Order", Guid.NewGuid());
        set.Items.Add(new ComparisonSetItem { Id = Guid.NewGuid(), SetId = set.Id, Position = 0, RecordId = Guid.NewGuid() });
        context.ComparisonSets.Add(set);

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    public void Dispose()
    {
        // SQLite keeps the file open in its connection pool until it is cleared.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }
}
