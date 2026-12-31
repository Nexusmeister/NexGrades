using Microsoft.EntityFrameworkCore;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grades;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Grades;

/// <summary>New grades and assessments go into categories without subcategories; existing records stay editable.</summary>
public class LeafBucketRuleTests
{
    private static readonly DateOnly Day = new(2025, 9, 15);

    private static readonly FixedClock Clock = new(new DateTime(2025, 10, 1));

    private static GradeService Grades(SqliteTestDatabase db) => new(db.CreateContextFactory(), Clock);

    private static AssessmentService Assessments(SqliteTestDatabase db) => new(db.CreateContextFactory(), Clock);

    private static async Task<(int Grades, int Assessments)> CountAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        return (await context.Grades.CountAsync(), await context.Assessments.CountAsync());
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_ForABucketWithSubcategories()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");

        var error = await Assert.ThrowsAsync<InvariantViolationException>(
            () => Grades(db).RecordGradeAsync(seed.Lessons, student, 2m, Day));

        Assert.Contains($"Grade bucket {seed.Lessons} has subcategories", error.Message, StringComparison.Ordinal);
        Assert.Equal((0, 0), await CountAsync(db));
    }

    [Fact]
    public async Task RecordGradeAsync_Records_InABucketWithoutSubcategories()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");

        await Grades(db).RecordGradeAsync(seed.Tasks, student, 2m, Day);

        Assert.Equal((1, 0), await CountAsync(db));
    }

    [Fact]
    public async Task RecordGradeAsync_Records_InAParentWhoseSubcategoriesAreArchived()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");
        await seed.Sheet.SetBucketArchivedAsync(new DateTime(2025, 9, 1), seed.Tasks);
        await seed.Sheet.SetBucketArchivedAsync(new DateTime(2025, 9, 1), seed.Talk);

        await Grades(db).RecordGradeAsync(seed.Lessons, student, 2m, Day);

        Assert.Equal((1, 0), await CountAsync(db));
    }

    [Fact]
    public async Task CreateAssessmentAsync_Throws_ForABucketWithSubcategories()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => Assessments(db).CreateAssessmentAsync(seed.Oral, "Test one", Day));

        Assert.Equal((0, 0), await CountAsync(db));
    }

    [Fact]
    public async Task CreateAssessmentAsync_AndRecordAssessmentGradeAsync_Succeed_ForABucketWithoutSubcategories()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");

        var assessment = await Assessments(db).CreateAssessmentAsync(seed.Talk, "Test one", Day);
        await Grades(db).RecordAssessmentGradeAsync(assessment.Id, student, 2m);

        Assert.Equal((1, 1), await CountAsync(db));
    }

    [Fact]
    public async Task RecordAssessmentGradeAsync_Throws_ForAnAssessmentInABucketWithSubcategories()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");
        var assessment = await seed.Sheet.AddAssessmentAsync("Old version", Day, seed.Oral);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => Grades(db).RecordAssessmentGradeAsync(assessment, student, 2m));

        Assert.Equal((0, 1), await CountAsync(db));
    }

    [Fact]
    public async Task ExistingRecordsOfAGroup_CanStillBeChangedVoidedAndRestored()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");
        var assessment = await seed.Sheet.AddAssessmentAsync("Old version", Day, seed.Oral);
        var grade = await seed.Sheet.AddGradeAsync(student, 6m, Day, assessment);
        var grades = Grades(db);

        await grades.UpdateGradeAsync(grade, 5m, Day);
        await grades.VoidGradeAsync(grade);
        await grades.RestoreGradeAsync(grade);
        await Assessments(db).EditAssessmentAsync(assessment, "Renamed", Day);
        await Assessments(db).VoidAssessmentAsync(assessment);
        await Assessments(db).RestoreAssessmentAsync(assessment);

        await using var verify = db.CreateContext();
        var stored = await verify.Grades.SingleAsync();
        Assert.Equal((5m, (DateTime?)null), (stored.Value, stored.VoidedOn));
    }
}
