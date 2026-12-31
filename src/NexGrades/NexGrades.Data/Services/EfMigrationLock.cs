using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;

namespace NexGrades.Data.Services;

/// <summary>
/// Removes the migration lock of a killed process. EF Core commits a row into <c>__EFMigrationsLock</c> before it
/// migrates a SQLite database and deletes it afterwards, so a process that dies in between leaves the row, and every
/// later migration waits for it without a limit (issue 376).
/// </summary>
/// <remarks>
/// <para>
/// The row says nothing about its owner, so its age is no proof. What proves that it is stale is that no other
/// process has the database open: EF Core keeps its connection open for as long as it holds the lock, and a
/// connection to a database in WAL mode holds a shared lock on the file until it closes, also between transactions.
/// So a connection that gets the file exclusively knows there is no owner. The row is deleted by that same
/// connection, so nobody can come in between. The operating system drops the file locks of a dead process, which is
/// why this also works after a kill.
/// </para>
/// <para>
/// In the other journal modes an idle connection holds no lock, so nothing can be proved and the row stays. EF Core
/// creates every database in WAL mode, and a backup copy keeps it.
/// </para>
/// </remarks>
internal static class EfMigrationLock
{
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    /// <summary>Looks for the lock row and removes it when nobody can be holding it.</summary>
    /// <param name="connectionString">The connection string of the database; its connections in this process must be closed.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Whether there was a lock and what became of it.</returns>
    public static async Task<EfMigrationLockState> ReleaseIfStaleAsync(string connectionString, CancellationToken cancellationToken)
    {
        // A pooled connection that is still open in this process would look like another user of the file.
        await using (var pooled = new SqliteConnection(connectionString))
        {
            SqliteConnection.ClearPool(pooled);
        }

        // ReadWrite never creates a file: EF Core must create it itself, or the database would not be in WAL mode.
        var ownConnectionString = new SqliteConnectionStringBuilder(connectionString)
        {
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 1,
        }.ToString();

        try
        {
            return !await HasLockRowAsync(ownConnectionString, cancellationToken)
                ? EfMigrationLockState.Free
                : await TryRemoveAsync(ownConnectionString, cancellationToken)
                    ? EfMigrationLockState.StaleRemoved
                    : EfMigrationLockState.Held;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteBusy or SqliteLocked)
        {
            return EfMigrationLockState.Held;
        }
    }

    private static async Task<bool> HasLockRowAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        return await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsLock';", cancellationToken) is > 0L
            && await ScalarAsync(connection, "SELECT COUNT(*) FROM \"__EFMigrationsLock\";", cancellationToken) is > 0L;
    }

    // Throws SQLITE_BUSY when any other connection has the database open.
    private static async Task<bool> TryRemoveAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        // Before anything reads the file: only then does WAL mode take the whole file exclusively on first use.
        _ = await ScalarAsync(connection, "PRAGMA locking_mode = EXCLUSIVE;", cancellationToken);
        if (await ScalarAsync(connection, "PRAGMA journal_mode;", cancellationToken) is not "wal")
        {
            return false;
        }

        _ = await ScalarAsync(connection, "BEGIN EXCLUSIVE; DELETE FROM \"__EFMigrationsLock\"; COMMIT;", cancellationToken);
        return true;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every caller passes a constant.")]
    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
