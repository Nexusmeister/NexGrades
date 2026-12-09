namespace NexGrades.Domain.Maintenance;

/// <summary>What <see cref="DatabaseResetService.ApplyPendingResetAsync"/> did at startup.</summary>
public enum DatabaseResetOutcome
{
    /// <summary>No reset was scheduled; nothing was touched.</summary>
    NotPending,

    /// <summary>The database file was removed, so the app starts with an empty database.</summary>
    Applied,

    /// <summary>The scheduled reset was dropped and its marker removed because its backup is missing, the database file stayed in use before anything was moved, or a database already exists next to a stale partial reset; the data is kept.</summary>
    Abandoned,
}
