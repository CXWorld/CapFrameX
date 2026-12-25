using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Core.Platform;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace CapFrameX.Service.Data;

/// <summary>A copy of the database that the service made.</summary>
/// <param name="Path">The file.</param>
/// <param name="From">The version that worked with the database before, where one had said so.</param>
/// <param name="Done">Whether the change it was made for is through.</param>
/// <param name="ModifiedUtc">When it was made, or with <paramref name="Done"/> when the change was through.</param>
internal sealed record DatabaseCopy(string Path, Version? From, bool Done, DateTime ModifiedUtc);

/// <summary>There is not enough room on the drive for a copy.</summary>
/// <param name="needed">What it takes, in bytes.</param>
/// <param name="free">What there is.</param>
internal sealed class NoRoomException(long needed, long free) : Exception
{
    public long Needed { get; } = needed;

    public long Free { get; } = free;
}

/// <summary>
/// The copies of the database the service makes before an update changes its form (the owner, 2026-12-25). They lie beside it, with the version it is
/// from and the date in their name.
/// </summary>
/// <remarks>
/// A file is one of them by its name and by its head (<see cref="DatabaseStamp"/>), which a copy gets when it is whole: whatever else lies there is
/// nobody's but the user's, and is neither replaced nor deleted. Until then it has another name, and is cleared away if it stays behind.
/// </remarks>
/// <param name="database">The database.</param>
/// <param name="freeSpace">What is free on the drive of a folder, where that can be found out.</param>
internal sealed partial class DatabaseCopies(string database, Func<string, long?> freeSpace)
{
    /// <summary>What has to stay free on the drive beside the copy, for the change itself and for what else is written.</summary>
    public const long Reserve = 32L << 20;

    private const string Unfinished = ".tmp";

    // 4 MB with SQLite's usual pages: often enough to say how far it is, and to stop.
    private const int PagesAtOnce = 1024;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly string _folder = Path.GetDirectoryName(database)!;

    /// <summary>Those there are, the latest first.</summary>
    public IReadOnlyList<DatabaseCopy> List() =>
    [
        .. UserFiles.List(_folder, "capframex-copy-*.db")
            .Where(file => Whole().IsMatch(Path.GetFileName(file)))
            .Select(Look)
            .OfType<DatabaseCopy>()
            .OrderByDescending(copy => copy.ModifiedUtc),
    ];

    /// <summary>Clears away what is left of copies that were never whole.</summary>
    public void ClearUnfinished()
    {
        foreach (var file in UserFiles.List(_folder, $"capframex-copy-*{Unfinished}*").Where(file => Part().IsMatch(Path.GetFileName(file))))
        {
            UserFiles.Delete(file);
        }
    }

