namespace NexGrades.App.Infrastructure;

/// <summary>
/// A scheduled database reset could not be finished at startup, because a file could not be deleted after the database
/// was moved aside. Nothing was migrated; the marker stays, so the next start resumes the reset, and the backup made
/// before the reset is kept. A database file still in use before it is moved does not raise this: that reset is
/// abandoned instead. <see cref="StartupFailureHandler"/> words this case for the user. The message is constant; the
/// cause is the inner exception.
/// </summary>
/// <param name="innerException">Why the reset failed.</param>
public sealed class DatabaseResetFailedException(Exception innerException) : Exception(DefaultMessage, innerException)
{
    /// <summary>The constant diagnostic message. It carries no path, so it is safe in any log.</summary>
    public const string DefaultMessage = "The scheduled database reset could not be applied; the migration did not run.";
}
