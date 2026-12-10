using Microsoft.Data.Sqlite;

namespace NexGrades.Domain.Maintenance;

/// <summary>
/// Decides whether a freshly written backup copy is intact. It exists as a seam so the rejection of a damaged copy
/// can be tested without producing a corrupt SQLite file.
/// </summary>
public interface IDatabaseIntegrityCheck
{
    /// <summary>
    /// Checks the backup copy through the already open destination connection, before the copy gets its final name.
    /// </summary>
    /// <param name="connection">The open connection to the new backup file.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns><see langword="true"/> when the copy is intact; <see langword="false"/> rejects the backup.</returns>
    Task<bool> IsIntactAsync(SqliteConnection connection, CancellationToken cancellationToken = default);
}
