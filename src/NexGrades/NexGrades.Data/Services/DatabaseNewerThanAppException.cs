namespace NexGrades.Data.Services;

/// <summary>
/// The database has a migration this version of the app does not know, so a newer version used it. The app must not
/// open it: it would read the data without knowing what the newer schema means and could show wrong averages.
/// Nothing was written. The message is constant and carries no values, so it is safe in any log.
/// </summary>
public sealed class DatabaseNewerThanAppException() : Exception(DefaultMessage)
{
    /// <summary>The constant diagnostic message.</summary>
    public const string DefaultMessage = "The database was last used by a newer version of the app; nothing was changed.";
}
