using NexGrades.Domain.Export;
using NexGrades.Domain.Grades;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Grades;

/// <summary>The example of #357 (an average of exactly 2.495) through every read that computes an average.</summary>
public class ExactAverageServiceTests
{
    private static readonly DateOnly Day = new(2025, 9, 15);

    private static async Task<(GradeSheetSeed Seed, int StudentId)> SeedExampleAsync(SqliteTestDatabase db)
    {
        var seed = await GradeSheetSeed.CreateAsync(db, bucketWeight: 5m);
        var second = await seed.AddBucketAsync("Oral", 95m, 2);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        foreach (var value in new[] { 0.7m, 1.3m, 3.3m })
        {
            await seed.AddGradeAsync(student, value, Day);
        }

        foreach (var value in new[] { 1.0m, 1.3m, 5.3m })
        {
            await seed.AddGradeAsync(student, value, Day, bucketId: second);
        }

        return (seed, student);
    }

    [Fact]
    public async Task GetGradeSheetAsync_GivesTheExactAverageAndProposal_ForAMidpoint()
    {
        using var db = new SqliteTestDatabase();
        var (seed, _) = await SeedExampleAsync(db);
        var service = new GradeSheetService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 10, 1)));

        var sheet = await service.GetGradeSheetAsync(seed.SubjectInstanceId);

        var row = Assert.Single(sheet.Students);
        Assert.Equal(2.495m, row.SubjectAverage);
        Assert.Equal(3m, row.ProposedFinalGrade);
        Assert.Equal(3m, row.FinalGrade);
    }

    [Fact]
    public async Task GetStudentGradesAsync_GivesTheExactAverageAndProposal_ForAMidpoint()
    {
        using var db = new SqliteTestDatabase();
        var (seed, student) = await SeedExampleAsync(db);
        var service = new GradeSheetService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 10, 1)));

        var overview = await service.GetStudentGradesAsync(student, seed.YearId);

        var subject = Assert.Single(overview.Subjects);
        Assert.Equal(2.495m, subject.SubjectAverage);
        Assert.Equal(3m, subject.ProposedFinalGrade);
    }

    [Fact]
    public async Task BuildAsync_ExportsTheExactAverageAndProposal_ForAMidpoint()
    {
        using var db = new SqliteTestDatabase();
        var (seed, _) = await SeedExampleAsync(db);

        var table = await new SubjectOverviewExportService(db.CreateContextFactory()).BuildAsync(seed.SubjectInstanceId);

        // Student, two cells per category, subject average, final grade.
        var row = Assert.Single(table.Rows);
        Assert.Equal(2.495m, row.Cells[5].Number);
        Assert.Equal(3m, row.Cells[6].Number);
    }
}
