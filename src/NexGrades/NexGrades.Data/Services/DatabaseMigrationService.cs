using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.Data.Diagnostics;

namespace NexGrades.Data.Services;

/// <summary>
/// Brings the database schema up to date at startup by applying pending EF Core migrations. The App runs it before
/// any screen opens, so the rest of the app can assume a current schema. It refuses a database from a newer version of
/// the app. Only one instance of the app migrates at a time, and a migration lock left by a killed process is removed.
/// It holds no business rules.
/// </summary>
public partial class DatabaseMigrationService(IDbContextFactory<AppDbContext> dbContext, ILogger<DatabaseMigrationService> logger)
{
    private static readonly TimeSpan _lockPollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan _cleanupPollInterval = TimeSpan.FromMilliseconds(25);

    /// <summary>
    /// How long to wait for another instance that is migrating. No window is open yet, so the wait must end in a
    /// message before the user takes the app for dead. Tests shorten it.
    /// </summary>
    internal TimeSpan LockTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Applies pending migrations. Tracked as
    /// <c>DatabaseMigrationService.Run</c>.
    /// </summary>
    /// <exception cref="DatabaseNewerThanAppException">The database has a migration this app does not know; nothing was written.</exception>
    /// <exception cref="DatabaseMigrationLockedException">Another program kept using the database; nothing was written.</exception>
    public Task RunAsync(CancellationToken cancellationToken = default) => RunAsync(null, cancellationToken);

    /// <summary>
    /// Applies pending migrations, running <paramref name="beforeMigratingExistingDatabase"/> first when an existing
    /// database is about to change, so the App can back it up. A new database, or one that is already up to date,
    /// does not run it. A database with an applied migration this app does not know is refused before anything else
    /// happens: the step does not run and nothing is written.
    /// While migrations are pending, it first waits until no other instance is migrating and removes a lock left by a
    /// killed process, so the step never copies a database in the middle of a migration. Tracked as <c>DatabaseMigrationService.Run</c>.
    /// </summary>
    /// <param name="beforeMigratingExistingDatabase">
    /// Runs only when migrations are pending and at least one migration was applied before. If it throws, nothing
    /// is migrated and its exception propagates unchanged and is not logged here: it is not a failed migration, and
    /// the caller reports it.
    /// </param>
    /// <param name="cancellationToken">Cancels the check, the step and the migration.</param>
    /// <exception cref="DatabaseNewerThanAppException">The database has a migration this app does not know.</exception>
    /// <exception cref="DatabaseMigrationLockedException">
    /// Migrations are pending, but another program kept using the database; the step did not run and nothing was written.
    /// </exception>
    public Task RunAsync(Func<CancellationToken, Task>? beforeMigratingExistingDatabase, CancellationToken cancellationToken = default) =>
        NexGradesTelemetry.TrackAsync("DatabaseMigrationService.Run", async () =>
        {
            var inPreMigrationStep = false;
            try
            {
                await using var db = await dbContext.CreateDbContextAsync(cancellationToken);

                // Reads only. It comes first so that a newer database is neither backed up nor migrated.
                var (appliedCount, pendingCount) = await CountMigrationsWhenReadableAsync(db, cancellationToken);
                LogCheckingMigrations(pendingCount);
                if (pendingCount == 0)
                {
                    LogUpToDate();
                    return;
                }

                using var gate = await WaitForOtherInstancesAsync(db.Database.GetConnectionString(), cancellationToken);

                // Another instance may have migrated the database, even to a newer version, while this one waited.
                (appliedCount, pendingCount) = await CountMigrationsAsync(db, cancellationToken);
                if (pendingCount == 0)
                {
                    LogUpToDate();
                    return;
                }

                if (beforeMigratingExistingDatabase is not null && appliedCount > 0)
                {
                    LogRunningPreMigrationStep();
                    inPreMigrationStep = true;
                    await beforeMigratingExistingDatabase(cancellationToken);
                    inPreMigrationStep = false;
                }

                await db.Database.MigrateAsync(cancellationToken);
                LogMigrationsApplied();
            }
            catch (Exception ex) when (!inPreMigrationStep && ex is not DatabaseNewerThanAppException and not DatabaseMigrationLockedException)
            {
                LogRunFailed(ex);
                throw;
            }
        });

