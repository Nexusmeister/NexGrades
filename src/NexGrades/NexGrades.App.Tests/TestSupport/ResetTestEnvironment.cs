using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Infrastructure;
using NexGrades.Data;
using NexGrades.Domain.Maintenance;

namespace NexGrades.App.Tests.TestSupport;

/// <summary>A migrated database file in a temp folder, with the services that back it up and reset it.</summary>
internal sealed class ResetTestEnvironment : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly DbContextOptions<AppDbContext> _options;

    public ResetTestEnvironment()
    {
        DatabasePath = Path.Combine(_folder.Path, "app.db");
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={DatabasePath};Pooling=False").Options;
        using var context = new AppDbContext(_options);
        context.Database.Migrate();
    }

    public string Root => _folder.Path;

    public string DatabasePath { get; }

    public string BackupDirectory => Path.Combine(_folder.Path, "backups");

    public string MarkerPath => DatabaseResetService.MarkerPathFor(DatabasePath);

    public DatabaseResetService CreateResetService() =>
        new(CreateBackupService(), NullLogger<DatabaseResetService>.Instance);

    public DatabaseBackupService CreateBackupService() =>
        new(new OptionsFactory(_options), new TestClock(new DateTime(2026, 11, 15, 10, 30, 0)), NullLogger<DatabaseBackupService>.Instance);

    public DatabaseResetCoordinator CreateCoordinator(IUserSettingsStore store, string? backupDirectory, string? connectionString = null) =>
        new(
            CreateResetService(),
            new DatabaseLocation(connectionString ?? $"Data Source={DatabasePath}", IsOverride: false),
            new DatabaseBackupLocation(backupDirectory),
            store,
            NullLoggerFactory.Instance);

    public async Task<int> CountSubjectsAsync()
    {
        await using var context = new AppDbContext(_options);
        return await context.Subjects.CountAsync();
    }

    public async Task AddSubjectAsync()
    {
        await using var context = new AppDbContext(_options);
        _ = context.Subjects.Add(new Data.Entities.Subject { Name = "Subject A", ShortCode = "SA" });
        _ = await context.SaveChangesAsync();
    }

    public void Dispose() => _folder.Dispose();

    private sealed class OptionsFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }
}
