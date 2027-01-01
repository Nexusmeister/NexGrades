#nullable enable

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data;
using NexGrades.Data.Services;
using NexGrades.Domain.Export;
using NexGrades.Domain.Grades;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Migrations;

/// <summary>
/// The upgrade of a teacher's database to the parent columns (decision record 0005): no row and no value may change,
/// and an interrupted upgrade must succeed later. The seed is written with SQL, because the model already has the
/// new columns.
/// </summary>
public sealed class BucketParentsMigrationTests() : MigrationUpgradeTestBase(PreviousMigration, Migration, Seed)
{
    private const string PreviousMigration = "20261209134011_AddGradeBucketArchivedOn";

    private const string Migration = "20261231193934_AddBucketParents";

    // A closed year (1) and an active one (2). Subject instance 1 and 2 have two active categories each, instance 1 also
    // an archived one. Student 1 and 2 are in the closed year's class, 3 in the active one.
    private const string Seed =
        """
        INSERT INTO SchoolYears (Id, EndDate, Label, StartDate, Status, ClosedOn) VALUES
            (1, '2025-07-31 00:00:00', '2024/25', '2024-08-01 00:00:00', 'Closed', '2025-07-31 00:00:00'),
            (2, '2026-07-31 00:00:00', '2025/26', '2025-08-01 00:00:00', 'Active', NULL);
        INSERT INTO ClassGroups (Id, CohortLabel, FoundedInSchoolYearId, Status) VALUES (1, 'Test cohort', 1, 'Active'), (2, 'Test cohort B', 2, 'Active');
        INSERT INTO ClassInstances (Id, ClassGroupId, Name, SchoolYearId, Status) VALUES (1, 1, '5A', 1, 'RolledForward'), (2, 2, '6B', 2, 'Active');
        INSERT INTO Students (Id, FirstName, LastName, Status) VALUES (1, 'Test', 'Alpha', 'Active'), (2, 'Test', 'Beta', 'Active'), (3, 'Test', 'Gamma', 'Active');
        INSERT INTO Enrollments (Id, ClassInstanceId, JoinedOn, StudentId) VALUES
            (1, 1, '2024-08-01 00:00:00', 1), (2, 1, '2024-08-01 00:00:00', 2), (3, 2, '2025-08-01 00:00:00', 3);
        INSERT INTO Subjects (Id, IsActive, Name, ShortCode) VALUES (1, 1, 'Subject A', 'SA');
        INSERT INTO BucketTemplates (Id, Name, SortOrder, SubjectId, Weight, ArchivedOn) VALUES
            (1, 'Written', 1, 1, '60.0', NULL), (2, 'Oral', 2, 1, '40.0', NULL), (3, 'Old', 3, 1, '10.0', '2025-01-01 00:00:00');
        INSERT INTO SubjectInstances (Id, ClassInstanceId, SubjectId) VALUES (1, 1, 1), (2, 2, 1);
        INSERT INTO GradeBuckets (Id, Name, SortOrder, SubjectInstanceId, Weight, ArchivedOn) VALUES
            (1, 'Written', 1, 1, '60.0', NULL), (2, 'Oral', 2, 1, '40.0', NULL), (3, 'Old', 3, 1, '10.0', '2025-01-01 00:00:00'),
            (4, 'Written', 1, 2, '50.0', NULL), (5, 'Oral', 2, 2, '50.0', NULL);
        INSERT INTO Assessments (Id, Date, GradeBucketId, Title, VoidedOn) VALUES
            (1, '2024-09-15', 1, 'Test one', NULL), (2, '2024-10-15', 1, 'Test voided', '2024-10-20 00:00:00'),
            (3, '2025-09-15', 4, 'Test two', NULL);
        INSERT INTO Grades (Id, AssessmentId, Comment, GradeBucketId, Label, RecordedOn, StudentId, Value, VoidedOn) VALUES
            (1, 1, 'Comment', 1, NULL, '2024-09-15', 1, '1.0', NULL),
            (2, NULL, NULL, 1, 'Extra', '2024-09-20', 1, '2.0', NULL),
            (3, NULL, NULL, 1, NULL, '2024-09-21', 1, '6.0', '2024-09-22 00:00:00'),
            (4, 2, NULL, 1, NULL, '2024-10-15', 1, '6.0', NULL),
            (5, NULL, NULL, 2, NULL, '2024-11-01', 1, '3.0', NULL),
            (6, 1, NULL, 1, NULL, '2024-09-15', 2, '4.0', NULL),
            (7, 3, NULL, 4, NULL, '2025-09-15', 3, '2.0', NULL),
            (8, NULL, NULL, 5, NULL, '2025-09-16', 3, '3.0', NULL);
        INSERT INTO FinalGrades (Id, OverrideValue, StudentId, SubjectInstanceId) VALUES (1, '3.0', 2, 1);
        INSERT INTO AuditEntries (Id, EntityId, EntityType, Field, NewValue, OldValue, Reason, ChangedOn) VALUES
            (1, 1, 'Grade', 'Value', '1.0', '2.0', 'Test reason', '2025-08-02 00:00:00');
        """;

