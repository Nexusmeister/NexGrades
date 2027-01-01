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
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Migrations;

/// <summary>
/// The upgrade of a database with nested categories to the grade-level columns (decision record 0005): no row and no
/// value may change, no level may appear by itself, and an interrupted upgrade must succeed later.
/// </summary>
public sealed class GradeLevelsMigrationTests() : MigrationUpgradeTestBase(PreviousMigration, Migration, Seed)
{
    private const string PreviousMigration = "20261231193934_AddBucketParents";

    private const string Migration = "20270101060722_AddGradeLevels";

    // A closed year (1) with class "5A" and an active one (2) with class "1/2". The subject and the closed class have
    // "Oral" (30) with "Poem" (40) and "Talk" (60), "Written" (70) and an archived group; the active class has one
    // subcategory. Student 1 and 2 are in the closed year's class, 3 in the active one.
    private const string Seed =
        """
        INSERT INTO SchoolYears (Id, EndDate, Label, StartDate, Status, ClosedOn) VALUES
            (1, '2025-07-31 00:00:00', '2024/25', '2024-08-01 00:00:00', 'Closed', '2025-07-31 00:00:00'),
            (2, '2026-07-31 00:00:00', '2025/26', '2025-08-01 00:00:00', 'Active', NULL);
        INSERT INTO ClassGroups (Id, CohortLabel, FoundedInSchoolYearId, Status) VALUES (1, 'Test cohort', 1, 'Active'), (2, 'Test cohort B', 2, 'Active');
        INSERT INTO ClassInstances (Id, ClassGroupId, Name, SchoolYearId, Status) VALUES (1, 1, '5A', 1, 'RolledForward'), (2, 2, '1/2', 2, 'Active');
        INSERT INTO Students (Id, FirstName, LastName, Status) VALUES (1, 'Test', 'Alpha', 'Active'), (2, 'Test', 'Beta', 'Active'), (3, 'Test', 'Gamma', 'Active');
        INSERT INTO Enrollments (Id, ClassInstanceId, JoinedOn, StudentId) VALUES
            (1, 1, '2024-08-01 00:00:00', 1), (2, 1, '2024-08-01 00:00:00', 2), (3, 2, '2025-08-01 00:00:00', 3);
        INSERT INTO Subjects (Id, IsActive, Name, ShortCode) VALUES (1, 1, 'Subject A', 'SA');
        INSERT INTO BucketTemplates (Id, Name, SortOrder, SubjectId, Weight, ArchivedOn, ParentId) VALUES
            (1, 'Oral', 1, 1, '30.0', NULL, NULL), (2, 'Poem', 2, 1, '40.0', NULL, 1), (3, 'Talk', 3, 1, '60.0', NULL, 1),
            (4, 'Written', 4, 1, '70.0', NULL, NULL),
            (5, 'Old', 5, 1, '10.0', '2025-01-01 00:00:00', NULL), (6, 'Old part', 6, 1, '100.0', '2025-01-01 00:00:00', 5);
        INSERT INTO SubjectInstances (Id, ClassInstanceId, SubjectId) VALUES (1, 1, 1), (2, 2, 1);
        INSERT INTO GradeBuckets (Id, Name, SortOrder, SubjectInstanceId, Weight, ArchivedOn, ParentId) VALUES
            (1, 'Oral', 1, 1, '30.0', NULL, NULL), (2, 'Poem', 2, 1, '40.0', NULL, 1), (3, 'Talk', 3, 1, '60.0', NULL, 1),
            (4, 'Written', 4, 1, '70.0', NULL, NULL), (5, 'Old', 5, 1, '10.0', '2025-01-01 00:00:00', NULL),
            (6, 'Old part', 6, 1, '100.0', '2025-01-01 00:00:00', 5),
            (7, 'Oral', 1, 2, '30.0', NULL, NULL), (8, 'Poem', 2, 2, '100.0', NULL, 7), (9, 'Written', 3, 2, '70.0', NULL, NULL);
        INSERT INTO Assessments (Id, Date, GradeBucketId, Title, VoidedOn) VALUES
            (1, '2024-09-15', 2, 'Test one', NULL), (2, '2024-10-15', 4, 'Test voided', '2024-10-20 00:00:00');
        INSERT INTO Grades (Id, AssessmentId, Comment, GradeBucketId, Label, RecordedOn, StudentId, Value, VoidedOn) VALUES
            (1, 1, 'Comment', 2, NULL, '2024-09-15', 1, '1.0', NULL),
            (2, NULL, NULL, 2, 'Extra', '2024-09-20', 1, '2.0', NULL),
            (3, NULL, NULL, 3, NULL, '2024-09-21', 1, '3.0', NULL),
            (4, NULL, NULL, 4, NULL, '2024-09-22', 1, '2.0', NULL),
            (5, NULL, NULL, 4, NULL, '2024-09-23', 1, '6.0', '2024-09-24 00:00:00'),
            (6, 2, NULL, 4, NULL, '2024-10-15', 1, '6.0', NULL),
            (7, NULL, NULL, 4, NULL, '2024-11-01', 2, '4.0', NULL),
            (8, NULL, NULL, 8, NULL, '2025-09-15', 3, '2.0', NULL),
            (9, NULL, NULL, 9, NULL, '2025-09-16', 3, '3.0', NULL);
        INSERT INTO FinalGrades (Id, OverrideValue, StudentId, SubjectInstanceId) VALUES (1, '3.0', 2, 1);
        INSERT INTO AuditEntries (Id, EntityId, EntityType, Field, NewValue, OldValue, Reason, ChangedOn) VALUES
            (1, 1, 'Grade', 'Value', '1.0', '2.0', 'Test reason', '2025-08-02 00:00:00');
        """;

