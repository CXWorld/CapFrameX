using CapFrameX.Service.Core.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Data;

/// <summary>
/// Brings the database schema up to date before the service starts answering.
/// </summary>
/// <remarks>
/// Migrations, not <c>EnsureCreated</c>: an installation that already holds a user's records has to
/// be upgraded rather than recreated, and <c>EnsureCreated</c> cannot do that. The service refuses
/// to start when the schema cannot be brought up, because serving an API on a half-migrated
/// database would corrupt what it stores. The same holds for a database a later version has been at, which
/// has migrations this one does not know (<see cref="DatabaseUnusableException"/>).
/// </remarks>
/// <param name="services">Provides a scope for the context.</param>
/// <param name="logger">Records what was applied.</param>
public sealed class DatabaseMigrationService(
    IServiceProvider services,
    ILogger<DatabaseMigrationService> logger) : IHostedService
{
    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();
        var path = context.Database.GetDbConnection().DataSource;

        try
        {
            await PrepareAsync(context, path, cancellationToken);
        }
        catch (Exception exception) when (DatabaseProblem.Cause(exception) is not null || exception is IOException or UnauthorizedAccessException)
        {
            throw new DatabaseUnusableException(
                DatabaseProblem.IsDamage(exception)
                    ? $"The database '{path}' is damaged, or is none: {exception.Message} Nothing in it was changed. To go on without it, give the file another name; CapFrameX begins with an empty one then."
                    : $"The database '{path}' cannot be used: {exception.Message} Nothing in it was changed. Another program may have it open, or the drive is full.",
                ServiceExitCode.DatabaseUnusable,
                exception);
        }
    }

    private async Task PrepareAsync(CapFrameXDbContext context, string path, CancellationToken cancellationToken)
    {
        // SQLite creates the file, not the folder it belongs in, and on a first start nothing else
        // has created the data directory yet: on Linux that start ended here with "unable to open
        // database file". An in-memory database has no folder.
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
        {
            UserFiles.CreateFolder(directory);
        }

        var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
        var known = context.Database.GetMigrations().ToArray();

        if (applied.Except(known).ToArray() is { Length: > 0 } unknown)
        {
            throw new DatabaseUnusableException(
                $"The database '{path}' is from a later version of CapFrameX ({string.Join(", ", unknown)}), which this one must not write into. Nothing in it was changed. Install the later version again.",
                ServiceExitCode.DatabaseNewer);
        }

        var pending = known.Except(applied).ToArray();

        if (pending.Length == 0)
        {
            logger.LogInformation("Database schema is up to date.");
            return;
        }

        logger.LogInformation("Applying {Count} database migration(s): {Migrations}.", pending.Length, pending);

        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