    private static Task<bool> HasParentIdAsync(string path, string table) => HasColumnAsync(path, table, "ParentId");

    [Fact]
    public async Task Migrate_ChangesNoRowOrValue_WhenAddingParentIds()
    {
        await SeedPreviousVersionAsync();
        var before = await DumpAsync(DatabasePath);
        Assert.False(await HasParentIdAsync(DatabasePath, "GradeBuckets"));
        Assert.Equal(8, before["Grades"].Rows.Count);

        await MigrateAsync();

        AssertSameData(before, await DumpAsync(DatabasePath, before));
        Assert.Equal(["ParentId=<null>"], (await QueryAsync(DatabasePath, "SELECT DISTINCT ParentId FROM GradeBuckets")));
        Assert.Equal(["ParentId=<null>"], (await QueryAsync(DatabasePath, "SELECT DISTINCT ParentId FROM BucketTemplates")));
        Assert.Equal(["integrity_check=ok"], await QueryAsync(DatabasePath, "PRAGMA integrity_check"));
        Assert.Empty(await QueryAsync(DatabasePath, "PRAGMA foreign_key_check"));
        Assert.Empty(await QueryAsync(DatabasePath, "SELECT * FROM pragma_foreign_key_list('GradeBuckets') WHERE \"from\" = 'ParentId'"));
        Assert.Empty(await QueryAsync(DatabasePath, "SELECT * FROM pragma_foreign_key_list('BucketTemplates') WHERE \"from\" = 'ParentId'"));
    }