    private static async Task<(bool Template, bool Class)> HasColumnsAsync(string path) =>
        (await HasColumnAsync(path, "BucketTemplates", "GradeLevel"),
            await HasColumnAsync(path, "ClassInstances", "GradeLevelOverride"));

    [Fact]
    public async Task Migrate_ChangesNoRowOrValue_AndStoresNoLevel()
    {
        await SeedPreviousVersionAsync();
        var before = await DumpAsync(DatabasePath);
        Assert.Equal((false, false), await HasColumnsAsync(DatabasePath));
        Assert.Equal(9, before["Grades"].Rows.Count);

        await MigrateAsync();

        AssertSameData(before, await DumpAsync(DatabasePath, before));
        Assert.Equal(["GradeLevel=<null>"], await QueryAsync(DatabasePath, "SELECT DISTINCT GradeLevel FROM BucketTemplates"));
        Assert.Equal(["GradeLevelOverride=<null>"], await QueryAsync(DatabasePath, "SELECT DISTINCT GradeLevelOverride FROM ClassInstances"));
        Assert.Equal(["integrity_check=ok"], await QueryAsync(DatabasePath, "PRAGMA integrity_check"));
        Assert.Empty(await QueryAsync(DatabasePath, "PRAGMA foreign_key_check"));
    }

    // Written out by hand from the seed: per student the cells of the export as the version before the migration
    // calculates them (grades and average of each category, the average of "Oral" after its subcategories, subject
    // average, final grade).
    [Theory]
    [InlineData(1, 1, "Alpha, Test", "1; 2|1.5|3|3|2.4|2|2|2.12|2|-")]
    [InlineData(1, 2, "Beta, Test", "-|-|-|-|-|4|4|4|3|-")]
    [InlineData(2, 3, "Gamma, Test", "2|2|2|3|3|2.7|3|-")]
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
        Assert.Equal(row.Cells[^3].Number, sheet.Students.Single(s => s.StudentId == studentId).SubjectAverage);
    }

    [Fact]
    public async Task Migrate_KeepsTheStoredLayoutAsTheDefaultLayout()
    {
        await SeedPreviousVersionAsync();
        await MigrateAsync();
        await MigrateToLatestAsync();

        var details = (await new SubjectService(new Factory(Options()), new FixedClock(new DateTime(2025, 10, 1)))
            .GetSubjectForEditAsync(1, "Overall"))!;

        Assert.Empty(details.LevelLayouts);
        Assert.Equal(["Oral", "Written", "Old"], details.Templates.Select(t => t.Name));
        Assert.Equal(["Poem", "Talk"], details.Templates[0].Children!.Select(t => t.Name));
        Assert.True(details.Templates[2].Children![0].ArchivedWithParent);
    }

    [Fact]
    public async Task GenerateScript_OnlyAddsTwoColumns_ForAddGradeLevels()
    {
        await using var context = new AppDbContext(Options());

        var script = context.GetService<IMigrator>().GenerateScript(PreviousMigration, Migration);

        Assert.Equal(2, script.Split("ALTER TABLE", StringSplitOptions.None).Length - 1);
        Assert.Contains("ALTER TABLE \"BucketTemplates\" ADD \"GradeLevel\" INTEGER NULL;", script, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE \"ClassInstances\" ADD \"GradeLevelOverride\" INTEGER NULL;", script, StringComparison.Ordinal);
        foreach (var unwanted in new[] { "DROP TABLE", "CREATE TABLE", "CREATE INDEX", "ef_temp", "FOREIGN KEY", "UPDATE " })
        {
            Assert.DoesNotContain(unwanted, script, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Every point of the migration, from its first statement to the history row that completes it.
    [Theory]
    [InlineData("ALTER TABLE \"ClassInstances\"")]
    [InlineData("ALTER TABLE \"BucketTemplates\"")]
    [InlineData("INSERT INTO \"__EFMigrationsHistory\"")]
    public async Task RunAsync_SucceedsOnTheNextStart_WhenTheMigrationWasInterrupted(string failingStatement)
    {
        await SeedPreviousVersionAsync();
        var before = await DumpAsync(DatabasePath);
        var interrupted = new DatabaseMigrationService(
            new Factory(Options(new FailOnCommand(failingStatement))), NullLogger<DatabaseMigrationService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => interrupted.RunAsync());

        Assert.Equal((false, false), await HasColumnsAsync(DatabasePath));
        Assert.DoesNotContain(Migration, await AppliedMigrationsAsync(DatabasePath));
        AssertSameData(before, await DumpAsync(DatabasePath, before));

        await new DatabaseMigrationService(new Factory(Options()), NullLogger<DatabaseMigrationService>.Instance).RunAsync();

        Assert.Contains(Migration, await AppliedMigrationsAsync(DatabasePath));
        Assert.Equal((true, true), await HasColumnsAsync(DatabasePath));
        AssertSameData(before, await DumpAsync(DatabasePath, before));
    }
}
