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
        var entries = KillDiagnosticsTests.SqliteLog.Where(m => !m.Contains(" 14: ", StringComparison.Ordinal) && m.Contains(Path.GetFileName(_folder), StringComparison.Ordinal)).ToList();
        if (entries.Count > 0)
        {
            throw new InvalidOperationException("round log " + string.Join("\nround log ", entries));
        }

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
        Assert.Equal(1, await CountLockRowsAsync());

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

    [Fact]
    public async Task RunAsync_Starts_WhenTheProcessWasKilledAfterTheLastMigration()
    {
        await SeedEarlierDatabaseAsync();
        var before = await ReadAllRowsAsync(_path);
        await MigrationProcess.KillBeforeAsync(_path, AfterLastMigration);
        Assert.Equal(1, await CountLockRowsAsync());

        await RunAsync(_shortTimeout);

        Assert.Equal(0, _hookCalls);
        Assert.Equal(before, await ReadAllRowsAsync(_path));
    }

    [Fact]
    public async Task RunAsync_FinishesTheFirstMigration_WhenItWasKilledOnANewDatabase()
    {
        await MigrationProcess.KillBeforeAsync(_path, "CREATE TABLE \"Students\"");
        Assert.Equal(1, await CountLockRowsAsync());

        await RunAsync(_shortTimeout);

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
        await MigrationProcess.KillBeforeAsync(_path, InFirstTransaction);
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
    public async Task RunAsync_ThrowsLockedAndKeepsTheLock_WhenTheDatabaseIsNotInWalMode()
    {
        // Without WAL mode an idle owner holds no file lock, so the row cannot be proved stale.
        await SeedEarlierDatabaseAsync();
        await MigrationProcess.KillBeforeAsync(_path, InFirstTransaction);
        await using (var connection = await OpenAsync(_path))
        {
            Assert.Equal("delete", await ScalarAsync(connection, "PRAGMA journal_mode = DELETE"));
        }

        _ = await Assert.ThrowsAsync<DatabaseMigrationLockedException>(() => RunAsync(_shortTimeout));

        Assert.Equal(1, await CountLockRowsAsync());
        Assert.Equal(0, _hookCalls);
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
    public async Task RunAsync_ThrowsUnauthorizedAccess_WhenTheGateFileCannotBeWritten()
    {
        // A folder in its place is refused like a file in a folder without write permission.
        await SeedEarlierDatabaseAsync();
        _ = Directory.CreateDirectory(_path + MigrationGate.FileSuffix);

        _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RunAsync(_shortTimeout));

        Assert.Equal(0, _hookCalls);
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

    private sealed class OptionsFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }
}
