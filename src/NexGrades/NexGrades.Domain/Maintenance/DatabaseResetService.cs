using Microsoft.Extensions.Logging;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;

namespace NexGrades.Domain.Maintenance;

/// <summary>
/// Starts the grade book over with an empty database. The running app holds the database file open, so the reset is
/// scheduled and applied at the next start: <see cref="ScheduleResetAsync"/> takes a verified backup and writes a
/// marker file next to the database, and <see cref="ApplyPendingResetAsync"/> removes the database before any
/// connection opens it. The next migration then creates a fresh database.
/// </summary>
/// <remarks>
/// This is the one deliberate whole-file replacement of the data. It is distinct from the "nothing is ever deleted"
/// invariant, which protects entities inside the database: here the teacher explicitly discards the whole database,
/// and the verified backup is the kept copy. The marker names that backup, so a reset whose backup has gone missing
/// is abandoned rather than applied.
/// </remarks>
public sealed partial class DatabaseResetService
{
    /// <summary>The suffix of the marker file, appended to the database file name.</summary>
    public const string MarkerSuffix = ".reset-pending";

    /// <summary>The suffix of the database file while a reset removes it.</summary>
    internal const string ResettingSuffix = ".resetting";

    private const int DefaultReleaseAttempts = 25;
    private static readonly TimeSpan _defaultReleaseDelay = TimeSpan.FromMilliseconds(200);

    private static readonly string[] _journalSuffixes = ["-wal", "-shm", "-journal"];

    private readonly DatabaseBackupService _backupService;
    private readonly ILogger<DatabaseResetService> _logger;
    private readonly int _releaseAttempts;
    private readonly TimeSpan _releaseDelay;

    /// <summary>
    /// Creates the service with the production wait: the old process may still be exiting when the new one starts, so
    /// the file is tried 25 times, 200 ms apart.
    /// </summary>
    /// <param name="backupService">Takes the backup that must exist before the database is removed.</param>
    /// <param name="logger">Receives fixed messages; never a path or database content.</param>
    public DatabaseResetService(DatabaseBackupService backupService, ILogger<DatabaseResetService> logger)
        : this(backupService, logger, DefaultReleaseAttempts, _defaultReleaseDelay)
    {
    }

    /// <summary>Creates the service with its own wait, for tests.</summary>
    /// <param name="backupService">Takes the backup that must exist before the database is removed.</param>
    /// <param name="logger">Receives fixed messages; never a path or database content.</param>
    /// <param name="releaseAttempts">How often the database file is tried while a closing process still holds it.</param>
    /// <param name="releaseDelay">How long to wait between two attempts.</param>
    internal DatabaseResetService(DatabaseBackupService backupService, ILogger<DatabaseResetService> logger, int releaseAttempts, TimeSpan releaseDelay)
    {
        _backupService = backupService;
        _logger = logger;
        _releaseAttempts = releaseAttempts;
        _releaseDelay = releaseDelay;
    }

