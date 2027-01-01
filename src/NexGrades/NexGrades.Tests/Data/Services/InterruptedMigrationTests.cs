using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data;
using NexGrades.Data.Services;
using NexGrades.Domain.Maintenance;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Services;

/// <summary>
/// A migration that was killed, or that another process is running, seen from the next start. The other process is a
/// real one (<see cref="MigrationProcess"/>), because only the end of a process releases its file locks.
/// </summary>
public sealed class InterruptedMigrationTests : IDisposable
{
    private const string EarlierMigration = "20261027190646_AddNoteArchivedOn";

    // In the transaction of the first pending migration, so nothing was committed yet.
    private const string InFirstTransaction = "ADD \"UnlockReason\"";

    // Between two transactions of the migration that rebuilds the Grades table: its first part is committed.
    private const string BetweenTransactions = "PRAGMA foreign_keys = 0";

    private const string InLaterMigration = "CREATE TABLE \"FinalGrades\"";
    private const string AfterLastMigration = "DELETE FROM \"__EFMigrationsLock\"";
    private const string StaleLockMessage = "Removed the migration lock that an interrupted migration left behind";

    // The newest migration that a release has; the two after it add the columns of decision record 0005.
    private const string ReleasedMigration = "20261209134011_AddGradeBucketArchivedOn";

    private static readonly TimeSpan _shortTimeout = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan _longTimeout = TimeSpan.FromSeconds(60);

    private readonly string _folder = Directory.CreateTempSubdirectory("nexgrades-interrupted-").FullName;
    private readonly string _path;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly CapturingLogger<DatabaseMigrationService> _logger = new();
    private int _hookCalls;

