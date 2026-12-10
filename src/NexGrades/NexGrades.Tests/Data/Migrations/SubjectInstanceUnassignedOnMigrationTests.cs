using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NexGrades.Data;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Migrations;

public sealed class SubjectInstanceUnassignedOnMigrationTests : IDisposable
{
    private const string PreviousMigration = "20261128163259_AddBucketTemplateArchivedOn";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nexgrades-unassigned-{Guid.NewGuid():N}.db");
    private readonly DbContextOptions<AppDbContext> _options;

    public SubjectInstanceUnassignedOnMigrationTests()
    {
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(SqliteTestDatabase.ConnectionStringFor(_path)).Options;
    }

    public void Dispose()
    {
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
            // Best-effort cleanup of the temp file.
        }
    }

    [Fact]
    public async Task Migrate_LeavesExistingSubjectInstancesAssigned_WhenAddingUnassignedOn()
    {
        await using (var before = new AppDbContext(_options))
        {
            await before.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await before.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO SchoolYears (Id, EndDate, Label, StartDate, Status) VALUES (1, '2026-07-31', '2025/26', '2025-08-01', 'Active');
                INSERT INTO ClassGroups (Id, CohortLabel, FoundedInSchoolYearId, Status) VALUES (1, 'Test cohort', 1, 'Active');
                INSERT INTO ClassInstances (Id, ClassGroupId, Name, SchoolYearId, Status) VALUES (1, 1, '5A', 1, 'Active');
                INSERT INTO Subjects (Id, IsActive, Name, ShortCode) VALUES (1, 1, 'Subject A', 'SA');
                INSERT INTO SubjectInstances (Id, ClassInstanceId, SubjectId) VALUES (1, 1, 1);
                """);
        }

        await using (var migrating = new AppDbContext(_options))
        {
            await migrating.Database.MigrateAsync();
        }

        await using var after = new AppDbContext(_options);
        var subjectInstance = await after.SubjectInstances.AsNoTracking().SingleAsync();
        Assert.Null(subjectInstance.UnassignedOn);
        Assert.Empty(await after.Database.GetPendingMigrationsAsync());
    }
}
