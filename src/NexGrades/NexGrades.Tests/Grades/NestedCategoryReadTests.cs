using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Export;
using NexGrades.Domain.Grades;
using NexGrades.Domain.SchoolYears;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Grades;

/// <summary>The grade sheet, student grades, export and close readiness of a stored category tree.</summary>
public class NestedCategoryReadTests
{
    private static readonly DateOnly Day = new(2025, 9, 15);

    private static readonly DateTime Now = new(2025, 10, 1, 10, 0, 0);

    private static GradeSheetService Sheets(SqliteTestDatabase db) => new(db.CreateContextFactory(), new FixedClock(Now));

    private static SubjectOverviewExportService Exports(SqliteTestDatabase db) => new(db.CreateContextFactory());

    private static YearCloseService Close(SqliteTestDatabase db) =>
        new(db.CreateContextFactory(), new FixedClock(Now), NullLogger<YearCloseService>.Instance);

    /// <summary>Poem 3, Tasks 1, Talk 3, Written 4: Lessons 2, Oral 2.4, subject 3.52.</summary>
    private static async Task<int> AddGradedStudentAsync(NestedGradeSeed seed, string lastName = "Alpha")
    {
        var student = await seed.Sheet.AddStudentAsync("Test", lastName);
        await seed.Sheet.AddGradeAsync(student, 3m, Day, bucketId: seed.Poem);
        await seed.Sheet.AddGradeAsync(student, 1m, Day, bucketId: seed.Tasks);
        await seed.Sheet.AddGradeAsync(student, 3m, Day, bucketId: seed.Talk);
        await seed.Sheet.AddGradeAsync(student, 4m, Day, bucketId: seed.Written);
        return student;
    }

    private static string Show(SubjectOverviewCell cell) =>
        cell.Text ?? cell.Number?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-";

    [Fact]
    public async Task GetGradeSheetAsync_ListsTheTreeWithPathsAndAveragesPerNode_ForStoredParents()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await AddGradedStudentAsync(seed);

        var sheet = await Sheets(db).GetGradeSheetAsync(seed.Sheet.SubjectInstanceId);

        Assert.Equal(
            ["Oral", "Oral > Poem", "Oral > Lessons", "Oral > Lessons > Tasks", "Oral > Lessons > Talk", "Written"],
            [.. sheet.Buckets.Select(b => b.Path)]);
        Assert.Equal([null, seed.Oral, seed.Oral, seed.Lessons, seed.Lessons, null], [.. sheet.Buckets.Select(b => b.ParentId)]);
        Assert.Equal([1, 2, 2, 3, 3, 1], [.. sheet.Buckets.Select(b => b.Depth)]);
        Assert.Equal([false, true, false, true, true, true], [.. sheet.Buckets.Select(b => b.IsLeaf)]);
        var row = sheet.Students.Single(s => s.StudentId == student);
        Assert.Equal(2.4m, row.BucketAverages[seed.Oral]);
        Assert.Equal(2m, row.BucketAverages[seed.Lessons]);
        Assert.Equal(3.52m, row.SubjectAverage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetStudentGradesAsync_ListsTheTree_WithAveragesUnlessExempt(bool exempt)
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await AddGradedStudentAsync(seed);
        if (exempt)
        {
            await seed.Sheet.AddExemptionAsync(student);
        }

        var overview = await Sheets(db).GetStudentGradesAsync(student, seed.Sheet.YearId);

        var subject = Assert.Single(overview.Subjects);
        Assert.Equal(exempt, subject.IsExempt);
        Assert.Equal(
            ["Oral", "Oral > Poem", "Oral > Lessons", "Oral > Lessons > Tasks", "Oral > Lessons > Talk", "Written"],
            [.. subject.Buckets.Select(b => b.Path)]);
        Assert.Equal(exempt ? null : 3.52m, subject.SubjectAverage);
        Assert.Equal(exempt ? null : 2.4m, subject.Buckets[0].Average);
        Assert.Single(subject.Buckets[1].Grades);
    }

    [Fact]
    public async Task BuildAsync_PutsGroupAveragesAfterTheirSubcategories_ForStoredParents()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await AddGradedStudentAsync(seed);

        var table = await Exports(db).BuildAsync(seed.Sheet.SubjectInstanceId);

