using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// A database the service cannot work with. The captures in it are the only ones there are: whatever is wrong with it, it is left as it
/// is, no other one takes its place, and the service ends with a word that says why.
/// </summary>
public sealed class UnusableDatabaseTests : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("cfx-db-unusable-").FullName;

    private string Database => Path.Combine(_root, CapFrameXDatabaseExtensions.FileName);

    public async Task InitializeAsync()
    {
        Assert.Null(await StartAsync());
        await using var context = CapFrameXDbContextFactory.Create(Database);
        context.Suites.Add(new Suite { Id = Guid.NewGuid(), Name = "of the user", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();
        SqliteConnection.ClearAllPools();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);

        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("no database at all")]
    [InlineData("its beginning is gone")]
    [InlineData("its first page is damaged")]
    [InlineData("it ends in the middle")]
    public async Task A_damaged_one_stays_what_it_is(string harm)
    {
        var content = File.ReadAllBytes(Database);

        switch (harm)
        {
            case "no database at all":
                content = [.. Enumerable.Repeat((byte)'x', 5000)];
                break;
            case "its beginning is gone":
                Array.Clear(content, 0, 16);
                break;
            case "its first page is damaged":
                Array.Fill(content, (byte)0xAA, 100, 3996);
                break;
            default:
                content = content[..(content.Length / 2)];
                break;
        }

        File.WriteAllBytes(Database, content);

        await StaysAsync(ServiceExitCode.DatabaseUnusable, "is damaged, or is none");
    }

    [Fact]
    public async Task One_from_a_later_version_is_not_written_into()
    {
        await ExecuteAsync("INSERT INTO __EFMigrationsHistory VALUES ('20990101000000_Later', '12.0')");

        await StaysAsync(ServiceExitCode.DatabaseNewer, "is from a later version of CapFrameX (20990101000000_Later)");
    }

    [Fact]
    public async Task One_that_another_program_has_for_itself_is_not_waited_for()
    {
        if (!OperatingSystem.IsWindows())
        {
            // No program has a file for itself there: what it may be asked to wait for is a lock of SQLite's.
            return;
        }

        using (new FileStream(Database, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var said = await StartAsync();

            Assert.Equal(ServiceExitCode.DatabaseUnusable, said?.ExitCode);
            Assert.Contains("cannot be used", said!.Message);
        }

        Assert.Null(await StartAsync());
    }

    [Fact]
    public async Task One_that_is_older_is_brought_up_to_date_with_what_is_in_it()
    {
        await using (var context = CapFrameXDbContextFactory.Create(Database))
        {
            await context.Database.MigrateAsync(context.Database.GetMigrations().SkipLast(1).Last());
        }

        Assert.Null(await StartAsync());

        await using var now = CapFrameXDbContextFactory.Create(Database);
        Assert.Empty(await now.Database.GetPendingMigrationsAsync());
        Assert.Equal("of the user", (await now.Suites.SingleAsync()).Name);
    }

    [Fact]
    public async Task One_that_is_copied_for_an_update_does_not_hold_up_the_end_of_the_service()
    {
        await ExecuteAsync("CREATE TABLE Big (Data BLOB)");
        await ExecuteAsync("INSERT INTO Big VALUES (zeroblob(60000000))");

        await using (var context = CapFrameXDbContextFactory.Create(Database))
        {
            await context.Database.MigrateAsync(context.Database.GetMigrations().SkipLast(1).Last());
        }

        SqliteConnection.ClearAllPools();
        var progress = Path.Combine(_root, ServiceProgressFile.FileName);

        // As at a logoff: somebody else says that it is over, while the host still starts.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StartAsync(lifetime => _ = Task.Run(() =>
        {
            SpinWait.SpinUntil(() => File.Exists(progress), TimeSpan.FromSeconds(20));
            lifetime.StopApplication();
        })));

        SqliteConnection.ClearAllPools();
        Assert.Empty(Directory.GetFiles(_root, "capframex-copy-*"));

        Assert.Null(await StartAsync());
        Assert.Single(Directory.GetFiles(_root, "capframex-copy-*"));
    }

    private async Task StaysAsync(int code, string message)
    {
        SqliteConnection.ClearAllPools();
        var before = File.ReadAllBytes(Database);

        var said = await StartAsync();

        Assert.Equal(code, said?.ExitCode);
        Assert.Contains($"'{Database}'", said!.Message);
        Assert.Contains(message, said.Message);
        Assert.Contains("Nothing in it was changed.", said.Message);
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(Database));
        Assert.Equal([Database], Directory.GetFiles(_root));
    }

    /// <summary>Starts a host with the database as both services register it.</summary>
    private async Task<DatabaseUnusableException?> StartAsync(Action<IHostApplicationLifetime>? begun = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        builder.Services.AddCapFrameXDatabase(new Paths(_root));
        await using var app = builder.Build();
        begun?.Invoke(app.Lifetime);

        try
        {
            await app.StartAsync();
            await app.StopAsync();

            return null;
        }
        catch (DatabaseUnusableException exception)
        {
            // As Program.cs hears of it: this one, and none around it.
            return exception;
        }
    }

    private async Task ExecuteAsync(string statement)
    {
        await using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class Paths(string root) : IAppPaths
    {
        public string ConfigurationDirectory => root;

        public string DataDirectory => root;

        public string CaptureDirectory => root;

        public string LogDirectory => root;

        public string RuntimeDirectory => root;

        public bool IsPortable => true;
    }
}
