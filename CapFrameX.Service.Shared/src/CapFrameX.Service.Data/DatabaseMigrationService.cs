using System.Diagnostics;
using CapFrameX.Service.Core.Platform;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Data;

/// <summary>
/// Brings the database schema up to date before the service starts answering.
/// </summary>
/// <remarks>
/// <para>
/// Migrations, not <c>EnsureCreated</c>: an installation that already holds a user's records has to
/// be upgraded rather than recreated, and <c>EnsureCreated</c> cannot do that. The service refuses
/// to start when the schema cannot be brought up, because serving an API on a half-migrated
/// database would corrupt what it stores. The same holds for a database a later version has been at, which
/// has migrations this one does not know (<see cref="DatabaseUnusableException"/>).
/// </para>
/// <para>
/// The captures are in the database and nowhere else, so a database with something in it is copied before its form changes
/// (<see cref="DatabaseCopies"/>), and is not changed where that fails. Nothing is ever put back: the log names the copy and says how. It is
/// deleted once the changed database has proved itself, which is <see cref="Proof"/> after the change and with a database that is whole.
/// </para>
/// </remarks>
/// <param name="services">Provides a scope for the context.</param>
/// <param name="logger">Records what was applied.</param>
/// <param name="paths">Where a window that waits looks for how far this is; none where nobody waits.</param>
/// <param name="time">The clock; the system's when left out.</param>
public sealed class DatabaseMigrationService(
    IServiceProvider services,
    ILogger<DatabaseMigrationService> logger,
    IAppPaths? paths = null,
    TimeProvider? time = null) : IHostedService
{
    /// <summary>How long a copy stays after the change it was made for.</summary>
    public static readonly TimeSpan Proof = TimeSpan.FromDays(14);

    /// <summary>How long after the start the database is looked through before a copy is deleted: not while everything else starts too.</summary>
    public static readonly TimeSpan ProofDelay = TimeSpan.FromMinutes(1);

    /// <summary>What is free on the drive of a folder; a test says something else.</summary>
    internal Func<string, long?> FreeSpace { get; init; } = UserFiles.FreeSpace;

    /// <summary>Goes on after the start where a copy is to be deleted.</summary>
    internal Task Proving { get; private set; } = Task.CompletedTask;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly CancellationTokenSource _ended = new();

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
        catch (Exception exception) when (IsOfTheDatabase(exception))
        {
            throw new DatabaseUnusableException(
                DatabaseProblem.IsDamage(exception)
                    ? $"The database '{path}' is damaged, or is none: {exception.Message} Nothing in it was changed. To go on without it, give the file another name; CapFrameX begins with an empty one then."
                    : $"The database '{path}' cannot be used: {exception.Message} Nothing in it was changed. Another program may have it open, or the drive is full.",
                ServiceExitCode.DatabaseUnusable,
                exception);
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _ended.CancelAsync();
        await Proving.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task PrepareAsync(CapFrameXDbContext context, string path, CancellationToken cancellationToken)
    {
        DatabaseCopies? copies = null;

        // SQLite creates the file, not the folder it belongs in, and on a first start nothing else
        // has created the data directory yet: on Linux that start ended here with "unable to open
        // database file". An in-memory database has no folder.
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
        {
            UserFiles.CreateFolder(directory);
            copies = new DatabaseCopies(path, FreeSpace);
            Try(copies.ClearUnfinished, "What was left of a copy of the database could not be removed.");
        }

        var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
        var known = context.Database.GetMigrations().ToArray();

        if (applied.Except(known).ToArray() is { Length: > 0 } unknown)
        {
            var ours = copies?.List().FirstOrDefault(copy => DatabaseCopies.Steps(copy) is { Count: > 0 } steps && !steps.Except(known).Any());

            throw new DatabaseUnusableException(
                $"The database '{path}' is from a later version of CapFrameX ({string.Join(", ", unknown)}), which this one must not write into. Nothing in it was changed. Install the later version again."
                + (ours is null ? string.Empty : $" Or go back to the copy '{ours.Path}', which is from before the update and which this version can use; what was captured since is not in it. {HowToUse(ours, path)}"),
                ours is null ? ServiceExitCode.DatabaseNewer : ServiceExitCode.DatabaseNewerWithCopy);
        }

        var pending = known.Except(applied).ToArray();

        if (pending.Length == 0)
        {
            logger.LogInformation("Database schema is up to date.");
        }
        else
        {
            await context.Database.OpenConnectionAsync(cancellationToken);

            try
            {
                var database = (SqliteConnection)context.Database.GetDbConnection();
                var copy = applied.Length > 0 && copies is not null ? CopyBefore(copies, database, path, applied, cancellationToken) : null;

                await ChangeAsync(context, database, path, applied, pending, copy, cancellationToken);
            }
            finally
            {
                await context.Database.CloseConnectionAsync();
            }
        }

        if (copies is not null)
        {
            await SettleAsync(context, copies, path);
        }
    }

    /// <summary>The copy from before this change: one that is made now, or that of an earlier start that did not get through with it.</summary>
    private DatabaseCopy? CopyBefore(
        DatabaseCopies copies, SqliteConnection database, string path, string[] applied, CancellationToken cancellationToken)
    {
        // Whoever holds this lock is gone: one service alone has this folder (ServiceInstance). Entity Framework waits for it without an end, so
        // that a service that was killed in the middle of a change would never start again.
        var holdsSomething = UserFiles.Access.Use(path, () =>
        {
            if (Sql.Number(database, "SELECT count(*) FROM sqlite_master WHERE name = '__EFMigrationsLock'") > 0)
            {
                Sql.Run(database, "DELETE FROM __EFMigrationsLock");
            }

            return Sql.Tables(database).Any(table => Sql.Number(database, $"SELECT EXISTS (SELECT 1 FROM {Sql.Quoted(table)})") > 0);
        });

        if (!holdsSomething)
        {
            return null;
        }

        try
        {
            // Some of the steps are through and the others are not. No version could work with the database since, so the copy has everything, and
            // one that was made now would have the form of neither version.
            if (copies.List().FirstOrDefault(copy => !copy.Done && DatabaseCopies.Steps(copy) is { } steps
                && steps.Count < applied.Length && !steps.Except(applied).Any()) is { } earlier)
            {
                logger.LogInformation("The update goes on changing the form of the database. The copy from before it is '{Copy}'.", earlier.Path);
                return earlier;
            }

            logger.LogInformation("This version changes the form of the database '{Database}'. It is copied before.", path);

            var watch = Stopwatch.StartNew();
            var made = UserFiles.Access.Use(path, () => copies.Make(
                database, _time.GetLocalNow().DateTime, percent => Say(ServiceStep.Copying, percent), cancellationToken));

            logger.LogInformation("The database as it was is in '{Copy}', copied in {Seconds:0.0} s.", made.Path, watch.Elapsed.TotalSeconds);
            return made;
        }
        catch (NoRoomException room)
        {
            var needed = Megabytes(room.Needed);
            Say(ServiceStep.Needs, needed);

            throw new DatabaseUnusableException(
                $"This version changes the form of the database '{path}', and makes a copy of it before. That needs {needed} MB on its drive, and {Megabytes(room.Free)} MB are free. The database was left as it is. Make room and start CapFrameX again.",
                ServiceExitCode.DatabaseNotCopied,
                room);
        }
        catch (Exception exception) when (IsOfTheDatabase(exception) && !DatabaseProblem.IsDamage(exception))
        {
            throw new DatabaseUnusableException(
                $"This version changes the form of the database '{path}', and makes a copy of it before. The copy could not be made: {exception.Message} The database was left as it is.",
                ServiceExitCode.DatabaseNotCopied,
                exception);
        }
    }

    private async Task ChangeAsync(
        CapFrameXDbContext context, SqliteConnection database, string path, string[] applied, string[] pending, DatabaseCopy? copy, CancellationToken cancellationToken)
    {
        logger.LogInformation("Applying {Count} database migration(s): {Migrations}.", pending.Length, pending);

        var watch = Stopwatch.StartNew();

        try
        {
            Say(ServiceStep.Changing, 0);

            using (new SqlWatch(database, goesOn => Say(ServiceStep.Changing, (long)goesOn.TotalMilliseconds), cancellationToken))
            {
                await context.Database.MigrateAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("The service ends while it changes the form of the database. The next start goes on with it.", exception, cancellationToken);
        }
        catch (Exception exception) when (copy is not null)
        {
            var through = (await context.Database.GetAppliedMigrationsAsync(CancellationToken.None)).Except(applied).Count();

            throw new DatabaseUnusableException(
                $"This version could not change the form of the database '{path}': {exception.Message} {through} of {pending.Length} steps are through, and every start tries the rest again. "
                + $"The database as it was before is in '{copy.Path}'. {HowToUse(copy, path)}{(copy.From is null ? " Then install the version from before the update." : $" Then install CapFrameX {copy.From}.")}",
                ServiceExitCode.DatabaseNotChanged,
                exception);
        }

        logger.LogInformation("The form of the database is that of this version after {Seconds:0.0} s.", watch.Elapsed.TotalSeconds);
    }

    /// <summary>
    /// The database is one of this version: it says so, which gives the next copy its name, and the copy that is there has done its duty for now.
    /// None of it is a reason not to start.
    /// </summary>
    private async Task SettleAsync(CapFrameXDbContext context, DatabaseCopies copies, string path)
    {
        if (paths is not null)
        {
            ServiceProgressFile.Clear(paths);
        }

        await context.Database.OpenConnectionAsync(CancellationToken.None);

        try
        {
            var database = (SqliteConnection)context.Database.GetDbConnection();
            DatabaseProblem.WaitAtMost(context, TimeSpan.FromSeconds(1));

            Try(() => UserFiles.Use(path, () =>
            {
                var stamp = DatabaseStamp.Read(database);

                // The user has made a copy his database again.
                if (stamp.Kind != DatabaseKind.Ordinary)
                {
                    DatabaseStamp.Write(database, DatabaseKind.Ordinary);
                }

                if (stamp.Version != DatabaseStamp.Current)
                {
                    DatabaseStamp.Write(database, DatabaseStamp.Current);
                }
            }), "The database could not be told which version works with it.");
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }

        Try(() =>
        {
            var there = copies.List();

            foreach (var copy in there.Where(copy => !copy.Done))
            {
                DatabaseCopies.ChangeIsDone(copy);
            }

            if (there.Where(IsOver).ToArray() is { Length: > 0 } over)
            {
                Proving = Task.Run(() => ProveAsync(path, over));
            }
        }, "The copy of the database from before the update could not be looked at.");
    }

    private bool IsOver(DatabaseCopy copy) => copy.Done && _time.GetUtcNow().UtcDateTime - copy.ModifiedUtc >= Proof;

    /// <summary>Looks through the database, which has worked for long enough, and deletes the copies from before if it is whole.</summary>
    private async Task ProveAsync(string path, IReadOnlyList<DatabaseCopy> over)
    {
        try
        {
            await Task.Delay(ProofDelay, _time, _ended.Token);

            var found = UserFiles.Access.Use(path, () =>
            {
                using var database = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
                database.Open();
                using var watch = new SqlWatch(database, null, _ended.Token);

                return Sql.Texts(database, "PRAGMA quick_check(1)");
            });

            if (found is not ["ok"])
            {
                logger.LogError("The database '{Database}' is damaged: {What}. The copy from before the last update stays: '{Copy}'.", path, string.Join(" ", found), over[0].Path);
                return;
            }

            foreach (var copy in over)
            {
                DatabaseCopies.Remove(copy);
                logger.LogInformation("The database has worked for {Days} days since the update. The copy from before it is deleted: '{Copy}'.", Proof.Days, copy.Path);
            }
        }
        catch (Exception) when (_ended.IsCancellationRequested)
        {
            // The next start does it.
        }
        catch (Exception exception) when (IsOfTheDatabase(exception))
        {
            logger.LogWarning(exception, "The copy of the database from before the last update stays: '{Copy}'.", over[0].Path);
        }
    }

    /// <summary>What the user does with a copy. The log beside the old database must not stay: SQLite would take it for that of the copy.</summary>
    private static string HowToUse(DatabaseCopy copy, string path)
    {
        var name = Path.GetFileName(path);

        return $"To use it, end CapFrameX, move '{name}' and, where they are there, '{name}-wal' and '{name}-shm' into another folder, and give '{Path.GetFileName(copy.Path)}' the name '{name}'.";
    }

    private void Say(ServiceStep step, long number)
    {
        if (paths is not null)
        {
            ServiceProgressFile.Say(paths, step, number);
        }
    }

    private void Try(Action work, string problem)
    {
        try
        {
            work();
        }
        catch (Exception exception) when (IsOfTheDatabase(exception))
        {
            logger.LogWarning(exception, "{Problem}", problem);
        }
    }

    // Rounded up: with exactly so much it works.
    private static long Megabytes(long bytes) => (bytes + (1 << 20) - 1) >> 20;

    private static bool IsOfTheDatabase(Exception exception) =>
        DatabaseProblem.Cause(exception) is not null || exception is IOException or UnauthorizedAccessException;
}
