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
/// EF Core creates every database in WAL mode, but a database tool can change that, and in the other journal modes an
/// idle connection holds no lock. Windows can still prove it: a file opened without sharing is a file nobody else has
/// open. The row that was read before that moment then has no owner, and it cannot get one, because a lock can only be
/// taken while there is no row. So exactly that row, recognised by its timestamp, is deleted afterwards. Other systems
/// have no such proof, and the row stays.
/// </para>
/// </remarks>
internal static class EfMigrationLock
{
    /// <summary>Looks for the lock row and removes it when nobody can be holding it.</summary>
    /// <param name="connectionString">The connection string of the database; its connections in this process must be closed.</param>
    /// <param name="databasePath">The path of the same database; the file exists.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Whether there was a lock and what became of it. An answer that is not possible yet counts as held.</returns>
    public static async Task<EfMigrationLockState> ReleaseIfStaleAsync(string connectionString, string databasePath, CancellationToken cancellationToken)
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
            var (timestamp, isWal) = await ReadAsync(ownConnectionString, cancellationToken);
            if (timestamp is null)
            {
                return EfMigrationLockState.Free;
            }

            var removed = isWal
                ? await TryRemoveInWalModeAsync(ownConnectionString, cancellationToken)
                : await TryRemoveOutsideWalModeAsync(ownConnectionString, databasePath, timestamp, cancellationToken);
            return removed ? EfMigrationLockState.StaleRemoved : EfMigrationLockState.Held;
        }
        catch (SqliteException ex) when (SqliteFileState.IsInUse(ex) || SqliteFileState.IsLastUserStillEnding(ex))
        {
            return EfMigrationLockState.Held;
        }
    }

    // The timestamp of the lock row, or null when there is none.
    private static async Task<(string? Timestamp, bool IsWal)> ReadAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var hasTable = await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsLock';", cancellationToken) is > 0L;
        var timestamp = hasTable
            ? await ScalarAsync(connection, "SELECT CAST(\"Timestamp\" AS TEXT) FROM \"__EFMigrationsLock\" LIMIT 1;", cancellationToken) as string
            : null;
        return (timestamp, await IsWalAsync(connection, cancellationToken));
    }

    // Throws SQLITE_BUSY when any other connection has the database open.
    private static async Task<bool> TryRemoveInWalModeAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        // Before anything reads the file: only then does WAL mode take the whole file exclusively on first use.
        _ = await ScalarAsync(connection, "PRAGMA locking_mode = EXCLUSIVE;", cancellationToken);
        if (!await IsWalAsync(connection, cancellationToken))
        {
            return false;
        }

        _ = await ScalarAsync(connection, "BEGIN EXCLUSIVE; DELETE FROM \"__EFMigrationsLock\"; COMMIT;", cancellationToken);
        return true;
    }

    private static async Task<bool> TryRemoveOutsideWalModeAsync(string connectionString, string databasePath, string timestamp, CancellationToken cancellationToken)
    {
        if (!IsOpenNowhere(databasePath))
        {
            return false;
        }

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM \"__EFMigrationsLock\" WHERE CAST(\"Timestamp\" AS TEXT) = $timestamp;";
        _ = command.Parameters.AddWithValue("$timestamp", timestamp);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    private static bool IsOpenNowhere(string databasePath)
    {
        // Elsewhere the sharing mode is only a convention between .NET processes, which SQLite does not follow.
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var file = new FileStream(databasePath, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<bool> IsWalAsync(SqliteConnection connection, CancellationToken cancellationToken) =>
        await ScalarAsync(connection, "PRAGMA journal_mode;", cancellationToken) is "wal";

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every caller passes a constant.")]
    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
