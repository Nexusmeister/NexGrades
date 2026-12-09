namespace NexGrades.Domain.Maintenance;

/// <summary>What <see cref="DatabaseResetService.ApplyPendingResetAsync"/> did at startup.</summary>
public enum DatabaseResetOutcome
{
    /// <summary>No reset was scheduled; nothing was touched.</summary>
    NotPending,

    /// <summary>The database file was removed, so the app starts with an empty database.</summary>
    Applied,

    /// <summary>The scheduled reset was dropped because its backup is missing; the data is kept.</summary>
    Abandoned,
}
