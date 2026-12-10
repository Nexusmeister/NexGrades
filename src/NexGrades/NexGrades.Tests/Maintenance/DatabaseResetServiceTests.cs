using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Maintenance;
using NexGrades.Domain.SchoolYears;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Maintenance;

public sealed class DatabaseResetServiceTests : IDisposable
{
    private static readonly DateTime _now = new(2026, 11, 15, 10, 30, 0);

    private readonly SqliteTestDatabase _db = new();
    private readonly FixedClock _clock = new(_now);
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"nexgrades-reset-{Guid.NewGuid():N}");

    public void Dispose()
    {
        _db.Dispose();
        foreach (var path in new[] { Marker, _db.DbPath + DatabaseResetService.MarkerSuffix + ".tmp", Resetting }.Concat(Sidecars))
        {
            File.Delete(path);
        }

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of the temp folder.
        }
    }

    private string BackupDirectory => Path.Combine(_root, "backups");

    private string Marker => DatabaseResetService.MarkerPathFor(_db.DbPath);

    private string Resetting => _db.DbPath + DatabaseResetService.ResettingSuffix;

    private string[] Sidecars => [_db.DbPath + "-wal", _db.DbPath + "-shm", _db.DbPath + "-journal"];

    private DatabaseResetService CreateService(int attempts = 25, int delayMs = 200) =>
        new(
            new DatabaseBackupService(_db.CreateContextFactory(), _clock, NullLogger<DatabaseBackupService>.Instance),
            NullLogger<DatabaseResetService>.Instance,
            attempts,
            TimeSpan.FromMilliseconds(delayMs));

    private async Task SeedAsync()
    {
        await using var context = _db.CreateContext();
        _ = context.Subjects.Add(new Subject { Name = "Subject A", ShortCode = "SA" });
        _ = context.Students.Add(new Student { FirstName = "First", LastName = "Last" });
        _ = await context.SaveChangesAsync();
    }

    private void CreateSidecars()
    {
        foreach (var path in Sidecars)
        {
            File.WriteAllText(path, "x");
        }
    }

    private async Task<string> ScheduleAsync() =>
        await CreateService().ScheduleResetAsync(_db.DbPath, BackupDirectory, "1.0.0");

    private static async Task<int> CountAsync(string databasePath, Func<AppDbContext, Task<int>> count)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(SqliteTestDatabase.ConnectionStringFor(databasePath)).Options;
        await using var context = new AppDbContext(options);
        return await count(context);
    }

    [Fact]
    public async Task ScheduleResetAsync_WritesVerifiedBackupAndMarker_AndLeavesTheDatabaseUnchanged()
    {
        await SeedAsync();

        var backupPath = await ScheduleAsync();

        Assert.True(File.Exists(backupPath));
        Assert.Equal(backupPath, (await File.ReadAllTextAsync(Marker)).Trim());
        Assert.Equal(1, await CountAsync(backupPath, c => c.Subjects.CountAsync()));
        Assert.Equal(1, await CountAsync(backupPath, c => c.Students.CountAsync()));
        Assert.Equal("ok", await QuickCheckAsync(backupPath));
        Assert.Equal(1, await CountAsync(_db.DbPath, c => c.Subjects.CountAsync()));
        Assert.True(DatabaseResetService.IsResetPending(_db.DbPath));
    }

    private static async Task<string?> QuickCheckAsync(string path)
    {
        await using var connection = new SqliteConnection(SqliteTestDatabase.ConnectionStringFor(path));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check";
        return (string?)await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task ScheduleResetAsync_Throws_WhenTheDatabaseFileIsMissing()
    {
        var missing = Path.Combine(_root, "missing.db");

        _ = await Assert.ThrowsAsync<InvariantViolationException>(() =>
            CreateService().ScheduleResetAsync(missing, BackupDirectory, "1.0.0"));

        Assert.False(File.Exists(DatabaseResetService.MarkerPathFor(missing)));
        Assert.False(Directory.Exists(BackupDirectory));
    }

    [Fact]
    public async Task ScheduleResetAsync_WritesNoMarker_WhenTheBackupFails()
    {
        _ = Directory.CreateDirectory(_root);
        var blocker = Path.Combine(_root, "blocked");
        await File.WriteAllTextAsync(blocker, "a file where the folder should be");

        _ = await Assert.ThrowsAnyAsync<Exception>(() =>
            CreateService().ScheduleResetAsync(_db.DbPath, blocker, "1.0.0"));

        Assert.False(File.Exists(Marker));
        Assert.False(DatabaseResetService.IsResetPending(_db.DbPath));
        Assert.True(File.Exists(_db.DbPath));
    }

    [Fact]
    public async Task ApplyPendingResetAsync_ReturnsNotPending_WithoutMarker()
    {
        await SeedAsync();

        var outcome = await CreateService().ApplyPendingResetAsync(_db.DbPath);

        Assert.Equal(DatabaseResetOutcome.NotPending, outcome);
        Assert.Equal(1, await CountAsync(_db.DbPath, c => c.Subjects.CountAsync()));
    }

    [Fact]
    public async Task ApplyPendingResetAsync_RemovesDatabaseSidecarsAndMarker_KeepsBackup_AndFreshDatabaseHasOneActiveYear()
    {
        await SeedAsync();
        var backupPath = await ScheduleAsync();
        CreateSidecars();

        var outcome = await CreateService().ApplyPendingResetAsync(_db.DbPath);

        Assert.Equal(DatabaseResetOutcome.Applied, outcome);
        Assert.False(File.Exists(_db.DbPath));
        Assert.False(File.Exists(Resetting));
        Assert.All(Sidecars, path => Assert.False(File.Exists(path)));
        Assert.False(File.Exists(Marker));
        Assert.Equal(1, await CountAsync(backupPath, c => c.Students.CountAsync()));

        await using (var migrating = new AppDbContext(_db.Options))
        {
            await migrating.Database.MigrateAsync();
        }

        await new SchoolYearService(_db.CreateContextFactory(), _clock, NullLogger<SchoolYearService>.Instance).EnsureActiveYearAsync();

        await using var fresh = _db.CreateContext();
        Assert.Equal(1, await fresh.SchoolYears.CountAsync(y => y.Status == SchoolYearStatus.Active));
        Assert.Equal(0, await fresh.Students.CountAsync());
    }

    [Fact]
    public async Task ApplyPendingResetAsync_Abandons_WhenTheBackupIsMissing()
    {
        await SeedAsync();
        await File.WriteAllTextAsync(Marker, Path.Combine(BackupDirectory, "gone.db"));

        var outcome = await CreateService().ApplyPendingResetAsync(_db.DbPath);

        Assert.Equal(DatabaseResetOutcome.Abandoned, outcome);
        Assert.False(File.Exists(Marker));
        Assert.Equal(1, await CountAsync(_db.DbPath, c => c.Subjects.CountAsync()));
    }

    [Fact]
    public async Task ApplyPendingResetWithReasonAsync_ReportsBackupMissing_WhenTheBackupIsMissing()
    {
        await SeedAsync();
        await File.WriteAllTextAsync(Marker, Path.Combine(BackupDirectory, "gone.db"));

        var result = await CreateService().ApplyPendingResetWithReasonAsync(_db.DbPath);

        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.BackupMissing), result);
    }

    [Fact]
    public async Task ApplyPendingResetWithReasonAsync_ReportsFileInUse_WhileAnotherConnectionKeepsTheDatabaseOpen()
    {
        await SeedAsync();
        _ = await ScheduleAsync();
        await using var connection = new SqliteConnection(_db.ConnectionString);
        await connection.OpenAsync();

        var result = await CreateService(attempts: 2, delayMs: 10).ApplyPendingResetWithReasonAsync(_db.DbPath);

        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.FileInUse), result);
    }

    [Fact]
    public async Task ApplyPendingResetWithReasonAsync_ReportsDatabaseExists_WhenResumingAndTheDatabaseExists()
    {
        await SeedAsync();
        _ = await ScheduleAsync();
        await File.WriteAllTextAsync(Resetting, "stale");

        var result = await CreateService().ApplyPendingResetWithReasonAsync(_db.DbPath);

        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.DatabaseExists), result);
    }

    [Fact]
    public async Task ApplyPendingResetWithReasonAsync_ReportsNoReason_ForAppliedAndNotPending()
    {
        await SeedAsync();
        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.NotPending), await CreateService().ApplyPendingResetWithReasonAsync(_db.DbPath));

        _ = await ScheduleAsync();
        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.Applied), await CreateService().ApplyPendingResetWithReasonAsync(_db.DbPath));
    }

    [Fact]
    public async Task ApplyPendingResetAsync_Abandons_WhenTheMarkerIsEmpty()
    {
        await SeedAsync();
        await File.WriteAllTextAsync(Marker, string.Empty);

        var outcome = await CreateService().ApplyPendingResetAsync(_db.DbPath);

        Assert.Equal(DatabaseResetOutcome.Abandoned, outcome);
        Assert.False(File.Exists(Marker));
        Assert.Equal(1, await CountAsync(_db.DbPath, c => c.Subjects.CountAsync()));
    }

    [Fact]
    public async Task ApplyPendingResetAsync_Abandons_WhileAnotherConnectionKeepsTheDatabaseOpen()
    {
        await SeedAsync();
        var backupPath = await ScheduleAsync();
        CreateSidecars();
        await using var connection = new SqliteConnection(_db.ConnectionString);
        await connection.OpenAsync();

        var outcome = await CreateService(attempts: 2, delayMs: 10).ApplyPendingResetAsync(_db.DbPath);

        Assert.Equal(DatabaseResetOutcome.Abandoned, outcome);
        Assert.True(File.Exists(_db.DbPath));
        Assert.False(File.Exists(Marker));
        Assert.All(Sidecars, path => Assert.True(File.Exists(path)));
        Assert.False(File.Exists(Resetting));
        Assert.True(File.Exists(backupPath));
    }

    [Fact]
    public async Task ApplyPendingResetAsync_Abandons_AndKeepsTheDatabaseAndSidecars_WhenResumingAndTheDatabaseExists()
    {
        await SeedAsync();
        var backupPath = await ScheduleAsync();
        CreateSidecars();
        await File.WriteAllTextAsync(Resetting, "stale");

        var outcome = await CreateService().ApplyPendingResetAsync(_db.DbPath);

        Assert.Equal(DatabaseResetOutcome.Abandoned, outcome);
        Assert.False(File.Exists(Resetting));
        Assert.False(File.Exists(Marker));
        Assert.True(File.Exists(_db.DbPath));
        Assert.All(Sidecars, path => Assert.True(File.Exists(path)));
        Assert.True(File.Exists(backupPath));
        Assert.Equal(1, await CountAsync(_db.DbPath, c => c.Subjects.CountAsync()));
    }

    [Fact]
    public async Task ApplyPendingResetAsync_Applies_WhenTheConnectionIsReleasedDuringTheRetries()
    {
        _ = await ScheduleAsync();
        var connection = new SqliteConnection(_db.ConnectionString);
        await connection.OpenAsync();
        var release = Task.Run(async () =>
        {
            await Task.Delay(50);
            await connection.DisposeAsync();
        });

        var outcome = await CreateService(attempts: 20, delayMs: 20).ApplyPendingResetAsync(_db.DbPath);
        await release;

        Assert.Equal(DatabaseResetOutcome.Applied, outcome);
        Assert.False(File.Exists(_db.DbPath));
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public async Task ApplyPendingResetAsync_FinishesAnInterruptedReset()
    {
        var backupPath = await ScheduleAsync();
        File.Move(_db.DbPath, Resetting);
        await File.WriteAllTextAsync(_db.DbPath + "-wal", "x");

        var outcome = await CreateService().ApplyPendingResetAsync(_db.DbPath);

        Assert.Equal(DatabaseResetOutcome.Applied, outcome);
        Assert.False(File.Exists(Resetting));
        Assert.False(File.Exists(_db.DbPath + "-wal"));
        Assert.False(File.Exists(Marker));
        Assert.True(File.Exists(backupPath));
    }

    [Fact]
    public async Task ScheduleResetAsync_WritesNoMarker_AndKeepsTheData_WhenTheBackupFailsItsIntegrityCheck()
    {
        await SeedAsync();
        var service = new DatabaseResetService(
            new DatabaseBackupService(_db.CreateContextFactory(), _clock, NullLogger<DatabaseBackupService>.Instance, new FakeIntegrityCheck(false)),
            NullLogger<DatabaseResetService>.Instance);

        _ = await Assert.ThrowsAsync<InvariantViolationException>(() => service.ScheduleResetAsync(_db.DbPath, BackupDirectory, "1.0.0"));

        Assert.False(File.Exists(Marker));
        Assert.False(DatabaseResetService.IsResetPending(_db.DbPath));
        Assert.Empty(Directory.EnumerateFiles(BackupDirectory, "*.db"));
        Assert.Equal(1, await CountAsync(_db.DbPath, c => c.Subjects.CountAsync()));
        Assert.Equal(1, await CountAsync(_db.DbPath, c => c.Students.CountAsync()));
    }
}