    /// <summary>The marker file that schedules a reset of <paramref name="databaseFilePath"/>.</summary>
    /// <param name="databaseFilePath">The database file.</param>
    /// <returns>The marker path, next to the database.</returns>
    public static string MarkerPathFor(string databaseFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);
        return databaseFilePath + MarkerSuffix;
    }

    /// <summary>Whether a reset of <paramref name="databaseFilePath"/> is scheduled.</summary>
    /// <param name="databaseFilePath">The database file.</param>
    /// <returns><see langword="true"/> when the marker file exists.</returns>
    public static bool IsResetPending(string databaseFilePath) => File.Exists(MarkerPathFor(databaseFilePath));

    /// <summary>
    /// Takes a verified backup and schedules the reset for the next start. Nothing is removed yet. If the backup
    /// fails, no marker is written, so the database stays as it is. The marker is written to a temporary file and
    /// moved into place, so a crash never leaves a half-written marker.
    /// </summary>
    /// <param name="databaseFilePath">The database file to reset.</param>
    /// <param name="backupDirectory">The folder for the backup.</param>
    /// <param name="previousAppVersion">The app version that last ran, for the backup's file name; may be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the backup.</param>
    /// <returns>The full path of the backup, which the marker names.</returns>
    /// <exception cref="InvariantViolationException">There is no database file, or the backup failed its integrity check.</exception>
    /// <exception cref="IOException">The backup or the marker could not be written.</exception>
    public Task<string> ScheduleResetAsync(
        string databaseFilePath,
        string backupDirectory,
        string? previousAppVersion,
        CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("DatabaseResetService.ScheduleReset", async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);

            if (!File.Exists(databaseFilePath))
            {
                throw new InvariantViolationException("There is no database file to reset.");
            }

            var backupPath = await _backupService.CreateBackupAsync(backupDirectory, previousAppVersion, cancellationToken: cancellationToken);

            var markerPath = MarkerPathFor(databaseFilePath);
            var temporaryPath = markerPath + ".tmp";
            await File.WriteAllTextAsync(temporaryPath, backupPath, cancellationToken);
            File.Move(temporaryPath, markerPath, overwrite: true);

            LogResetScheduled();
            return backupPath;
        });

    /// <summary>
    /// Carries out a scheduled reset. It must run before any connection opens the database. A marker that is empty
    /// or unreadable, or that names a backup that no longer exists, abandons the reset: the marker is removed and
    /// the data is kept. Otherwise the database is renamed away (retrying while the closing process still holds it),
    /// its journal files are removed, the renamed file is deleted and the marker goes last. Every step skips files
    /// that are already gone, so a start after a crash finishes the job. Once the rename has happened, the backup is no
    /// longer checked, because the data is already out of place and the reset must finish; a failure to delete after
    /// the rename rethrows the <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> and keeps the
    /// marker. If the file stays in use and the rename never happened, the reset is abandoned like a missing backup:
    /// the marker is removed and all data is kept, because a marker kept for a later start would delete data written
    /// after the backup. A resume that finds a database file next to the leftover renamed file (for example one the
    /// legacy relocator placed) also abandons: only the stale renamed file and the marker are removed, and the
    /// existing database and its journal files stay untouched.
    /// </summary>
    /// <param name="databaseFilePath">The database file.</param>
    /// <param name="cancellationToken">Cancels the wait for the file to be released.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="IOException">A file could not be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">A file could not be deleted for lack of permission.</exception>
    public async Task<DatabaseResetOutcome> ApplyPendingResetAsync(string databaseFilePath, CancellationToken cancellationToken = default) =>
        (await ApplyPendingResetWithReasonAsync(databaseFilePath, cancellationToken)).Outcome;

    /// <summary>
    /// Does what <see cref="ApplyPendingResetAsync"/> does and also reports why a reset was abandoned, so the start
    /// can tell the user. The reason is a category only: it carries no path and no data.
    /// </summary>
    /// <param name="databaseFilePath">The database file.</param>
    /// <param name="cancellationToken">Cancels the wait for the file to be released.</param>
    /// <returns>What was done and, for an abandoned reset, the reason.</returns>
    /// <exception cref="IOException">A file could not be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">A file could not be deleted for lack of permission.</exception>
    public async Task<DatabaseResetResult> ApplyPendingResetWithReasonAsync(string databaseFilePath, CancellationToken cancellationToken = default)
    {
        var markerPath = MarkerPathFor(databaseFilePath);
        if (!File.Exists(markerPath))
        {
            return new DatabaseResetResult(DatabaseResetOutcome.NotPending);
        }

        var resettingPath = databaseFilePath + ResettingSuffix;
        var resuming = File.Exists(resettingPath);

        if (resuming && File.Exists(databaseFilePath))
        {
            // A database appeared after the interrupted reset took the old one away: never replace it.
            File.Delete(resettingPath);
            File.Delete(markerPath);
            LogResetAbandonedDatabaseExists();
            return new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.DatabaseExists);
        }

        if (!resuming && !await IsBackupPresentAsync(markerPath, cancellationToken))
        {
            File.Delete(markerPath);
            LogResetAbandoned();
            return new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.BackupMissing);
        }

        if (!await MoveDatabaseAwayAsync(databaseFilePath, resettingPath, cancellationToken))
        {
            File.Delete(markerPath);
            LogResetAbandonedFileInUse();
            return new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.FileInUse);
        }

        foreach (var suffix in _journalSuffixes)
        {
            File.Delete(databaseFilePath + suffix);
        }

        File.Delete(resettingPath);
        File.Delete(markerPath);
        LogResetApplied();
        return new DatabaseResetResult(DatabaseResetOutcome.Applied);
    }

    // A backup path that names no existing file, or a marker that cannot be read, means there is no safe copy.
    private static async Task<bool> IsBackupPresentAsync(string markerPath, CancellationToken cancellationToken)
    {
        try
        {
            var backupPath = (await File.ReadAllTextAsync(markerPath, cancellationToken)).Trim();
            return backupPath.Length > 0 && File.Exists(backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Returns false when the file stayed in use and nothing was moved; true when it was moved or is already gone.
    private async Task<bool> MoveDatabaseAwayAsync(string databaseFilePath, string resettingPath, CancellationToken cancellationToken)
    {
        // A database that is already gone (an earlier attempt finished the rename) needs no move.
        for (var attempt = 1; File.Exists(databaseFilePath); attempt++)
        {
            try
            {
                File.Move(databaseFilePath, resettingPath, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= _releaseAttempts)
                {
                    return false;
                }

                LogWaitingForRelease();
                await Task.Delay(_releaseDelay, cancellationToken);
            }
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database reset scheduled")]
    private partial void LogResetScheduled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Database reset applied")]
    private partial void LogResetApplied();

    [LoggerMessage(Level = LogLevel.Warning, Message = "A pending database reset was abandoned because its backup is missing")]
    private partial void LogResetAbandoned();

    [LoggerMessage(Level = LogLevel.Warning, Message = "A pending database reset was abandoned because the database file is in use")]
    private partial void LogResetAbandonedFileInUse();

    [LoggerMessage(Level = LogLevel.Warning, Message = "A pending database reset was abandoned because a database file already exists")]
    private partial void LogResetAbandonedDatabaseExists();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Waiting for the database file to be released")]
    private partial void LogWaitingForRelease();
}