    // Written out by hand from the seed: per student the cells of the export (grades and average of "Written", grades
    // and average of "Oral", subject average, final grade) as the version before the migration calculates them.
    [Theory]
    [InlineData(1, 1, "Alpha, Test", "1; 2|1.5|3|3|2.1|2|-")]
    [InlineData(1, 2, "Beta, Test", "4|4|-|-|4|3|-")]
    [InlineData(2, 3, "Gamma, Test", "2|2|3|3|2.5|3|-")]
    public async Task Migrate_KeepsEveryAverageProposalAndExportCell(
        int subjectInstanceId, int studentId, string studentName, string cells)
    {
        await SeedPreviousVersionAsync();
        await MigrateAsync();
        await MigrateToLatestAsync();

        var factory = new Factory(Options());
        var sheet = await new GradeSheetService(factory, new FixedClock(new DateTime(2025, 10, 1)))
            .GetGradeSheetAsync(subjectInstanceId);
        var table = await new SubjectOverviewExportService(factory).BuildAsync(subjectInstanceId);

        var row = table.Rows.Single(r => r.Cells[0].Text == studentName);
        Assert.Equal(cells, string.Join("|", row.Cells.Skip(1).Select(c =>
            c.Text ?? c.Number?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-")));

        // The grade sheet shows the same subject average as the export.
        Assert.Equal(row.Cells[^3].Number, sheet.Students.Single(s => s.StudentId == studentId).SubjectAverage);
    }

    [Fact]
    public async Task GenerateScript_RebuildsNoTable_ForAddBucketParents()
    {
        await using var context = new AppDbContext(Options());

        var script = context.GetService<IMigrator>().GenerateScript(PreviousMigration, Migration);

        Assert.Contains("ADD \"ParentId\"", script, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ef_temp", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FOREIGN KEY", script, StringComparison.OrdinalIgnoreCase);
    }

    // Every point of the migration, from its first statement to the history row that completes it.
    [Theory]
    [InlineData("ALTER TABLE \"GradeBuckets\"")]
    [InlineData("ALTER TABLE \"BucketTemplates\"")]
    [InlineData("IX_GradeBuckets_ParentId")]
    [InlineData("IX_BucketTemplates_ParentId")]
    [InlineData("INSERT INTO \"__EFMigrationsHistory\"")]
    public async Task RunAsync_SucceedsOnTheNextStart_WhenTheMigrationWasInterrupted(string failingStatement)
    {
        await SeedPreviousVersionAsync();
        var before = await DumpAsync(DatabasePath);
        var interrupted = new DatabaseMigrationService(
            new Factory(Options(new FailOnCommand(failingStatement))), NullLogger<DatabaseMigrationService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => interrupted.RunAsync());

        Assert.False(await HasParentIdAsync(DatabasePath, "GradeBuckets"));
        Assert.False(await HasParentIdAsync(DatabasePath, "BucketTemplates"));
        Assert.DoesNotContain(Migration, await AppliedMigrationsAsync(DatabasePath));
        AssertSameData(before, await DumpAsync(DatabasePath, before));

        await new DatabaseMigrationService(new Factory(Options()), NullLogger<DatabaseMigrationService>.Instance).RunAsync();

        Assert.Contains(Migration, await AppliedMigrationsAsync(DatabasePath));
        Assert.True(await HasParentIdAsync(DatabasePath, "GradeBuckets"));
        AssertSameData(before, await DumpAsync(DatabasePath, before));
    }

    // A killed process leaves the database and its write-ahead log as they are in the middle of the migration. The
    // data is rolled back, but EF Core's migration lock row was committed before and stays, and the next start waits
    // for it. That holds for every migration since EF Core 9 and is not solved here.
    [Fact]
    public async Task Migrate_RepeatsCleanly_FromTheFilesOfAKilledMigration_OnceTheLockRowIsRemoved()
    {
        await SeedPreviousVersionAsync();
        var before = await DumpAsync(DatabasePath);
        var copy = DatabasePath + ".killed";
        DeleteOnDispose(copy);
        var snapshot = new FailOnCommand("INSERT INTO \"__EFMigrationsHistory\"", onHit: () =>
        {
            CopyOpenFile(DatabasePath, copy);
            CopyOpenFile(DatabasePath + "-wal", copy + "-wal");
        });
        await using (var context = new AppDbContext(Options(snapshot)))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.Database.MigrateAsync());
        }

        Assert.False(await HasParentIdAsync(copy, "GradeBuckets"));
        Assert.DoesNotContain(Migration, await AppliedMigrationsAsync(copy));
        AssertSameData(before, await DumpAsync(copy, before));
        Assert.Single(await QueryAsync(copy, "SELECT Id FROM __EFMigrationsLock"));

        await QueryAsync(copy, "DELETE FROM __EFMigrationsLock");
        await using (var context = new AppDbContext(OptionsFor(copy)))
        {
            await context.Database.MigrateAsync();
        }

        Assert.True(await HasParentIdAsync(copy, "GradeBuckets"));
        AssertSameData(before, await DumpAsync(copy, before));
    }
}