    /// <summary>
    /// The first read of a start. When another instance was killed a moment ago, Windows may still be cleaning up after
    /// it (see <see cref="SqliteFileState.IsLastUserStillEnding"/>), which must not fail this start. Any other error, and
    /// this one after <see cref="LockTimeout"/>, is thrown as it is.
    /// </summary>
    private async Task<(int Applied, int Pending)> CountMigrationsWhenReadableAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return await CountMigrationsAsync(db, cancellationToken);
            }
            catch (SqliteException ex) when (SqliteFileState.IsLastUserStillEnding(ex) && waited.Elapsed < LockTimeout)
            {
                LogLastUserStillEnding();
            }

            await Task.Delay(_cleanupPollInterval, cancellationToken);
        }
    }

    /// <summary>Counts the applied and the pending migrations, and refuses a database that has an unknown one.</summary>
    private async Task<(int Applied, int Pending)> CountMigrationsAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var known = db.Database.GetMigrations().ToList();
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
        var unknownCount = applied.Except(known, StringComparer.OrdinalIgnoreCase).Count();
        if (unknownCount > 0)
        {
            LogDatabaseIsNewer(unknownCount);
            throw new DatabaseNewerThanAppException();
        }

        return (applied.Count, known.Except(applied, StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>
    /// Waits, at most <see cref="LockTimeout"/>, until this instance is the only one that migrates. The gate keeps
    /// other instances out for as long as it is held. EF Core's own lock is checked as well, because a killed process
    /// leaves it behind and versions from before the gate know only that one.
    /// </summary>
    /// <returns>The gate, or <see langword="null"/> when the database is not a file and so has no other users.</returns>
    /// <exception cref="DatabaseMigrationLockedException">The wait ran out.</exception>
    /// <exception cref="UnauthorizedAccessException">The gate file could not be written during the whole wait.</exception>
    private async Task<MigrationGate?> WaitForOtherInstancesAsync(string? connectionString, CancellationToken cancellationToken)
    {
        if (connectionString is null || SqliteDatabaseFile.GetPath(connectionString) is not { } databasePath)
        {
            return null;
        }

        var waited = Stopwatch.StartNew();
        MigrationGate? gate = null;
        var succeeded = false;
        try
        {
            while (true)
            {
                Exception? refusal = null;
                try
                {
                    gate ??= MigrationGate.Enter(databasePath);
                    if (await IsUnlockedAsync(connectionString, databasePath, cancellationToken))
                    {
                        succeeded = true;
                        return gate;
                    }
                }
                catch (Exception ex) when (gate is null && ex is UnauthorizedAccessException or IOException and not DirectoryNotFoundException)
                {
                    refusal = ex;
                }

                if (waited.Elapsed >= LockTimeout)
                {
                    // Not a sharing violation: the data folder is not writable, which has its own message.
                    if (refusal is UnauthorizedAccessException)
                    {
                        ExceptionDispatchInfo.Throw(refusal);
                    }

                    LogStillLocked();
                    throw new DatabaseMigrationLockedException(refusal);
                }

                await Task.Delay(_lockPollInterval, cancellationToken);
            }
        }
        finally
        {
            if (!succeeded)
            {
                gate?.Dispose();
            }
        }
    }

    private async Task<bool> IsUnlockedAsync(string connectionString, string databasePath, CancellationToken cancellationToken)
    {
        // A new database has no lock, and must not be created here (see EfMigrationLock).
        if (!File.Exists(databasePath))
        {
            return true;
        }

        var state = await EfMigrationLock.ReleaseIfStaleAsync(connectionString, cancellationToken);
        if (state == EfMigrationLockState.StaleRemoved)
        {
            LogStaleLockRemoved();
        }

        return state != EfMigrationLockState.Held;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Checking database migrations; {PendingCount} pending")]
    private partial void LogCheckingMigrations(int pendingCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The database has {UnknownCount} migrations this version does not know")]
    private partial void LogDatabaseIsNewer(int unknownCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "The database was just used by a process that is still ending")]
    private partial void LogLastUserStillEnding();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Removed the migration lock that an interrupted migration left behind")]
    private partial void LogStaleLockRemoved();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The database needs a migration, but another program is still using it")]
    private partial void LogStillLocked();

    [LoggerMessage(Level = LogLevel.Information, Message = "Running pre-migration step")]
    private partial void LogRunningPreMigrationStep();

    [LoggerMessage(Level = LogLevel.Information, Message = "Database migrations applied")]
    private partial void LogMigrationsApplied();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Database already up to date")]
    private partial void LogUpToDate();

    [LoggerMessage(Level = LogLevel.Error, Message = "Database migration failed")]
    private partial void LogRunFailed(Exception exception);
}
