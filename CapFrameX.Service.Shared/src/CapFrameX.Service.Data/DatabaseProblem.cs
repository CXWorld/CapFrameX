using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CapFrameX.Service.Data;

/// <summary>Why the database did not do what it was asked.</summary>
/// <param name="Message">In a sentence for the user.</param>
/// <param name="Lasts">Whether the next one would fare no better.</param>
public sealed record DatabaseProblem(string Message, bool Lasts)
{
    /// <summary>What SQLite says, in words; <c>null</c> where the exception is none of the database's.</summary>
    /// <param name="exception">What was thrown.</param>
    public static DatabaseProblem? Of(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return Cause(exception)?.SqliteErrorCode switch
        {
            null => null,
            Busy or Locked => new DatabaseProblem("Another program uses the database.", Lasts: false),
            Full => new DatabaseProblem("The drive the database is on is full.", Lasts: true),
            ReadOnly or CannotOpen => new DatabaseProblem("The database cannot be written.", Lasts: true),
            InputOutput or Corrupt or NoDatabase => new DatabaseProblem("The database is damaged, or its drive does not answer.", Lasts: true),
            TooBig => new DatabaseProblem("The capture is too long for the database.", Lasts: false),
            _ => new DatabaseProblem("The database did not take the capture.", Lasts: false),
        };
    }

    /// <summary>What SQLite threw, also where Entity Framework has wrapped it.</summary>
    /// <param name="exception">What was thrown.</param>
    public static SqliteException? Cause(Exception exception) =>
        exception as SqliteException ?? (exception as DbUpdateException)?.InnerException as SqliteException;

    /// <summary>Whether SQLite found something else in the file than a database that is whole.</summary>
    /// <param name="exception">What was thrown.</param>
    public static bool IsDamage(Exception exception) => Cause(exception)?.SqliteErrorCode is Corrupt or NoDatabase;

    /// <summary>Has the database wait only so long for another program that writes into it, with every statement and transaction of a context.</summary>
    /// <param name="context">The context.</param>
    /// <param name="patience">How long, in whole seconds.</param>
    public static void WaitAtMost(CapFrameXDbContext context, TimeSpan patience)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Database.SetCommandTimeout(patience);

        // The beginning of a transaction is no command of Entity Framework's, and it is where the waiting is.
        if (context.Database.GetDbConnection() is SqliteConnection connection)
        {
            connection.DefaultTimeout = (int)patience.TotalSeconds;
        }
    }

    // SQLite's result codes, which the provider does not name.
    private const int Busy = 5;
    private const int Locked = 6;
    private const int ReadOnly = 8;
    private const int InputOutput = 10;
    private const int Corrupt = 11;
    private const int Full = 13;
    private const int CannotOpen = 14;
    private const int TooBig = 18;
    private const int NoDatabase = 26;
}
