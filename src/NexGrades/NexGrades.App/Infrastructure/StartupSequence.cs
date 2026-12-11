using System.Diagnostics.CodeAnalysis;

namespace NexGrades.App.Infrastructure;

/// <summary>
/// Runs the startup steps in their binding order, releases the database scope, and hands any failure to
/// <see cref="IStartupSteps.ReportFailure"/>. One try covers every step, including creating the host, so a failure at
/// any point is reported once.
/// </summary>
/// <param name="steps">The steps to run.</param>
public sealed class StartupSequence(IStartupSteps steps)
{
    /// <summary>
    /// Runs startup. The order is binding: the language is applied before anything formats a date or text, the
    /// legacy database is relocated before any connection opens the file, and migrations run before the Active year
    /// is bootstrapped. Never throws: a failure is reported through <see cref="IStartupSteps.ReportFailure"/>.
    /// Nothing here uses <c>ConfigureAwait(false)</c>, because <see cref="IStartupSteps.StartHostAsync"/> must run
    /// on the UI thread.
    /// </summary>
    /// <returns>A task that completes when startup has succeeded or failed.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any startup failure, whatever its type, must end in the error dialog and a non-zero exit instead of an unhandled exception.")]
    public async Task RunAsync()
    {
        try
        {
            try
            {
                steps.CreateHost();
                steps.InitializeDiagnostics();
                await steps.InitializeLanguageAsync();
                steps.ApplyLanguage();
                steps.RelocateLegacyDatabase();
                await steps.MigrateDatabaseAsync();
                await steps.EnsureActiveYearAsync();
                await steps.ApplyThemeAsync();
                await steps.StartHostAsync();
                steps.RecordSuccess();
            }
            finally
            {
                await steps.ReleaseDatabaseScopeAsync();
            }
        }
        catch (Exception ex)
        {
            steps.ReportFailure(ex);
        }
        finally
        {
            steps.EndStartupActivity();
        }
    }
}
