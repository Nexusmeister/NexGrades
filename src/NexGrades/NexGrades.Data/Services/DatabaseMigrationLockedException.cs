namespace NexGrades.Data.Services;

/// <summary>
/// Another program uses the database in a way that this start cannot go on with: it keeps the file locked, a second
/// instance of the app is migrating, or a migration lock was left behind and it cannot be proved that nobody holds it.
/// This start took no backup and changed nothing. The message is constant and carries no values, so it is safe in any log.
/// </summary>
/// <param name="innerException">What the last attempt ran into, if it was an exception.</param>
public sealed class DatabaseMigrationLockedException(Exception? innerException = null) : Exception(DefaultMessage, innerException)
{
    /// <summary>The constant diagnostic message.</summary>
    public const string DefaultMessage = "Another program is still using the database; nothing was changed.";
}
