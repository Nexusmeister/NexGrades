using Microsoft.Data.Sqlite;

namespace NexGrades.Domain.Maintenance;

/// <summary>
/// The production integrity check: SQLite's <c>PRAGMA quick_check</c>, which is intact when it answers <c>ok</c>.
/// </summary>
internal sealed class SqliteQuickCheck : IDatabaseIntegrityCheck
{
    /// <inheritdoc />
    public async Task<bool> IsIntactAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA quick_check;";
        var result = await check.ExecuteScalarAsync(cancellationToken) as string;
        return string.Equals(result, "ok", StringComparison.Ordinal);
    }
}
