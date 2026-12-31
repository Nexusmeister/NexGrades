namespace NexGrades.Data.Services;

/// <summary>What <see cref="EfMigrationLock"/> found.</summary>
internal enum EfMigrationLockState
{
    /// <summary>There is no lock row.</summary>
    Free,

    /// <summary>There was a lock row that nobody held; it is gone now.</summary>
    StaleRemoved,

    /// <summary>There is a lock row, and somebody holds it or it cannot be proved that nobody does.</summary>
    Held,
}
