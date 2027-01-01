namespace NexGrades.Domain.Maintenance;

/// <summary>How a later backup of a database relates to an earlier one. See <see cref="DatabaseBackupComparer"/>.</summary>
public enum DatabaseBackupComparison
{
    /// <summary>
    /// It was not proved that nothing was entered in between: records differ, or the backups cannot be compared. Both
    /// backups may matter.
    /// </summary>
    RecordsMayDiffer,

    /// <summary>A migration changed the schema in between, but every record is the same. The earlier backup loses nothing.</summary>
    SameRecords,

    /// <summary>
    /// The schema and the applied migrations are the same, so no migration left anything half done in between. The later
    /// backup can do whatever the earlier one can, and holds the newest records.
    /// </summary>
    SameSchema,
}
