using Microsoft.Data.Sqlite;
using NexGrades.Domain.Maintenance;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// An <see cref="IDatabaseIntegrityCheck"/> with a fixed answer that records the file it was asked to check, so a test
/// can reject a backup without producing a corrupt SQLite file.
/// </summary>
/// <param name="isIntact">What the check answers.</param>
internal sealed class FakeIntegrityCheck(bool isIntact) : IDatabaseIntegrityCheck
{
    /// <summary>The <see cref="SqliteConnection.DataSource"/> of every connection the check was asked about.</summary>
    public List<string> CheckedDataSources { get; } = [];

    public Task<bool> IsIntactAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
    {
        CheckedDataSources.Add(connection.DataSource);
        return Task.FromResult(isIntact);
    }
}
