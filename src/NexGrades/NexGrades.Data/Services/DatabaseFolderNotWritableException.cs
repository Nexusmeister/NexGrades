namespace NexGrades.Data.Services;

/// <summary>
/// The database has to be migrated, but the gate file (see <see cref="MigrationGate"/>) could not be created next to it:
/// the disk is full, the folder is read-only or the device failed. No other program is the reason, so closing one
/// would not help. This start took no backup and changed nothing. The message is constant and names no path.
/// </summary>
/// <param name="innerException">Why the file could not be created.</param>
public sealed class DatabaseFolderNotWritableException(Exception innerException) : Exception(DefaultMessage, innerException)
{
    /// <summary>The constant diagnostic message.</summary>
    public const string DefaultMessage = "The database is waiting for a migration, but its folder cannot be written; nothing was changed.";
}
