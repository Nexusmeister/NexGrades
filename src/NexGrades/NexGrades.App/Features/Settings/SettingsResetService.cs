using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Theming;

namespace NexGrades.App.Features.Settings;

/// <summary>
/// Returns the preferences kept in <c>settings.json</c> (theme, language, automatic update checks, beta channel) to
/// their defaults in one write. The database, backups and log files are not touched. <c>LastRunVersion</c> is kept
/// because it names the next backup, and <c>OnboardingState</c> is kept because it is progress, not a preference.
/// </summary>
/// <param name="store">Reads and writes <c>settings.json</c>.</param>
/// <param name="themeService">Shows the default theme at once.</param>
/// <param name="languageService">Learns that the default language is now stored, so a restart notice can show.</param>
/// <param name="logger">Logs a failure with a constant message and the exception type only.</param>
public sealed partial class SettingsResetService(
    IUserSettingsStore store,
    AppThemeService themeService,
    AppLanguageService languageService,
    ILogger<SettingsResetService> logger)
{
    /// <summary>
    /// Writes the default settings, then applies the default theme and records the default language. When the write
    /// fails nothing changes, in the file or in the running app.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reset before it writes.</param>
    /// <returns><see langword="true"/> when the settings were reset; <see langword="false"/> when they could not be written.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed write, whatever its cause, is reported to the user and must not crash the app.")]
    public async Task<bool> ResetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _ = await store.UpdateAsync(
                settings => new UserSettings { LastRunVersion = settings.LastRunVersion, OnboardingState = settings.OnboardingState },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogResetFailed(ex.GetType().Name);
            return false;
        }

        themeService.Apply(ThemePreference.System);
        languageService.MarkSaved(LanguagePreference.System);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The settings could not be reset: {ExceptionType}")]
    private partial void LogResetFailed(string exceptionType);
}
