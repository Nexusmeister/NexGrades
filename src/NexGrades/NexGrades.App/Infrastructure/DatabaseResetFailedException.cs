namespace NexGrades.App.Infrastructure;

/// <summary>
/// A scheduled database reset could not be carried out at startup, because the database file stayed in use or could
/// not be removed. Nothing was migrated; the marker stays, so the next start tries again, and the backup made before
/// the reset is kept. <see cref="StartupFailureHandler"/> words this case for the user. The message is constant; the
/// cause is the inner exception.
/// </summary>
/// <param name="innerException">Why the reset failed.</param>
public sealed class DatabaseResetFailedException(Exception innerException) : Exception(DefaultMessage, innerException)
{
    /// <summary>The constant diagnostic message. It carries no path, so it is safe in any log.</summary>
    public const string DefaultMessage = "The scheduled database reset could not be applied; the migration did not run.";
}
