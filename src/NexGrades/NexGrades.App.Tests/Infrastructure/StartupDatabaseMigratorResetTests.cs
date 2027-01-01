using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Infrastructure;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Services;
using NexGrades.Domain.Maintenance;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class StartupDatabaseMigratorResetTests : IDisposable
{
    private readonly ResetTestEnvironment _environment = new();
    private readonly FakeUserSettingsStore _settings = new();
    private readonly StartupResetOutcome _outcome = new();

    public void Dispose() => _environment.Dispose();

    private StartupDatabaseMigrator CreateMigrator()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_environment.DatabasePath};Pooling=False").Options;
        var factory = new OptionsFactory(options);
        return new StartupDatabaseMigrator(
            _environment.CreateResetService(),
            new DatabaseMigrationService(factory, NullLogger<DatabaseMigrationService>.Instance),
            _environment.CreateBackupService(),
            new MigrationBackupMarker(NullLogger<MigrationBackupMarker>.Instance),
            new DatabaseBackupComparer(NullLogger<DatabaseBackupComparer>.Instance),
            new DatabaseBackupLocation(_environment.BackupDirectory),
            new DatabaseLocation($"Data Source={_environment.DatabasePath}", IsOverride: false),
            _settings,
            NullLoggerFactory.Instance,
            _outcome);
    }

    private async Task<int> CountAppliedMigrationsAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_environment.DatabasePath};Pooling=False").Options;
        await using var context = new AppDbContext(options);
        return (await context.Database.GetAppliedMigrationsAsync()).Count();
    }

    [Fact]
    public async Task RunAsync_AppliesAPendingResetBeforeMigrating_AndStartsWithANewMigratedDatabase()
    {
        await _environment.AddSubjectAsync();
        var backupPath = await _environment.CreateResetService().ScheduleResetAsync(_environment.DatabasePath, _environment.BackupDirectory, "1.0.0");
        await File.WriteAllTextAsync(MigrationBackupMarker.MarkerPathFor(_environment.DatabasePath), backupPath);

        await CreateMigrator().RunAsync();

        Assert.False(File.Exists(MigrationBackupMarker.MarkerPathFor(_environment.DatabasePath)));
        Assert.False(File.Exists(_environment.MarkerPath));
        Assert.Equal(0, await _environment.CountSubjectsAsync());
        Assert.True(await CountAppliedMigrationsAsync() > 0);
        Assert.Equal(backupPath, Assert.Single(Directory.EnumerateFiles(_environment.BackupDirectory)));
    }

    [Fact]
    public async Task RunAsync_StartsNormallyWithUnchangedData_WhenTheDatabaseFileStaysLocked()
    {
        await _environment.AddSubjectAsync();
        _ = await _environment.CreateResetService().ScheduleResetAsync(_environment.DatabasePath, _environment.BackupDirectory, "1.0.0");
        var appliedBefore = await CountAppliedMigrationsAsync();
        await using var connection = new SqliteConnection($"Data Source={_environment.DatabasePath};Pooling=False");
        await connection.OpenAsync();

        await CreateMigrator().RunAsync();

        Assert.False(File.Exists(_environment.MarkerPath));
        Assert.True(File.Exists(_environment.DatabasePath));
        await connection.CloseAsync();
        Assert.Equal(appliedBefore, await CountAppliedMigrationsAsync());
        Assert.Equal(1, await _environment.CountSubjectsAsync());
    }

    [Fact]
    public async Task RunAsync_ThrowsResetFailedAndMigratesNothing_WhenAJournalFileCannotBeDeleted()
    {
        await _environment.AddSubjectAsync();
        _ = await _environment.CreateResetService().ScheduleResetAsync(_environment.DatabasePath, _environment.BackupDirectory, "1.0.0");
        File.Move(_environment.DatabasePath, _environment.DatabasePath + ".resetting");
        _ = Directory.CreateDirectory(_environment.DatabasePath + "-journal");

        var thrown = await Assert.ThrowsAsync<DatabaseResetFailedException>(() => CreateMigrator().RunAsync());

        Assert.NotNull(thrown.InnerException);
        Assert.Equal(DatabaseResetFailedException.DefaultMessage, thrown.Message);
        Assert.True(File.Exists(_environment.MarkerPath));
        Assert.False(File.Exists(_environment.DatabasePath));
    }

    [Fact]
    public async Task RunAsync_LeavesTheDatabaseUnchanged_WhenNoResetIsPending()
    {
        await _environment.AddSubjectAsync();

        await CreateMigrator().RunAsync();

        Assert.Equal(1, await _environment.CountSubjectsAsync());
        Assert.False(Directory.Exists(_environment.BackupDirectory));
    }

    [Fact]
    public async Task RunAsync_RecordsApplied_AfterAReset()
    {
        await _environment.AddSubjectAsync();
        _ = await _environment.CreateResetService().ScheduleResetAsync(_environment.DatabasePath, _environment.BackupDirectory, "1.0.0");

        await CreateMigrator().RunAsync();

        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.Applied), _outcome.Result);
        Assert.False(_outcome.TryTakeAbandonedNotice(out _));
    }

    [Fact]
    public async Task RunAsync_RecordsNothingPending_WhenNoResetIsScheduled()
    {
        await _environment.AddSubjectAsync();

        await CreateMigrator().RunAsync();

        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.NotPending), _outcome.Result);
        Assert.False(_outcome.TryTakeAbandonedNotice(out _));
    }

    [Fact]
    public async Task RunAsync_RecordsAbandonedWithFileInUse_WhenTheDatabaseFileStaysLocked()
    {
        await _environment.AddSubjectAsync();
        _ = await _environment.CreateResetService().ScheduleResetAsync(_environment.DatabasePath, _environment.BackupDirectory, "1.0.0");
        await using var connection = new SqliteConnection($"Data Source={_environment.DatabasePath};Pooling=False");
        await connection.OpenAsync();

        await CreateMigrator().RunAsync();

        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.FileInUse), _outcome.Result);
        Assert.True(_outcome.TryTakeAbandonedNotice(out var reason));
        Assert.Equal(DatabaseResetAbandonReason.FileInUse, reason);
        Assert.False(_outcome.TryTakeAbandonedNotice(out _));
    }

    [Fact]
    public async Task RunAsync_RecordsAbandonedWithBackupMissing_WhenTheBackupIsGone()
    {
        await _environment.AddSubjectAsync();
        var backupPath = await _environment.CreateResetService().ScheduleResetAsync(_environment.DatabasePath, _environment.BackupDirectory, "1.0.0");
        File.Delete(backupPath);

        await CreateMigrator().RunAsync();

        Assert.Equal(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.BackupMissing), _outcome.Result);
        Assert.Equal(1, await _environment.CountSubjectsAsync());
    }

    private sealed class OptionsFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }
}