    public InterruptedMigrationTests()
    {
        _path = Path.Combine(_folder, "app.db");
        _options = OptionsFor(_path);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of the temp folder.
        }
    }

    [Theory]
    [InlineData(InFirstTransaction)]
    [InlineData(InLaterMigration)]
    public async Task RunAsync_FinishesTheMigrationWithAllDataUnchanged_WhenAnEarlierOneWasKilled(string killedBefore)
    {
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        await MigrationProcess.KillBeforeAsync(_path, killedBefore);

        await RunAsync(_shortTimeout);

        Assert.Equal(1, _hookCalls);
        Assert.Equal(before, await ReadAllRowsAsync(_path));
        Assert.Empty(await ReadPendingAsync(_path));
        Assert.Equal(0, await CountLockRowsAsync());
        _ = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message == StaleLockMessage);
    }

    // Every command of the two migrations that add parent ids and grade levels, each with its history row.
    [Theory]
    [InlineData("ALTER TABLE \"GradeBuckets\" ADD \"ParentId\"")]
    [InlineData("ALTER TABLE \"BucketTemplates\" ADD \"ParentId\"")]
    [InlineData("CREATE INDEX \"IX_GradeBuckets_ParentId\"")]
    [InlineData("CREATE INDEX \"IX_BucketTemplates_ParentId\"")]
    [InlineData("'20261231193934_AddBucketParents'")]
    [InlineData("ALTER TABLE \"ClassInstances\" ADD \"GradeLevelOverride\"")]
    [InlineData("ALTER TABLE \"BucketTemplates\" ADD \"GradeLevel\"")]
    [InlineData("'20270101060722_AddGradeLevels'")]
    public async Task RunAsync_FinishesTheMigrationWithAllDataUnchanged_WhenTheUpgradeOfAReleaseWasKilled(string killedBefore)
    {
        await SeedEarlierDatabaseAsync();
        await using (var context = new AppDbContext(_options))
        {
            await context.GetService<IMigrator>().MigrateAsync(ReleasedMigration);
        }

        var before = await ReadAllRowsAsync(_path);
        await MigrationProcess.KillBeforeAsync(_path, killedBefore);

        await RunAsync(_shortTimeout);

        Assert.Equal(1, _hookCalls);
        Assert.Equal(before, await ReadAllRowsAsync(_path));
        Assert.Empty(await ReadPendingAsync(_path));
        Assert.Equal(0, await CountLockRowsAsync());
        _ = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message == StaleLockMessage);
    }

    [Fact]
    public async Task RunAsync_RemovesTheLock_WhenConnectionsArePooledAsInTheApp()
    {
        // The version check leaves an open connection in the pool, which must not count as another user of the file.
        await SeedEarlierDatabaseAsync();
        await MigrationProcess.KillBeforeAsync(_path, InFirstTransaction);
        var pooled = $"Data Source={_path}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(pooled).Options;

        try
        {
            await new DatabaseMigrationService(new OptionsFactory(options), _logger) { LockTimeout = _shortTimeout }.RunAsync();
        }
        finally
        {
            await using var connection = new SqliteConnection(pooled);
            SqliteConnection.ClearPool(connection);
        }

        Assert.Empty(await ReadPendingAsync(_path));
    }

    [Fact]
    public async Task RunAsync_MigratesOnce_WhenTwoInstancesStartAtTheSameTimeAfterAKill()
    {
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        await MigrationProcess.KillBeforeAsync(_path, InFirstTransaction);
        var hookCalls = 0;
        Task StartInstanceAsync() => Task.Run(() =>
            new DatabaseMigrationService(new OptionsFactory(_options), new CapturingLogger<DatabaseMigrationService>()) { LockTimeout = _longTimeout }
                .RunAsync(token =>
                {
                    _ = Interlocked.Increment(ref hookCalls);
                    return Task.CompletedTask;
                }));

        await Task.WhenAll(StartInstanceAsync(), StartInstanceAsync());

        Assert.Equal(1, hookCalls);
        Assert.Empty(await ReadPendingAsync(_path));
        Assert.Equal(before, await ReadAllRowsAsync(_path));
    }

    /// <summary>
    /// Two starts of the app after a kill, as real processes with pooled connections. Neither may keep the database
    /// open while it waits for the other, or both take the stale lock for a live one. It depends on the timing which of
    /// them enters the gate first, so several pairs run;
    /// <see cref="RunAsync_HasNoOpenConnection_WhileItWaitsForAnotherInstance"/> covers the cause without timing.
    /// </summary>
    [Fact]
    public async Task RunAsync_LetsBothStartsSucceed_WhenTwoProcessesStartAtTheSameTimeAfterAKill()
    {
        const int Pairs = 10;
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        await InsertLockRowAsync();
        var results = new List<string>();
        for (var pair = 0; pair < Pairs; pair++)
        {
            var path = Path.Combine(_folder, $"pair-{pair}.db");
            File.Copy(_path, path);
            using var first = await MigrationProcess.StartLikeTheAppAsync(path);
            using var second = await MigrationProcess.StartLikeTheAppAsync(path);

            await Task.WhenAll(first.ContinueAsync(), second.ContinueAsync());
            var ends = await Task.WhenAll(first.WaitForEndAsync(), second.WaitForEndAsync());

            var steps = ends.Sum(e => e.Output.Count(line => line == MigrationProcessProgram.PreMigrationStepLine));
            results.Add($"exit codes {ends[0].ExitCode} and {ends[1].ExitCode}, {steps} pre-migration steps");
            if (ends.All(e => e.ExitCode == 0))
            {
                Assert.Empty(await ReadPendingAsync(path));
                Assert.Equal(before, await ReadAllRowsAsync(path));
            }
        }

        var summary = string.Join("; ", results.CountBy(r => r).Select(r => $"{r.Value} x {r.Key}"));
        Assert.True(summary == $"{Pairs} x exit codes 0 and 0, 1 pre-migration steps", summary);
    }

    [Fact]
    public async Task RunAsync_HasNoOpenConnection_WhileItWaitsForAnotherInstance()
    {
        await SeedEarlierDatabaseAsync();
        await InsertLockRowAsync();
        using var waiting = await MigrationProcess.StartLikeTheAppAsync(_path);
        using (MigrationGate.Enter(_path))
        {
            await waiting.ContinueAsync();
            await waiting.WaitForLineAsync("Checking database migrations");

            // What this instance, which holds the gate, would do next.
            Assert.Equal(EfMigrationLockState.StaleRemoved, await EfMigrationLock.ReleaseIfStaleAsync(SqliteTestDatabase.ConnectionStringFor(_path), _path, CancellationToken.None));
        }

        var (exitCode, output) = await waiting.WaitForEndAsync();
        Assert.Equal(0, exitCode);
        Assert.Contains("Database migrations applied", output);
    }

    [Fact]
    public async Task RunAsync_Starts_WhenTheProcessWasKilledAfterTheLastMigration()
    {
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        await MigrationProcess.KillBeforeAsync(_path, AfterLastMigration);

        await RunAsync(_shortTimeout);

        Assert.Equal(0, _hookCalls);
        Assert.Equal(1, await CountLockRowsAsync());
        Assert.Equal(before, await ReadAllRowsAsync(_path));
    }

    [Fact]
    public async Task RunAsync_FinishesTheFirstMigration_WhenItWasKilledOnANewDatabase()
    {
        await MigrationProcess.KillBeforeAsync(_path, "CREATE TABLE \"Students\"");

        await RunAsync(_shortTimeout);

        _ = Assert.Single(_logger.Entries, e => e.Message == StaleLockMessage);
        Assert.Equal(0, _hookCalls);
        Assert.Empty(await ReadPendingAsync(_path));
    }

    /// <summary>
    /// The case that cannot be repaired: part of a table rebuild is committed. The next start must fail at once
    /// instead of hanging, with every row still there, and the first backup must be a way out.
    /// </summary>
    [Fact]
    public async Task RunAsync_FailsWithAllDataKept_AndTheFirstBackupStillMigrates_WhenATableRebuildWasKilled()
    {
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        var backups = new DatabaseBackupService(new OptionsFactory(_options), new FixedClock(new DateTime(2026, 12, 31, 8, 0, 0)), NullLogger<DatabaseBackupService>.Instance);
        var firstBackup = await backups.CreateBackupAsync(Path.Combine(_folder, "backups"), "0.1.0");
        await MigrationProcess.KillBeforeAsync(_path, BetweenTransactions);

        var thrown = await Assert.ThrowsAsync<SqliteException>(() => RunAsync(_shortTimeout));
        _ = await Assert.ThrowsAsync<SqliteException>(() => RunAsync(_shortTimeout));

        Assert.Contains("duplicate column name", thrown.Message, StringComparison.Ordinal);
        Assert.Equal(before, await ReadAllRowsAsync(_path));

        // The first backup may be recommended only as long as it lacks nothing.
        var comparer = new DatabaseBackupComparer(NullLogger<DatabaseBackupComparer>.Instance);
        var halfMigrated = await backups.CreateBackupAsync(Path.Combine(_folder, "backups"), "0.1.0");
        Assert.Equal(DatabaseBackupComparison.SameRecords, await comparer.CompareAsync(firstBackup, halfMigrated));
        await using (var connection = await OpenAsync(_path))
        {
            _ = await ScalarAsync(connection, "INSERT INTO Grades (Id, GradeBucketId, StudentId, Value, RecordedOn) VALUES (9, 2, 2, '1.3', '2026-03-10')");
        }

        var withNewGrade = await backups.CreateBackupAsync(Path.Combine(_folder, "backups"), "0.1.0");
        Assert.Equal(DatabaseBackupComparison.RecordsMayDiffer, await comparer.CompareAsync(firstBackup, withNewGrade));

        File.Delete(_path);
        File.Delete(_path + "-wal");
        File.Delete(_path + "-shm");
        File.Copy(firstBackup, _path);
        await RunAsync(_shortTimeout);
        Assert.Equal(before, await ReadAllRowsAsync(_path));
        Assert.Empty(await ReadPendingAsync(_path));
    }

    [Theory]
    [InlineData(InFirstTransaction)]
    [InlineData(BetweenTransactions)]
    public async Task RunAsync_ThrowsLockedAndDisturbsNothing_WhenAnotherProcessIsMigrating(string pausedBefore)
    {
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        using var other = await MigrationProcess.StartAndPauseBeforeAsync(_path, pausedBefore);

        var thrown = await Assert.ThrowsAsync<DatabaseMigrationLockedException>(() => RunAsync(_shortTimeout));

        Assert.Equal(DatabaseMigrationLockedException.DefaultMessage, thrown.Message);
        Assert.Equal(0, _hookCalls);
        Assert.Equal(1, await CountLockRowsAsync());
        Assert.DoesNotContain(_logger.Entries, e => e.Message == StaleLockMessage || e.Level >= LogLevel.Error);

        Assert.Equal(0, await other.ContinueToEndAsync());
        Assert.Empty(await ReadPendingAsync(_path));
        Assert.Equal(before, await ReadAllRowsAsync(_path));
    }

    [Fact]
    public async Task RunAsync_WaitsAndThenHasNothingToDo_WhenAnotherProcessFinishesTheMigration()
    {
        await SeedEarlierDatabaseAsync();
        using var other = await MigrationProcess.StartAndPauseBeforeAsync(_path, BetweenTransactions);

        var run = RunAsync(_longTimeout);
        await Task.Delay(_shortTimeout);
        Assert.False(run.IsCompleted);
        Assert.Equal(0, await other.ContinueToEndAsync());
        await run;

        Assert.Equal(0, _hookCalls);
        Assert.Empty(await ReadPendingAsync(_path));
        Assert.DoesNotContain(_logger.Entries, e => e.Message == "Database migrations applied");
    }

    [Fact]
    public async Task RunAsync_ThrowsLockedAndKeepsTheLock_WhenAnotherConnectionIsIdle()
    {
        // An older version of the app that is still open: it holds no transaction, but it might own the lock.
        await SeedEarlierDatabaseAsync();
        await InsertLockRowAsync();
        await using (var idle = await OpenAsync(_path))
        {
            _ = await ScalarAsync(idle, "SELECT COUNT(*) FROM Students");
            _ = await Assert.ThrowsAsync<DatabaseMigrationLockedException>(() => RunAsync(_shortTimeout));
        }

        Assert.Equal(1, await CountLockRowsAsync());
        await RunAsync(_shortTimeout);
        Assert.Empty(await ReadPendingAsync(_path));
    }

    [Fact]
    public async Task RunAsync_RemovesTheLockOnWindowsOnly_WhenTheDatabaseIsNotInWalModeAndNobodyHasItOpen()
    {
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        await InsertLockRowAsync();
        await LeaveWalModeAsync();

        if (OperatingSystem.IsWindows())
        {
            await RunAsync(_shortTimeout);

            _ = Assert.Single(_logger.Entries, e => e.Message == StaleLockMessage);
            Assert.Empty(await ReadPendingAsync(_path));
            Assert.Equal(before, await ReadAllRowsAsync(_path));
        }
        else
        {
            // No other system can tell whether an idle connection has the file open.
            _ = await Assert.ThrowsAsync<DatabaseMigrationLockedException>(() => RunAsync(_shortTimeout));
            Assert.Equal(1, await CountLockRowsAsync());
        }
    }

    [Fact]
    public async Task RunAsync_ThrowsLockedAndKeepsTheLock_WhenTheDatabaseIsNotInWalModeAndAnotherConnectionIsIdle()
    {
        // An idle owner holds no file lock in this mode, so only its open file gives it away.
        await SeedEarlierDatabaseAsync();
        await InsertLockRowAsync();
        await LeaveWalModeAsync();
        await using var idle = await OpenAsync(_path);
        _ = await ScalarAsync(idle, "SELECT COUNT(*) FROM Students");

        _ = await Assert.ThrowsAsync<DatabaseMigrationLockedException>(() => RunAsync(_shortTimeout));

        Assert.Equal(1, await CountLockRowsAsync());
        Assert.Equal(0, _hookCalls);
    }

    [Fact]
    public async Task RunAsync_ThrowsLockedInTime_WhenAnotherProgramHasLockedTheFile()
    {
        await SeedEarlierDatabaseAsync();
        await using var other = await LockFileAsync();

        var clock = Stopwatch.StartNew();
        var thrown = await Assert.ThrowsAsync<DatabaseMigrationLockedException>(() => RunAsync(_shortTimeout));

        // SQLite alone would wait for 30 seconds.
        Assert.InRange(clock.Elapsed, _shortTimeout, TimeSpan.FromSeconds(10));
        _ = Assert.IsType<SqliteException>(thrown.InnerException);
        Assert.Equal(0, _hookCalls);
    }

    [Fact]
    public async Task RunAsync_WaitsAndThenMigrates_WhenAnotherProgramUnlocksTheFile()
    {
        await SeedEarlierDatabaseAsync();
        Task run;
        await using (await LockFileAsync())
        {
            run = Task.Run(() => RunAsync(_longTimeout));
            await Task.Delay(_shortTimeout);
            Assert.False(run.IsCompleted);
        }

        await run;

        Assert.Equal(1, _hookCalls);
        Assert.Empty(await ReadPendingAsync(_path));
    }

    /// <summary>
    /// What a killed process leaves for some milliseconds on Windows: its file locks are gone, but its mapping of the
    /// <c>-shm</c> file is not, so the next connection gets an I/O error. Other systems do not have this state.
    /// </summary>
    [Fact]
    public async Task RunAsync_WaitsAndThenMigrates_WhileWindowsIsCleaningUpAfterAKilledProcess()
    {
        await SeedEarlierDatabaseAsync();
        await InsertLockRowAsync();
        Task run;
        using (MapSharedMemoryFile())
        {
            run = Task.Run(() => RunAsync(_longTimeout));
            await Task.Delay(_shortTimeout);
            if (OperatingSystem.IsWindows())
            {
                Assert.False(run.IsCompleted);
            }
        }

        await run;

        Assert.Equal(1, _hookCalls);
        Assert.Empty(await ReadPendingAsync(_path));
        _ = Assert.Single(_logger.Entries, e => e.Message == StaleLockMessage);
    }

    [Fact]
    public async Task ReleaseIfStaleAsync_KeepsTheLock_UntilWindowsHasCleanedUpAfterAKilledProcess()
    {
        await SeedEarlierDatabaseAsync();
        await InsertLockRowAsync();
        var connectionString = SqliteTestDatabase.ConnectionStringFor(_path);

        if (OperatingSystem.IsWindows())
        {
            using (MapSharedMemoryFile())
            {
                Assert.Equal(EfMigrationLockState.Held, await EfMigrationLock.ReleaseIfStaleAsync(connectionString, _path, CancellationToken.None));
            }

            Assert.Equal(1, await CountLockRowsAsync());
        }

        Assert.Equal(EfMigrationLockState.StaleRemoved, await EfMigrationLock.ReleaseIfStaleAsync(connectionString, _path, CancellationToken.None));
        Assert.Equal(EfMigrationLockState.Free, await EfMigrationLock.ReleaseIfStaleAsync(connectionString, _path, CancellationToken.None));
    }

    [Fact]
    public async Task RunAsync_Migrates_WhenAnotherConnectionIsOpenButThereIsNoLock()
    {
        await SeedEarlierDatabaseAsync();
        await using var idle = await OpenAsync(_path);
        _ = await ScalarAsync(idle, "SELECT COUNT(*) FROM Students");

        await RunAsync(_shortTimeout);

        Assert.Empty(await ReadPendingAsync(_path));
    }

    [Fact]
    public async Task RunAsync_ThrowsLocked_WhileAnotherInstanceHoldsTheGate()
    {
        await SeedEarlierDatabaseAsync();
        using (MigrationGate.Enter(_path))
        {
            _ = await Assert.ThrowsAsync<DatabaseMigrationLockedException>(() => RunAsync(_shortTimeout));
            Assert.Equal(0, _hookCalls);
        }

        await RunAsync(_shortTimeout);

        Assert.Empty(await ReadPendingAsync(_path));
        Assert.False(File.Exists(_path + MigrationGate.FileSuffix));
    }

    [Fact]
    public async Task RunAsync_HoldsTheGateDuringTheHook()
    {
        await SeedEarlierDatabaseAsync();
        Exception? refusal = null;

        await CreateService(_shortTimeout).RunAsync(_ =>
        {
            refusal = Record.Exception(() => MigrationGate.Enter(_path).Dispose());
            return Task.CompletedTask;
        });

        _ = Assert.IsAssignableFrom<IOException>(refusal);
    }

    [Fact]
    public async Task RunAsync_Migrates_WhenAPowerCutLeftTheGateFile()
    {
        await SeedEarlierDatabaseAsync();
        await File.WriteAllTextAsync(_path + MigrationGate.FileSuffix, string.Empty);

        await RunAsync(_shortTimeout);

        Assert.Empty(await ReadPendingAsync(_path));
    }

    [Fact]
    public async Task RunAsync_ThrowsFolderNotWritable_WhenTheGateFileCannotBeWritten()
    {
        // A folder in its place is refused like a file in a folder without write permission.
        await SeedEarlierDatabaseAsync();
        _ = Directory.CreateDirectory(_path + MigrationGate.FileSuffix);

        var thrown = await Assert.ThrowsAsync<DatabaseFolderNotWritableException>(() => RunAsync(_shortTimeout));

        _ = Assert.IsType<UnauthorizedAccessException>(thrown.InnerException);
        Assert.Equal(0, _hookCalls);
    }

    [Fact]
    public async Task RunAsync_ThrowsFolderNotWritableAtOnce_WhenTheGateFailsForAnotherReasonThanAnotherProgram()
    {
        // A missing folder is the one such error that every system can produce.
        var options = OptionsFor(Path.Combine(_folder, "missing", "app.db"));
        var service = new DatabaseMigrationService(new OptionsFactory(options), _logger) { LockTimeout = _longTimeout };

        var thrown = await Assert.ThrowsAsync<DatabaseFolderNotWritableException>(() => service.RunAsync()).WaitAsync(_longTimeout / 2);

        _ = Assert.IsType<DirectoryNotFoundException>(thrown.InnerException);
        _ = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Theory]
    [InlineData(unchecked((int)0x80070070))] // Windows: ERROR_DISK_FULL
    [InlineData(unchecked((int)0x80070013))] // Windows: ERROR_WRITE_PROTECT
    [InlineData(28)] // Linux: ENOSPC
    public void IsHeldElsewhere_IsFalse_WhenTheDiskRefusedTheFile(int hresult) =>
        Assert.False(MigrationGate.IsHeldElsewhere(new IOException("Synthetic", hresult)));

    [Fact]
    public void IsHeldElsewhere_IsTrue_WhenTheGateIsTaken()
    {
        using var gate = MigrationGate.Enter(_path);

        Assert.True(MigrationGate.IsHeldElsewhere(Assert.ThrowsAny<IOException>(() => MigrationGate.Enter(_path).Dispose())));
    }

    [Fact]
    public async Task RunAsync_CreatesANewDatabaseInWalMode()
    {
        // The stale lock check relies on it, so opening the file before EF Core creates it would be a regression.
        await RunAsync(_shortTimeout);

        await using var connection = await OpenAsync(_path);
        Assert.Equal("wal", await ScalarAsync(connection, "PRAGMA journal_mode"));
    }

    private static DbContextOptions<AppDbContext> OptionsFor(string path) =>
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite(SqliteTestDatabase.ConnectionStringFor(path)).Options;

    private DatabaseMigrationService CreateService(TimeSpan lockTimeout) => new(new OptionsFactory(_options), _logger) { LockTimeout = lockTimeout };

    private Task RunAsync(TimeSpan lockTimeout) => CreateService(lockTimeout).RunAsync(_ =>
    {
        _hookCalls++;
        return Task.CompletedTask;
    });

    private async Task SeedEarlierDatabaseAsync()
    {
        await using var context = new AppDbContext(_options);
        await context.GetService<IMigrator>().MigrateAsync(EarlierMigration);
        _ = await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO SchoolYears (Id, Label, StartDate, EndDate, Status, ClosedOn) VALUES (1, '2024/25', '2024-08-01', '2025-07-31', 'Closed', '2025-07-31'), (2, '2025/26', '2025-08-01', '2026-07-31', 'Active', NULL);
            INSERT INTO Students (Id, FirstName, LastName, Status) VALUES (1, 'Test', 'Student One', 'Active'), (2, 'Test', 'Student Two', 'Active');
            INSERT INTO ClassGroups (Id, CohortLabel, FoundedInSchoolYearId, Status) VALUES (1, 'Test cohort', 1, 'Active');
            INSERT INTO ClassInstances (Id, ClassGroupId, Name, SchoolYearId, Status) VALUES (1, 1, '5A', 1, 'Active'), (2, 1, '6A', 2, 'Active');
            INSERT INTO Enrollments (Id, StudentId, ClassInstanceId, JoinedOn) VALUES (1, 1, 1, '2024-08-01'), (2, 2, 2, '2025-08-01');
            INSERT INTO Subjects (Id, IsActive, Name, ShortCode) VALUES (1, 1, 'Subject A', 'SA');
            INSERT INTO BucketTemplates (Id, SubjectId, Name, Weight, SortOrder) VALUES (1, 1, 'Written', '100.0', 1);
            INSERT INTO SubjectInstances (Id, ClassInstanceId, SubjectId) VALUES (1, 1, 1), (2, 2, 1);
            INSERT INTO GradeBuckets (Id, SubjectInstanceId, Name, Weight, SortOrder) VALUES (1, 1, 'Written', '100.0', 1), (2, 2, 'Written', '100.0', 1);
            INSERT INTO Grades (Id, GradeBucketId, StudentId, Value, RecordedOn, Label, Comment) VALUES (1, 1, 1, '2.3', '2025-01-10', 'Test 1', 'Synthetic'), (2, 2, 2, '1.0', '2026-01-10', NULL, NULL), (3, 2, 2, '4.7', '2026-02-10', 'Test 2', NULL);
            INSERT INTO Notes (Id, StudentId, SchoolYearId, ClassInstanceId, Text, CreatedOn) VALUES (1, 1, 1, 1, 'Synthetic note', '2025-01-11');
            INSERT INTO AuditEntries (Id, EntityType, EntityId, Field, OldValue, NewValue, ChangedOn, Reason) VALUES (1, 'Grade', 1, 'Value', '3.0', '2.3', '2025-09-01', 'Synthetic');
            """);
    }

    // Every row of every table of the earlier schema, with the columns that schema had.
    private static async Task<List<string>> ReadAllRowsAsync(string path)
    {
        string[] queries =
        [
            "SELECT 'SchoolYears', Id, Label, StartDate, EndDate, Status, ClosedOn, UnlockedUntil FROM SchoolYears ORDER BY Id",
            "SELECT 'Students', Id, FirstName, LastName, DateOfBirth, Status FROM Students ORDER BY Id",
            "SELECT 'Teachers', Id, DisplayName, IsCurrentUser FROM Teachers ORDER BY Id",
            "SELECT 'ClassGroups', Id, CohortLabel, FoundedInSchoolYearId, Status FROM ClassGroups ORDER BY Id",
            "SELECT 'ClassInstances', Id, ClassGroupId, SchoolYearId, Name, TeacherId, Status FROM ClassInstances ORDER BY Id",
            "SELECT 'Enrollments', Id, StudentId, ClassInstanceId, JoinedOn, LeftOn FROM Enrollments ORDER BY Id",
            "SELECT 'Subjects', Id, Name, ShortCode, IsActive FROM Subjects ORDER BY Id",
            "SELECT 'BucketTemplates', Id, SubjectId, Name, Weight, SortOrder FROM BucketTemplates ORDER BY Id",
            "SELECT 'SubjectInstances', Id, ClassInstanceId, SubjectId, TeacherId FROM SubjectInstances ORDER BY Id",
            "SELECT 'SubjectParticipations', Id, SubjectInstanceId, StudentId, Mode, \"From\", \"To\" FROM SubjectParticipations ORDER BY Id",
            "SELECT 'GradeBuckets', Id, SubjectInstanceId, Name, Weight, SortOrder FROM GradeBuckets ORDER BY Id",
            "SELECT 'Grades', Id, GradeBucketId, StudentId, Value, RecordedOn, Label, Comment FROM Grades ORDER BY Id",
            "SELECT 'Notes', Id, StudentId, SchoolYearId, ClassInstanceId, Category, Text, CreatedOn, LastEditedOn, ArchivedOn FROM Notes ORDER BY Id",
            "SELECT 'AuditEntries', Id, EntityType, EntityId, Field, OldValue, NewValue, ChangedOn, Reason FROM AuditEntries ORDER BY Id",
        ];

        await using var connection = await OpenAsync(path);
        var rows = new List<string>();
        foreach (var query in queries)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
            }
        }

        return rows;
    }

    private static async Task<List<string>> ReadPendingAsync(string path)
    {
        await using var context = new AppDbContext(OptionsFor(path));
        return [.. await context.Database.GetPendingMigrationsAsync()];
    }

    // The row as a killed process leaves it, for tests that need no real kill.
    private async Task InsertLockRowAsync()
    {
        await using var connection = await OpenAsync(_path);
        _ = await ScalarAsync(connection, "INSERT INTO \"__EFMigrationsLock\" (Id, Timestamp) VALUES (1, '2026-01-01 00:00:00+00:00')");
    }

    private async Task LeaveWalModeAsync()
    {
        await using var connection = await OpenAsync(_path);
        Assert.Equal("delete", await ScalarAsync(connection, "PRAGMA journal_mode = DELETE"));
    }

    // A connection that keeps every other one out until it is closed.
    private async Task<SqliteConnection> LockFileAsync()
    {
        var connection = await OpenAsync(_path);
        _ = await ScalarAsync(connection, "PRAGMA locking_mode = EXCLUSIVE");
        _ = await ScalarAsync(connection, "BEGIN EXCLUSIVE; COMMIT");
        return connection;
    }

    private MappedFile MapSharedMemoryFile() => new(_path + "-shm");

    private async Task<long> CountLockRowsAsync()
    {
        await using var connection = await OpenAsync(_path);
        return (long)(await ScalarAsync(connection, "SELECT COUNT(*) FROM \"__EFMigrationsLock\""))!;
    }

    private static async Task<SqliteConnection> OpenAsync(string path)
    {
        var connection = new SqliteConnection(SqliteTestDatabase.ConnectionStringFor(path));
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    /// <summary>A file of the size SQLite uses, mapped into this process without any file lock.</summary>
    private sealed class MappedFile : IDisposable
    {
        private const int Size = 32 * 1024;

        private readonly MemoryMappedFile _file;
        private readonly MemoryMappedViewAccessor _view;

        public MappedFile(string path)
        {
            // SQLite opens the file for writing as well, so it must be shared.
            var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            stream.SetLength(Size);
            _file = MemoryMappedFile.CreateFromFile(stream, mapName: null, Size, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
            _view = _file.CreateViewAccessor(0, Size);
        }

        public void Dispose()
        {
            _view.Dispose();
            _file.Dispose();
        }
    }

    private sealed class OptionsFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }
}
