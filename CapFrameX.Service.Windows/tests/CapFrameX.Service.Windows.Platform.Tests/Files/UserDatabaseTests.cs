using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>
/// SQLite opens files of its own beside the database when it needs them, by their names (<see cref="UserFileInterceptor"/>).
/// </summary>
[Collection(UserRightsCollection.Name)]
public sealed class UserDatabaseTests : IDisposable
{
    private readonly LessUser _user = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _user.Dispose();
    }

    private static ServiceProvider Database(string folder) => new ServiceCollection()
        .AddCapFrameXDatabase(new WindowsAppPaths(portableRoot: folder))
        .BuildServiceProvider();

    private static Suite Suite() => new() { Id = Guid.NewGuid(), Name = "A suite", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

    /// <summary>A database the user may write to, in a folder where he may make no file.</summary>
    private async Task<string> InAFolderOfTheAdministratorsAsync()
    {
        UserFiles.UseAccess(new OwnFileAccess());

        await using (var services = Database(_user.Admins))
        {
            using var scope = services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().Database.MigrateAsync();
        }

        SqliteConnection.ClearAllPools();
        var file = Assert.Single(Directory.GetFiles(_user.Admins));
        LessUser.GiveToUser(file);

        return file;
    }

    public static TheoryData<string> Work => new([.. Statements.Keys]);

    private static readonly Dictionary<string, Func<CapFrameXDbContext, Task>> Statements = new()
    {
        ["read"] = async context => await context.Suites.ToListAsync(),
        ["read at once"] = context => Task.FromResult(context.Suites.ToList()),
        ["count"] = async context => await context.Suites.CountAsync(),
        ["write"] = async context =>
        {
            context.Suites.Add(Suite());
            await context.SaveChangesAsync();
        },
        ["write several"] = async context =>
        {
            context.Suites.AddRange(Suite(), Suite());
            await context.SaveChangesAsync();
        },
        ["change all"] = async context => await context.Suites.ExecuteUpdateAsync(suite => suite.SetProperty(row => row.Name, "x")),
        ["a transaction"] = async context =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync();
            await transaction.CommitAsync();
        },
        ["a statement"] = async context => await context.Database.ExecuteSqlAsync($"DELETE FROM Suites"),
        ["migrate"] = context => context.Database.MigrateAsync(),
    };

    [Theory]
    [MemberData(nameof(Work))]
    public async Task No_file_comes_beside_the_database_where_the_user_may_make_none(string statement)
    {
        var file = await InAFolderOfTheAdministratorsAsync();
        UserFiles.UseAccess(_user.Access);

        await using (var services = Database(_user.Admins))
        {
            using var scope = services.CreateScope();

            await Assert.ThrowsAnyAsync<Exception>(() => Statements[statement](scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>()));
        }

        Assert.Equal([file], Directory.GetFiles(_user.Admins));

        // The same statement by the administrator makes one, so it is the rights that decide.
        SqliteConnection.ClearAllPools();
        UserFiles.UseAccess(new OwnFileAccess());

        await using var own = Database(_user.Admins);
        using var again = own.CreateScope();
        await Statements[statement](again.ServiceProvider.GetRequiredService<CapFrameXDbContext>());
        Assert.Contains(file + "-wal", Directory.GetFiles(_user.Admins));
    }

    [Theory]
    [MemberData(nameof(Work))]
    public async Task In_a_folder_of_the_users_everything_works(string statement)
    {
        await using var services = Database(_user.Folder("Data"));

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().Database.MigrateAsync();
        }

        using (var scope = services.CreateScope())
        {
            await Statements[statement](scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>());
        }
    }

    [Fact]
    public async Task What_is_rolled_back_is_gone()
    {
        await using var services = Database(_user.Folder("Data"));
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();
        await context.Database.MigrateAsync();
        var before = await context.Suites.CountAsync();

        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            context.Suites.Add(Suite());
            await context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        using (var transaction = context.Database.BeginTransaction())
        {
            context.Database.ExecuteSql($"DELETE FROM Suites");
            transaction.Rollback();
        }

        Assert.Equal(before, await context.Suites.CountAsync());
    }
}
