using System.Diagnostics.CodeAnalysis;
using System.IO;
using Microsoft.Extensions.Logging;
using NexGrades.App.Logging;
using NexGrades.Domain.Maintenance;

namespace NexGrades.App.Infrastructure;

/// <summary>
/// Schedules a reset of the app database from the running app: it backs the database up and writes the marker that
/// <see cref="StartupDatabaseMigrator"/> applies at the next start. The caller then restarts the app with
/// <see cref="IAppRestarter.RequestRestart"/>; the settings page does this, and so can the first-run flow.
/// </summary>
/// <param name="resetService">Takes the backup and writes the marker.</param>
/// <param name="databaseLocation">Where the database file is.</param>
/// <param name="backupLocation">Where the backup goes.</param>
/// <param name="settingsStore">Holds the version that last ran, which names the backup.</param>
/// <param name="loggerFactory">Creates the logger, and the local-only logger for the line that names the backup path.</param>
public sealed partial class DatabaseResetCoordinator(
    DatabaseResetService resetService,
    DatabaseLocation databaseLocation,
    DatabaseBackupLocation backupLocation,
    IUserSettingsStore settingsStore,
    ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<DatabaseResetCoordinator>();
    private readonly ILogger _localLogger = loggerFactory.CreateLogger(StartupDiagnostics.LocalOnlyCategory);

    /// <summary>
    /// Whether this database can be reset from the app: it must be a file and have a backup folder. A database that
    /// is not a file (for example an in-memory one) cannot, so the page offers no reset.
    /// </summary>
    public bool IsAvailable => databaseLocation.FilePath is not null && backupLocation.Directory is not null;

    /// <summary>
    /// Backs the database up and schedules the reset for the next start. Nothing is removed now. A failure at any
    /// step is logged by exception type only and leaves everything as it was.
    /// </summary>
    /// <param name="cancellationToken">Cancels the backup.</param>
    /// <returns>The full path of the backup, or <see langword="null"/> when the reset could not be scheduled.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever stops the backup or the marker must leave the data untouched and be reported to the user as a failed reset, not crash the app.")]
    public async Task<string?> ScheduleResetAsync(CancellationToken cancellationToken = default)
    {
        if (databaseLocation.FilePath is not { } databasePath || backupLocation.Directory is not { } backupDirectory)
        {
            LogNotAvailable(_logger);
            return null;
        }

        try
        {
            var previousVersion = await ReadLastRunVersionAsync(cancellationToken);
            var backupPath = await resetService.ScheduleResetAsync(databasePath, backupDirectory, previousVersion, cancellationToken);
            LogBackupLocation(_localLogger, backupPath);
            return backupPath;
        }
        catch (Exception ex)
        {
            // Only the type: the message can carry a path, which carries the Windows user name.
            LogScheduleFailed(_logger, ex.GetType().Name);
            return null;
        }
    }

    // The version only names the backup file, so an unreadable settings file does not stop the reset.
    private async Task<string?> ReadLastRunVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await settingsStore.LoadAsync(cancellationToken)).LastRunVersion;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogSettingsUnreadable(_logger, ex.GetType().Name);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The database cannot be reset from the app because it is not a file")]
    private static partial void LogNotAvailable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database backed up before the reset to {BackupPath}")]
    private static partial void LogBackupLocation(ILogger logger, string backupPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "The database reset could not be scheduled: {ExceptionType}")]
    private static partial void LogScheduleFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The settings file could not be read; the backup is named without a version: {ExceptionType}")]
    private static partial void LogSettingsUnreadable(ILogger logger, string exceptionType);
}
