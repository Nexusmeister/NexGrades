namespace NexGrades.Data.Services;

/// <summary>
/// The database has to be migrated, but another program still uses it: a second instance of the app is migrating, or
/// a migration lock was left behind and it cannot be proved that nobody holds it. This start took no backup and
/// changed nothing. The message is constant and carries no values, so it is safe in any log.
/// </summary>
/// <param name="innerException">What the last attempt ran into, if it was an exception.</param>
public sealed class DatabaseMigrationLockedException(Exception? innerException = null) : Exception(DefaultMessage, innerException)
{
    /// <summary>The constant diagnostic message.</summary>
    public const string DefaultMessage = "The database is waiting for a migration, but another program is still using it; nothing was changed.";
}
