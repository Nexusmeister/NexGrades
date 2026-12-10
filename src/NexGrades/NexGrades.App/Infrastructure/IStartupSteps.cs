namespace NexGrades.App.Infrastructure;

/// <summary>
/// The individual steps of application startup, run in a fixed order by <see cref="StartupSequence"/>. Splitting
/// them from the order makes the order, the cleanup and the failure handling testable without WPF or a real host.
/// </summary>
/// <remarks>
/// <see cref="InitializeDiagnostics"/> and <see cref="ApplyLanguage"/> are synchronous on purpose.
/// <c>CultureInfo.Current*</c> and <c>Activity.Current</c> are async-local values: a change made inside an async
/// method is reverted when that method returns to its caller, so a step that sets them must not be async.
/// </remarks>
public interface IStartupSteps
{
    /// <summary>Builds the application host. Every later step needs it.</summary>
    void CreateHost();

    /// <summary>
    /// Writes the startup log lines, sets up telemetry (a failure there only disables telemetry) and starts the
    /// <c>App.Startup</c> activity. Synchronous so the activity stays the current one for the following steps.
    /// </summary>
    void InitializeDiagnostics();

    /// <summary>Loads the saved language preference and resolves the cultures to apply.</summary>
    Task InitializeLanguageAsync();

    /// <summary>
    /// Applies the resolved cultures to the process and logs when the WPF language default could not be
    /// overridden. Synchronous so the culture stays set for the rest of startup and the window created later.
    /// </summary>
    void ApplyLanguage();

    /// <summary>
    /// Moves a database from an older location to the current one. Does nothing when the database location is
    /// overridden. Must happen before any connection opens the database file.
    /// </summary>
    void RelocateLegacyDatabase();

    /// <summary>Backs up an existing database and applies pending migrations; a failed backup stops the start.</summary>
    Task MigrateDatabaseAsync();

    /// <summary>Creates the Active school year if none exists. Needs the migrated schema.</summary>
    Task EnsureActiveYearAsync();

    /// <summary>Applies the saved theme, so the window opens in it without a flash.</summary>
    Task ApplyThemeAsync();

    /// <summary>Starts the host, which shows the main window. Must run on the UI thread.</summary>
    Task StartHostAsync();

    /// <summary>Records the successful start: the outcome tag on the startup activity and the startup duration.</summary>
    void RecordSuccess();

    /// <summary>Releases the database scope used by the migration and bootstrap steps; does nothing if none was created.</summary>
    ValueTask ReleaseDatabaseScopeAsync();

    /// <summary>
    /// Logs the failure, shows the error dialog once and ends the process with a non-zero exit code. Must work at
    /// every stage, including before the host exists.
    /// </summary>
    /// <param name="exception">The startup failure.</param>
    void ReportFailure(Exception exception);

    /// <summary>Ends the <c>App.Startup</c> activity, if one was started. Runs after success and failure alike.</summary>
    void EndStartupActivity();
}
