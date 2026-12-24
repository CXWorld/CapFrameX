using System.Data.Common;
using CapFrameX.Service.Core.Platform;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CapFrameX.Service.Data;

/// <summary>
/// Has SQLite open its files with the rights that are due there (<see cref="UserFiles"/>).
/// </summary>
/// <remarks>
/// The database is a file of the user's like the others, and SQLite has more than one: the log beside it (<c>-wal</c>, <c>-shm</c>) comes with
/// the first statement and goes with the last connection. It opens and deletes them by their names, on the thread that asks. So it is every
/// opening, statement and end that is done here instead of by Entity Framework.
/// </remarks>
public sealed class UserFileInterceptor : IDbConnectionInterceptor, IDbCommandInterceptor, IDbTransactionInterceptor
{
    /// <summary>The only one; it knows nothing.</summary>
    public static UserFileInterceptor Instance { get; } = new();

    private UserFileInterceptor()
    {
    }

    /// <inheritdoc />
    public InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        UserFiles.Use(connection.DataSource, connection.Open);

        return InterceptionResult.Suppress();
    }

    /// <inheritdoc />
    public async ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        await UserFiles.UseAsync(connection.DataSource, () => connection.OpenAsync(cancellationToken));

        return InterceptionResult.Suppress();
    }

    /// <inheritdoc />
    public InterceptionResult ConnectionClosing(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        UserFiles.Use(connection.DataSource, connection.Close);

        return InterceptionResult.Suppress();
    }

    /// <inheritdoc />
    public async ValueTask<InterceptionResult> ConnectionClosingAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        await UserFiles.UseAsync(connection.DataSource, connection.CloseAsync);

        return InterceptionResult.Suppress();
    }

    /// <inheritdoc />
    public InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result) =>
        result.HasResult ? result : InterceptionResult<DbDataReader>.SuppressWithResult(As(command.Connection, command.ExecuteReader));

    /// <inheritdoc />
    public async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) =>
        result.HasResult
            ? result
            : InterceptionResult<DbDataReader>.SuppressWithResult(await AsAsync(command.Connection, () => command.ExecuteReaderAsync(cancellationToken)));

    /// <inheritdoc />
    public InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result) =>
        result.HasResult ? result : InterceptionResult<int>.SuppressWithResult(As(command.Connection, command.ExecuteNonQuery));

    /// <inheritdoc />
    public async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        result.HasResult
            ? result
            : InterceptionResult<int>.SuppressWithResult(await AsAsync(command.Connection, () => command.ExecuteNonQueryAsync(cancellationToken)));

    /// <inheritdoc />
    public InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result) =>
        result.HasResult ? result : InterceptionResult<object>.SuppressWithResult(As(command.Connection, command.ExecuteScalar)!);

    /// <inheritdoc />
    public async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default) =>
        result.HasResult
            ? result
            : InterceptionResult<object>.SuppressWithResult((await AsAsync(command.Connection, () => command.ExecuteScalarAsync(cancellationToken)))!);

    /// <inheritdoc />
    public InterceptionResult<DbTransaction> TransactionStarting(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result) =>
        result.HasResult
            ? result
            : InterceptionResult<DbTransaction>.SuppressWithResult(As(connection, () => connection.BeginTransaction(eventData.IsolationLevel)));

    /// <inheritdoc />
    public async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default) =>
        result.HasResult
            ? result
            : InterceptionResult<DbTransaction>.SuppressWithResult(
                await AsAsync(connection, () => connection.BeginTransactionAsync(eventData.IsolationLevel, cancellationToken).AsTask()));

    /// <inheritdoc />
    public InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        UserFiles.Use(File(transaction.Connection), transaction.Commit);

        return InterceptionResult.Suppress();
    }

    /// <inheritdoc />
    public async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        await UserFiles.UseAsync(File(transaction.Connection), () => transaction.CommitAsync(cancellationToken));

        return InterceptionResult.Suppress();
    }

    /// <inheritdoc />
    public InterceptionResult TransactionRollingBack(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        UserFiles.Use(File(transaction.Connection), transaction.Rollback);

        return InterceptionResult.Suppress();
    }

    /// <inheritdoc />
    public async ValueTask<InterceptionResult> TransactionRollingBackAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (result.IsSuppressed)
        {
            return result;
        }

        await UserFiles.UseAsync(File(transaction.Connection), () => transaction.RollbackAsync(cancellationToken));

        return InterceptionResult.Suppress();
    }

    private static string File(DbConnection? connection) => connection?.DataSource ?? string.Empty;

    private static T As<T>(DbConnection? connection, Func<T> work) => UserFiles.Access.Use(File(connection), work);

    private static Task<T> AsAsync<T>(DbConnection? connection, Func<Task<T>> work) => UserFiles.Access.UseAsync(File(connection), work);
}