        Assert.Equal(
            [
                null, "Oral > Poem", "Oral > Poem", "Oral > Lessons > Tasks", "Oral > Lessons > Tasks",
                "Oral > Lessons > Talk", "Oral > Lessons > Talk", "Oral > Lessons", "Oral", "Written", "Written",
                null, null, null,
            ],
            table.Columns.Select(c => c.BucketName));
        Assert.Equal(
            ["Alpha, Test", "3", "3", "1", "1", "3", "3", "2", "2.4", "4", "4", "3.52", "4", "-"],
            Assert.Single(table.Rows).Cells.Select(Show));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task BuildAsync_AddsAGradeColumnForAGroup_OnlyForGradesOfListedStudents(bool exempt, bool expectsColumn)
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await AddGradedStudentAsync(seed);
        var other = await seed.Sheet.AddStudentAsync("Test", "Beta");
        await seed.Sheet.AddGradeAsync(other, 6m, Day, bucketId: seed.Oral);
        if (exempt)
        {
            await seed.Sheet.AddExemptionAsync(other);
        }

        var table = await Exports(db).BuildAsync(seed.Sheet.SubjectInstanceId);

        Assert.Equal(
            expectsColumn,
            table.Columns.Any(c => c.Kind == SubjectOverviewColumnKind.BucketGrades && c.BucketName == "Oral"));
    }

    [Fact]
    public async Task GetCloseReadinessAsync_ChecksEverySiblingGroupAndCountsOnlyLeafGrades()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db, talkWeight: 40m);
        var graded = await AddGradedStudentAsync(seed);
        var onlyInGroup = await seed.Sheet.AddStudentAsync("Test", "Beta");
        await seed.Sheet.AddGradeAsync(onlyInGroup, 2m, Day, bucketId: seed.Oral);

        var readiness = await Close(db).GetCloseReadinessAsync(seed.Sheet.YearId);

        var weights = Assert.Single(readiness.Warnings, w => w.Kind == CloseReadinessIssueKind.BucketWeightsNotHundred);
        Assert.Equal(("Oral > Lessons", 90m), (weights.BucketPath, weights.WeightTotal));
        var missing = Assert.Single(readiness.Warnings, w => w.Kind == CloseReadinessIssueKind.StudentWithoutGrade);
        Assert.Equal(onlyInGroup, missing.StudentId);
        Assert.NotEqual(graded, missing.StudentId);
    }

    [Fact]
    public async Task Reads_Throw_ForAParentCycle_AndLeaveOtherClassesUsable()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await AddGradedStudentAsync(seed);
        int otherSubjectInstanceId;
        int nextYearId;
        await using (var context = db.CreateContext())
        {
            var group = new ClassGroup { CohortLabel = "Other cohort", FoundedInSchoolYearId = seed.Sheet.YearId };
            var other = new ClassInstance { ClassGroup = group, SchoolYearId = seed.Sheet.YearId, Name = "5B" };
            var subjectInstance = new SubjectInstance
            {
                ClassInstance = other,
                SubjectId = (await context.Subjects.SingleAsync()).Id,
            };
            subjectInstance.GradeBuckets.Add(new GradeBucket { Name = "Written", Weight = 100m, SortOrder = 1 });
            var next = new SchoolYear
            {
                Label = "2026/27",
                StartDate = new DateTime(2026, 8, 1),
                EndDate = new DateTime(2027, 7, 31),
                Status = SchoolYearStatus.Planned,
            };
            context.AddRange(group, other, subjectInstance, next);
            await context.SaveChangesAsync();
            otherSubjectInstanceId = subjectInstance.Id;
            nextYearId = next.Id;

            // No service can create a cycle, so it is written directly, as a damaged database would hold it.
            await context.Database.ExecuteSqlAsync($"UPDATE GradeBuckets SET ParentId = {seed.Talk} WHERE Id = {seed.Lessons}");
        }

        var sheets = Sheets(db);
        await Assert.ThrowsAsync<InvariantViolationException>(() => sheets.GetGradeSheetAsync(seed.Sheet.SubjectInstanceId));
        await Assert.ThrowsAsync<InvariantViolationException>(() => sheets.GetStudentGradesAsync(student, seed.Sheet.YearId));
        await Assert.ThrowsAsync<InvariantViolationException>(() => Exports(db).BuildAsync(seed.Sheet.SubjectInstanceId));
        await Assert.ThrowsAsync<InvariantViolationException>(() => Close(db).GetCloseReadinessAsync(seed.Sheet.YearId));
        await Assert.ThrowsAsync<InvariantViolationException>(
            () => Close(db).CloseAndActivateNextYearAsync(seed.Sheet.YearId, nextYearId));

        await using var verify = db.CreateContext();
        Assert.Equal(SchoolYearStatus.Active, (await verify.SchoolYears.FindAsync(seed.Sheet.YearId))!.Status);
        Assert.Equal(SchoolYearStatus.Planned, (await verify.SchoolYears.FindAsync(nextYearId))!.Status);
        Assert.Single((await sheets.GetGradeSheetAsync(otherSubjectInstanceId)).Buckets);
    }
}