    /// <summary>The steps of its form a copy has behind it.</summary>
    /// <param name="copy">The copy.</param>
    /// <returns><c>null</c> where it cannot be read.</returns>
    public static IReadOnlyList<string>? Steps(DatabaseCopy copy)
    {
        try
        {
            return With(copy.Path, connection => Sql.Texts(connection, "SELECT MigrationId FROM __EFMigrationsHistory"));
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Makes one, and removes those from before it once it is whole.</summary>
    /// <param name="source">The open database.</param>
    /// <param name="today">The date for its name.</param>
    /// <param name="tell">Hears how far it is, in percent.</param>
    /// <param name="cancellationToken">Ends it; nothing is left of it then.</param>
    /// <exception cref="NoRoomException">The drive has too little room.</exception>
    public DatabaseCopy Make(SqliteConnection source, DateTime today, Action<int> tell, CancellationToken cancellationToken)
    {
        var needed = (Sql.Number(source, "PRAGMA page_count") * Sql.Number(source, "PRAGMA page_size")) + Reserve;

        if (freeSpace(_folder) is { } free && free < needed)
        {
            throw new NoRoomException(needed, free);
        }

        var name = Name(DatabaseStamp.Read(source).Version, today);
        var part = name + Unfinished;

        try
        {
            UserFiles.CreateLike(part, database);
            With(part, target =>
            {
                Copy(source, target, tell, cancellationToken);
                RequireTheSame(source, target);
                DatabaseStamp.Write(target, DatabaseKind.CopyOfUnfinishedChange);

                return true;
            });
            UserFiles.Move(part, name);
        }
        catch
        {
            TryClearUnfinished();
            throw;
        }

        // Not before: there is never a moment without one.
        foreach (var other in List().Where(other => !string.Equals(other.Path, name, StringComparison.OrdinalIgnoreCase)))
        {
            UserFiles.Delete(other.Path);
        }

        return Look(name) ?? throw new IOException($"The copy '{name}' cannot be read.");
    }

    /// <summary>The change a copy was made for is through. From now on it has to prove itself.</summary>
    /// <param name="copy">The copy.</param>
    public static void ChangeIsDone(DatabaseCopy copy) => With(copy.Path, connection =>
    {
        DatabaseStamp.Write(connection, DatabaseKind.CopyOfDoneChange);

        return true;
    });

    /// <summary>Deletes one.</summary>
    /// <param name="copy">The copy.</param>
    public static void Remove(DatabaseCopy copy) => UserFiles.Delete(copy.Path);

    private static DatabaseCopy? Look(string path) =>
        DatabaseStamp.Read(path) is { Kind: not DatabaseKind.Ordinary } stamp && UserFiles.Look(path) is { } file
            ? new DatabaseCopy(path, stamp.Version, stamp.Kind == DatabaseKind.CopyOfDoneChange, file.ModifiedUtc)
            : null;

    /// <summary>A name that is free, or that of one of our own.</summary>
    private string Name(Version? from, DateTime today)
    {
        var stem = string.Create(CultureInfo.InvariantCulture, $"capframex-copy-{(from is null ? string.Empty : $"{from}-")}{today:yyyy-MM-dd}");

        for (var number = 1; ; number++)
        {
            var path = Path.Combine(_folder, number == 1 ? $"{stem}.db" : string.Create(CultureInfo.InvariantCulture, $"{stem}-{number}.db"));

            if ((!UserFiles.Exists(path) && !UserFiles.FolderExists(path)) || Look(path) is not null)
            {
                return path;
            }
        }
    }

    /// <summary>
    /// Page by page through SQLite, which takes what is still in the log beside the database with it. A damaged page is copied like the others: the
    /// copy is what there was, and no reason to stop.
    /// </summary>
    internal static void Copy(SqliteConnection source, SqliteConnection target, Action<int> tell, CancellationToken cancellationToken)
    {
        var copying = raw.sqlite3_backup_init(target.Handle!, "main", source.Handle!, "main");

        if (copying.IsInvalid)
        {
            throw Error(target);
        }

        var waited = TimeSpan.Zero;
        var said = -1;

        using (copying)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var result = raw.sqlite3_backup_step(copying, PagesAtOnce);

                if (result is raw.SQLITE_BUSY or raw.SQLITE_LOCKED && waited < Patience)
                {
                    Thread.Sleep(50);
                    waited += TimeSpan.FromMilliseconds(50);
                    continue;
                }

                if (result is not (raw.SQLITE_OK or raw.SQLITE_DONE))
                {
                    throw new SqliteException(raw.sqlite3_errstr(result).utf8_to_string(), result & 0xFF, result);
                }

                var pages = Math.Max(1, raw.sqlite3_backup_pagecount(copying));
                var percent = (int)(100L * (pages - raw.sqlite3_backup_remaining(copying)) / pages);

                if (percent != said)
                {
                    tell(said = percent);
                }

                if (result == raw.SQLITE_DONE)
                {
                    break;
                }
            }

            // The last of it is written here.
            if (raw.sqlite3_backup_finish(copying) != raw.SQLITE_OK)
            {
                throw Error(target);
            }
        }
    }

    internal static void RequireTheSame(SqliteConnection source, SqliteConnection target)
    {
        var tables = Sql.Tables(source);

        if (!tables.SequenceEqual(Sql.Tables(target)))
        {
            throw new IOException("The copy has other tables than the database.");
        }

        foreach (var count in tables.Select(table => $"SELECT count(*) FROM {Sql.Quoted(table)}"))
        {
            if (Sql.Number(source, count) != Sql.Number(target, count))
            {
                throw new IOException("The copy has not as much in it as the database.");
            }
        }
    }

    private static SqliteException Error(SqliteConnection connection) => new(
        raw.sqlite3_errmsg(connection.Handle!).utf8_to_string(), raw.sqlite3_errcode(connection.Handle!), raw.sqlite3_extended_errcode(connection.Handle!));

    /// <summary>Does something with a copy that is there, with the user's rights from the opening to the end.</summary>
    private static T With<T>(string path, Func<SqliteConnection, T> work) => UserFiles.Access.Use(path, () =>
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString());

        connection.Open();

        return work(connection);
    });

    private void TryClearUnfinished()
    {
        try
        {
            ClearUnfinished();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next start does it. What went wrong before is what counts.
        }
    }

    [GeneratedRegex(@"^capframex-copy-(\d+\.\d+\.\d+\.\d+-)?\d{4}-\d\d-\d\d(-\d+)?\.db$", RegexOptions.CultureInvariant)]
    private static partial Regex Whole();

    [GeneratedRegex(@"^capframex-copy-(\d+\.\d+\.\d+\.\d+-)?\d{4}-\d\d-\d\d(-\d+)?\.db\.tmp(-journal|-wal|-shm)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Part();
}
