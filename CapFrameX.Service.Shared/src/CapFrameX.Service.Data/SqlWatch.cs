using System.Diagnostics;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace CapFrameX.Service.Data;

/// <summary>
/// Is asked by SQLite while a statement of a connection works, until it is disposed of. So a long one can say that it goes on, and be ended in the
/// middle, which a command of SQLite's cannot be otherwise.
/// </summary>
internal sealed class SqlWatch : IDisposable
{
    // So many steps of SQLite's machine are a few milliseconds.
    private const int StepsBetweenQuestions = 100_000;

    private static readonly TimeSpan BetweenWords = TimeSpan.FromMilliseconds(500);

    private readonly SqliteConnection _database;

    /// <summary>Begins to listen.</summary>
    /// <param name="database">The open connection.</param>
    /// <param name="goesOn">Hears twice a second for how long it has worked, while it does.</param>
    /// <param name="cancellationToken">Ends the statement, which fails with <c>SQLITE_INTERRUPT</c>; a transaction is rolled back as after any other error.</param>
    public SqlWatch(SqliteConnection database, Action<TimeSpan>? goesOn, CancellationToken cancellationToken)
    {
        _database = database;
        var watch = Stopwatch.StartNew();
        var next = BetweenWords;

        raw.sqlite3_progress_handler(database.Handle!, StepsBetweenQuestions, _ =>
        {
            if (watch.Elapsed >= next)
            {
                goesOn?.Invoke(watch.Elapsed);
                next = watch.Elapsed + BetweenWords;
            }

            return cancellationToken.IsCancellationRequested ? 1 : 0;
        }, null);
    }

    /// <inheritdoc />
    public void Dispose() => raw.sqlite3_progress_handler(_database.Handle!, 0, null, null);
}
