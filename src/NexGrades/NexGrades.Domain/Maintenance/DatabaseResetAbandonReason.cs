namespace NexGrades.Domain.Maintenance;

/// <summary>Why a scheduled database reset was abandoned, so the app can tell the user the likely cause.</summary>
public enum DatabaseResetAbandonReason
{
    /// <summary>The backup the marker names is gone, or the marker could not be read, so there is no safe copy.</summary>
    BackupMissing,

    /// <summary>The database file stayed in use (typically a second NexGrades window) and nothing was moved.</summary>
    FileInUse,

    /// <summary>A database file already exists next to the leftover of an interrupted reset, so it was not replaced.</summary>
    DatabaseExists,
}
