using CapFrameX.Service.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Data.Tests;

/// <summary>
/// The first start of an installation: there is no database yet, and there may be no folder for
/// it either.
/// </summary>
public sealed class DatabaseMigrationServiceTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "cfx-db-start-" + Guid.NewGuid().ToString("N"));

    private ServiceProvider Services(string databasePath) =>
        new ServiceCollection()
            .AddDbContext<CapFrameXDbContext>(options => options.UseSqlite($"Data Source={databasePath}"))
            .BuildServiceProvider();

    [Fact]
    public async Task A_first_start_creates_the_data_directory_and_the_database()
    {
        // As on Linux, where ~/.local/share/capframex does not exist before the service ran once.
        var databasePath = Path.Combine(_root, "share", "capframex", "capframex.db");
        await using var services = Services(databasePath);
        var migration = new DatabaseMigrationService(services, NullLogger<DatabaseMigrationService>.Instance);

        await migration.StartAsync(CancellationToken.None);

        Assert.True(File.Exists(databasePath));

        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();

        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task A_second_start_finds_the_schema_up_to_date()
    {
        var databasePath = Path.Combine(_root, "capframex.db");
        await using var services = Services(databasePath);
        var migration = new DatabaseMigrationService(services, NullLogger<DatabaseMigrationService>.Instance);

        await migration.StartAsync(CancellationToken.None);
        await migration.StartAsync(CancellationToken.None);

        Assert.True(File.Exists(databasePath));
    }

    public void Dispose()
    {
        // The connection pool keeps the file open on Windows.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
