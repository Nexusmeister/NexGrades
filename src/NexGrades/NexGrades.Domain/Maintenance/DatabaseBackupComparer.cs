using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace NexGrades.Domain.Maintenance;

/// <summary>
/// Finds out whether anything was entered between two backups of the same database. After an update that did not
/// finish, the backup from before it is the one that can be updated again, but the teacher may have gone on working with
/// an older version of the app since. Recommending that backup would then cost everything entered in the meantime, so it
/// may only be recommended when this comparison proves that nothing is missing from it.
/// </summary>
/// <param name="logger">Receives exception types; never a path or database content.</param>
public sealed partial class DatabaseBackupComparer(ILogger<DatabaseBackupComparer> logger)
{
    private const string HistoryTable = "__EFMigrationsHistory";

    // Written by EF Core while it migrates, never by the app: its lock, and the copy of a table that it rebuilds.
    private const string LockTable = "__EFMigrationsLock";
    private const string RebuildPrefix = "ef_temp_";

    /// <summary>Compares two backups. It only reads them, and whatever cannot be proved counts as a difference.</summary>
    /// <param name="earlierPath">The earlier backup.</param>
    /// <param name="laterPath">The later backup.</param>
    /// <param name="cancellationToken">Cancels the comparison.</param>
    /// <returns>What is proved about the two.</returns>
    public async Task<DatabaseBackupComparison> CompareAsync(string earlierPath, string laterPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(earlierPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(laterPath);

        // A side file means that somebody opened the backup and may have changed it; it is not read here.
        if (HasSideFile(earlierPath) || HasSideFile(laterPath))
        {
            return DatabaseBackupComparison.RecordsMayDiffer;
        }

        try
        {
            await using var connection = new SqliteConnection("Data Source=file::memory:;Pooling=False");
            await connection.OpenAsync(cancellationToken);
            await AttachAsync(connection, earlierPath, "earlier", cancellationToken);
            await AttachAsync(connection, laterPath, "later", cancellationToken);

            return await HasSameSchemaAsync(connection, cancellationToken)
                ? DatabaseBackupComparison.SameSchema
                : await HasSameRecordsAsync(connection, cancellationToken)
                    ? DatabaseBackupComparison.SameRecords
                    : DatabaseBackupComparison.RecordsMayDiffer;
        }
        catch (SqliteException ex)
        {
            LogCompareFailed(ex.GetType().Name);
            return DatabaseBackupComparison.RecordsMayDiffer;
        }
    }

    private static bool HasSideFile(string path) => File.Exists(path + "-wal") || File.Exists(path + "-journal");

    // Immutable: SQLite then takes no locks and creates no -wal and -shm files in the backup folder.
    private static async Task AttachAsync(SqliteConnection connection, string path, string schema, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = schema == "earlier" ? "ATTACH DATABASE $uri AS earlier;" : "ATTACH DATABASE $uri AS later;";
        _ = command.Parameters.AddWithValue("$uri", new Uri(Path.GetFullPath(path)).AbsoluteUri + "?mode=ro&immutable=1");
        _ = await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> HasSameSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        static string Objects(string schema) => $"SELECT type, name, tbl_name, sql FROM {schema}.sqlite_master WHERE name NOT LIKE 'sqlite\\_%' ESCAPE '\\' AND tbl_name <> '{LockTable}'";

        return await HasSameRowsAsync(connection, Objects("earlier"), Objects("later"), cancellationToken)
            && await HasSameRowsAsync(connection, $"SELECT MigrationId FROM earlier.\"{HistoryTable}\"", $"SELECT MigrationId FROM later.\"{HistoryTable}\"", cancellationToken);
    }

    /// <summary>
    /// Whether every table holds the same rows in the columns that both backups have, and nothing in a table or column
    /// that only the later one has. A column that a migration added holds nothing but its default value until the app
    /// writes to it.
    /// </summary>
    private static async Task<bool> HasSameRecordsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var earlierTables = await ReadTablesAsync(connection, "earlier", cancellationToken);
        var laterTables = await ReadTablesAsync(connection, "later", cancellationToken);
        if (earlierTables.Except(laterTables, StringComparer.Ordinal).Any())
        {
            return false;
        }

        foreach (var table in laterTables)
        {
            var laterColumns = await ReadColumnsAsync(connection, "later", table, cancellationToken);
            var earlierColumns = await ReadColumnsAsync(connection, "earlier", table, cancellationToken);
            if (earlierColumns.Keys.Except(laterColumns.Keys, StringComparer.Ordinal).Any())
            {
                return false;
            }

            // Binary, because a case-insensitive column would hide a corrected name.
            var columns = string.Join(", ", earlierColumns.Keys.Select(c => $"{Quote(c)} COLLATE BINARY"));
            var isSame = earlierColumns.Count == 0
                ? await CountAsync(connection, $"SELECT COUNT(*) FROM later.{Quote(table)}", cancellationToken) == 0
                : await HasSameRowsAsync(connection, $"SELECT {columns} FROM earlier.{Quote(table)}", $"SELECT {columns} FROM later.{Quote(table)}", cancellationToken);
            if (!isSame)
            {
                return false;
            }

            foreach (var (column, defaultValue) in laterColumns.Where(c => !earlierColumns.ContainsKey(c.Key)))
            {
                var written = $"SELECT COUNT(*) FROM later.{Quote(table)} WHERE {Quote(column)} IS NOT NULL AND {Quote(column)} IS NOT ({defaultValue ?? "NULL"})";
                if (await CountAsync(connection, written, cancellationToken) > 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static async Task<List<string>> ReadTablesAsync(SqliteConnection connection, string schema, CancellationToken cancellationToken)
    {
        var tables = new List<string>();
        await using var command = CreateCommand(connection, $"SELECT name FROM {schema}.sqlite_master WHERE type = 'table'");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var name = reader.GetString(0);
            if (name is not (HistoryTable or LockTable)
                && !name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith(RebuildPrefix, StringComparison.Ordinal))
            {
                tables.Add(name);
            }
        }

        return tables;
    }

    // Each column with the SQL text of its default value; empty when the table does not exist.
    private static async Task<Dictionary<string, string?>> ReadColumnsAsync(SqliteConnection connection, string schema, string table, CancellationToken cancellationToken)
    {
        var columns = new Dictionary<string, string?>(StringComparer.Ordinal);
        await using var command = CreateCommand(connection, $"PRAGMA {schema}.table_info({Quote(table)})");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(1), await reader.IsDBNullAsync(4, cancellationToken) ? null : reader.GetString(4));
        }

        return columns;
    }

    // The count as well, because EXCEPT ignores how often a row occurs.
    private static async Task<bool> HasSameRowsAsync(SqliteConnection connection, string earlier, string later, CancellationToken cancellationToken) =>
        await CountAsync(
            connection,
            $"""
            SELECT (SELECT COUNT(*) FROM ({earlier} EXCEPT {later}))
                 + (SELECT COUNT(*) FROM ({later} EXCEPT {earlier}))
                 + ABS((SELECT COUNT(*) FROM ({earlier})) - (SELECT COUNT(*) FROM ({later})))
            """,
            cancellationToken) == 0;

    private static async Task<long> CountAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand(connection, sql);
        return (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Table and column names cannot be parameters. They come from the schema of the app's own backup and are quoted.")]
    private static SqliteCommand CreateCommand(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    // Only the type is logged: the exception message may name a path or a table.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Two database backups could not be compared: {ExceptionType}")]
    private partial void LogCompareFailed(string exceptionType);
}
