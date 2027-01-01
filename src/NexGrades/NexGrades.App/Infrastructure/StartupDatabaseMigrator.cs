using System.Diagnostics.CodeAnalysis;
using System.IO;
using Microsoft.Extensions.Logging;
using NexGrades.App.Logging;
using NexGrades.Data.Services;
using NexGrades.Domain.Maintenance;
using NexGrades.Domain.Onboarding;

namespace NexGrades.App.Infrastructure;

/// <summary>
/// The startup step that first applies a scheduled database reset, then brings the database schema up to date, taking
/// a backup first whenever an existing database is about to be migrated (typically the first start after an update).
/// An abandoned reset (backup missing, database file in use, or a database already present) lets the start continue;
/// only a reset that could not be finished after the database was moved aside fails the start with
/// <see cref="DatabaseResetFailedException"/>, before anything is migrated. If the backup fails, nothing is migrated and the
/// start fails with <see cref="DatabaseBackupFailedException"/>; if the migration fails after a backup, the start fails
/// with <see cref="DatabaseMigrationFailedException"/>, which names the backup. A database from a newer version of the app
/// fails the start with <see cref="DatabaseNewerThanAppException"/> before any backup or migration; a scheduled reset is
/// applied before that check, so it still gets a user out of this state. A database that another program keeps using while
/// a migration is due fails the start with <see cref="DatabaseMigrationLockedException"/>, also before any backup. After a successful start against the
/// default database, the running version is remembered so the next backup can be named after it.
/// </summary>
/// <param name="resetService">Applies a database reset scheduled by the previous run, before anything opens the file.</param>
/// <param name="migrationService">Applies the pending migrations and calls the backup step before them.</param>
/// <param name="backupService">Takes the backup.</param>
/// <param name="backupMarker">Remembers the backup from before a migration until that migration has finished.</param>
/// <param name="backupComparer">Decides whether that backup still holds everything.</param>
/// <param name="backupLocation">Where backups go; no backup is taken when it has no folder.</param>
/// <param name="databaseLocation">Whether the database is the default one, whose version is remembered.</param>
/// <param name="settingsStore">Holds the version that last ran.</param>
/// <param name="loggerFactory">Creates the logger, and the local-only logger for lines that name the backup path.</param>
/// <param name="resetOutcome">Receives what the reset step did, so an abandoned reset can be shown to the user after the window opens.</param>
public sealed partial class StartupDatabaseMigrator(
    DatabaseResetService resetService,
    DatabaseMigrationService migrationService,
    DatabaseBackupService backupService,
    MigrationBackupMarker backupMarker,
    DatabaseBackupComparer backupComparer,
    DatabaseBackupLocation backupLocation,
    DatabaseLocation databaseLocation,
    IUserSettingsStore settingsStore,
    ILoggerFactory loggerFactory,
    StartupResetOutcome resetOutcome)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<StartupDatabaseMigrator>();
    private readonly ILogger _localLogger = loggerFactory.CreateLogger(StartupDiagnostics.LocalOnlyCategory);

    /// <summary>Applies a scheduled reset, backs up the database if it is about to be migrated, migrates it and remembers the running version.</summary>
    /// <param name="cancellationToken">Cancels the backup and the migration.</param>
    /// <exception cref="DatabaseResetFailedException">A scheduled reset could not be finished after the database was moved aside, for example a delete failed; nothing was migrated. An abandoned reset does not throw.</exception>
    /// <exception cref="DatabaseNewerThanAppException">The database has a migration this app does not know; nothing was backed up or migrated.</exception>
    /// <exception cref="DatabaseMigrationLockedException">Another program kept the database locked, or kept using it while a migration was due; nothing was backed up or migrated.</exception>
    /// <exception cref="DatabaseFolderNotWritableException">A migration was due, but the folder of the database cannot be written; nothing was backed up or migrated.</exception>
    /// <exception cref="DatabaseBackupFailedException">The backup failed; the database is unchanged.</exception>
    /// <exception cref="DatabaseMigrationFailedException">The migration failed after a backup was taken.</exception>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        await ApplyPendingResetAsync(cancellationToken);

        string? backupPath = null;
        EarlierMigrationBackup? earlierBackup = null;
        try
        {
            await migrationService.RunAsync(
                async token => (backupPath, earlierBackup) = await BackUpAsync(token),
                cancellationToken);
        }
        catch (Exception ex) when (backupPath is not null && ex is not DatabaseBackupFailedException)
        {
            LogMigrationFailedAfterBackup(_localLogger, backupPath);
            if (earlierBackup is not null)
            {
                LogEarlierAttemptUnfinished(_localLogger, earlierBackup.FilePath, earlierBackup.HoldsAllRecords);
            }

            throw new DatabaseMigrationFailedException(backupPath, ex, earlierBackup);
        }

        ForgetFirstAttemptBackup();

        if (!databaseLocation.IsOverride)
        {
            await RememberRunningVersionAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Applies a reset the previous run scheduled. It runs before the migration opens the database, because the file
    /// has to be removed while nothing holds it. The outcome is recorded in <see cref="StartupResetOutcome"/>. An
    /// abandoned reset (backup missing, file in use, database already present) is logged and the start continues; the
    /// shell then tells the user once. A reset that could not be finished after the database was moved
    /// aside throws <see cref="DatabaseResetFailedException"/> and stops the start, so no migration runs against a
    /// half-discarded database.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever stops the reset must stop the start and end in the reset-failed dialog.")]
    private async Task ApplyPendingResetAsync(CancellationToken cancellationToken)
    {
        if (databaseLocation.FilePath is not { } databasePath)
        {
            return;
        }

        try
        {
            var result = await resetService.ApplyPendingResetWithReasonAsync(databasePath, cancellationToken);
            resetOutcome.Record(result);
            switch (result.Outcome)
            {
                case DatabaseResetOutcome.Applied:
                    LogResetApplied(_logger);
                    ForgetFirstAttemptBackup();
                    await ResetOnboardingStateAsync(cancellationToken);
                    break;
                case DatabaseResetOutcome.Abandoned:
                    LogResetAbandoned(_logger);
                    break;
                case DatabaseResetOutcome.NotPending:
                default:
                    break;
            }
        }
        catch (Exception ex)
        {
            // Logged once, with this exception, by the startup failure handler.
            throw new DatabaseResetFailedException(ex);
        }
    }

    /// <summary>
    /// After an applied reset the grade book is empty again, so the onboarding may be offered again: only
    /// <c>OnboardingState</c> returns to <see cref="OnboardingState.NotStarted"/>, the other settings are kept.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The onboarding state is bookkeeping; the reset has succeeded and the app starts regardless.")]
    private async Task ResetOnboardingStateAsync(CancellationToken cancellationToken)
    {
        try
        {
            _ = await settingsStore.UpdateAsync(s => s with { OnboardingState = OnboardingState.NotStarted }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogResetOnboardingFailed(_logger, ex.GetType().Name);
        }
    }

    private Task<string?> ReadFirstAttemptBackupAsync(CancellationToken cancellationToken) =>
        databaseLocation.FilePath is { } databasePath
            ? backupMarker.ReadAsync(databasePath, cancellationToken)
            : Task.FromResult<string?>(null);

    // The database is up to date or was replaced, so no unfinished migration needs its backup any more.
    private void ForgetFirstAttemptBackup()
    {
        if (databaseLocation.FilePath is { } databasePath)
        {
            backupMarker.Clear(databasePath);
        }
    }

    /// <summary>
    /// Takes the backup, and remembers it as the one from before this migration. When an earlier attempt is remembered,
    /// its backup stays the remembered one only if that attempt left the database changed: then it is the backup that is
    /// known to migrate. The app may have been used since, so the two are compared.
    /// </summary>
    /// <returns>
    /// The path of the new backup, or <see langword="null"/> when this database has no backup folder, and the earlier
    /// backup if it still matters.
    /// </returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever stops the backup must stop the migration and end in the backup-failed dialog.")]
    private async Task<(string? Path, EarlierMigrationBackup? Earlier)> BackUpAsync(CancellationToken cancellationToken)
    {
        if (backupLocation.Directory is not { } directory)
        {
            LogNoBackupFolder(_logger);
            return (null, null);
        }

        try
        {
            var previousVersion = await ReadLastRunVersionAsync(cancellationToken);
            var earlierPath = await ReadFirstAttemptBackupAsync(cancellationToken);
            var path = await backupService.CreateBackupAsync(directory, previousVersion, earlierPath, cancellationToken);
            LogBackupLocation(_localLogger, path);

            var comparison = earlierPath is null
                ? DatabaseBackupComparison.SameSchema
                : await backupComparer.CompareAsync(earlierPath, path, cancellationToken);
            if (earlierPath is not null && comparison != DatabaseBackupComparison.SameSchema)
            {
                return (path, new EarlierMigrationBackup(earlierPath, comparison == DatabaseBackupComparison.SameRecords));
            }

            if (databaseLocation.FilePath is { } databasePath)
            {
                await backupMarker.WriteAsync(databasePath, path, cancellationToken);
            }

            return (path, null);
        }
        catch (Exception ex)
        {
            // Logged once, with this exception, by the startup failure handler.
            throw new DatabaseBackupFailedException(ex);
        }
    }

    /// <summary>
    /// The version only names the backup file, so a settings file that cannot be read does not stop the backup: the
    /// backup is then named with an unknown version.
    /// </summary>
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

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remembering the version is bookkeeping for the next backup's name; the app starts regardless.")]
    private async Task RememberRunningVersionAsync(CancellationToken cancellationToken)
    {
        var version = AppVersion.Current;
        try
        {
            var settings = await settingsStore.LoadAsync(cancellationToken);
            if (settings.LastRunVersion != version)
            {
                _ = await settingsStore.UpdateAsync(s => s with { LastRunVersion = version }, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            LogRememberVersionFailed(_logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The database is not a file; migrating without a backup")]
    private static partial void LogNoBackupFolder(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database backed up before the migration to {BackupPath}")]
    private static partial void LogBackupLocation(ILogger logger, string backupPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "The database migration failed; the backup taken before it is {BackupPath}")]
    private static partial void LogMigrationFailedAfterBackup(ILogger logger, string backupPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "An earlier migration did not finish; the backup taken before it is {BackupPath}; it holds every record: {HoldsAllRecords}")]
    private static partial void LogEarlierAttemptUnfinished(ILogger logger, string backupPath, bool holdsAllRecords);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The settings file could not be read; the backup is named without a version: {ExceptionType}")]
    private static partial void LogSettingsUnreadable(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The running version could not be saved to the settings file: {ExceptionType}")]
    private static partial void LogRememberVersionFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pending database reset applied")]
    private static partial void LogResetApplied(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The onboarding state could not be reset after the database reset: {ExceptionType}")]
    private static partial void LogResetOnboardingFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pending database reset abandoned")]
    private static partial void LogResetAbandoned(ILogger logger);
}
