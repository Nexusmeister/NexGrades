using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Auditing;

/// <summary>
/// The resolver is what ties every year-scoped entity to its school year by traversal, for both the synchronous
/// (<c>SavingChanges</c>) and the asynchronous (<c>SavingChangesAsync</c>) interceptor path.
/// </summary>
public class SchoolYearResolverTests
{
    private static readonly DateOnly Day = new(2025, 9, 15);

    [Theory]
    [InlineData(nameof(Grade))]
    [InlineData(nameof(Assessment))]
    [InlineData(nameof(GradeBucket))]
    [InlineData(nameof(SubjectInstance))]
    [InlineData(nameof(SubjectParticipation))]
    [InlineData(nameof(FinalGrade))]
    [InlineData(nameof(Enrollment))]
    [InlineData(nameof(Note))]
    [InlineData(nameof(ClassInstance))]
    public async Task SchoolYearResolver_ResolvesTheYear_ForEveryYearScopedEntity(string entityName)
    {
        using var db = new SqliteTestDatabase();
        await using (var other = db.CreateContext())
        {
            // A different year first, so the year under test does not have id 1 and a wrong traversal cannot match by luck.
            other.SchoolYears.Add(new SchoolYear
            {
                Label = "2024/25",
                StartDate = new DateTime(2024, 8, 1),
                EndDate = new DateTime(2025, 7, 31),
                Status = SchoolYearStatus.Closed,
            });
            await other.SaveChangesAsync();
        }

        var seed = await GradeSheetSeed.CreateAsync(db);
        var studentId = await seed.AddStudentAsync("Test", "Alpha");
        var entity = BuildEntity(entityName, seed, studentId);

        await using var syncContext = db.CreateContext();
        await using var asyncContext = db.CreateContext();

        Assert.NotEqual(1, seed.YearId);
        Assert.Equal(seed.YearId, SchoolYearResolver.Resolve(syncContext, entity));
        Assert.Equal(seed.YearId, await SchoolYearResolver.ResolveAsync(asyncContext, entity, CancellationToken.None));
    }

    // The year is reached through the subject instance, never through the parent.
    [Fact]
    public async Task SchoolYearResolver_ResolvesTheYear_ForANestedBucketAndItsGrade()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var studentId = await seed.Sheet.AddStudentAsync("Test", "Alpha");
        var bucket = new GradeBucket
        {
            SubjectInstanceId = seed.Sheet.SubjectInstanceId,
            ParentId = seed.Lessons,
            Name = "Other",
            Weight = 10m,
        };
        var grade = new Grade { GradeBucketId = seed.Tasks, StudentId = studentId, Value = 2.0m, RecordedOn = Day };

        await using var context = db.CreateContext();

        Assert.Equal(seed.Sheet.YearId, SchoolYearResolver.Resolve(context, bucket));
        Assert.Equal(seed.Sheet.YearId, SchoolYearResolver.Resolve(context, grade));
        Assert.Equal(seed.Sheet.YearId, await SchoolYearResolver.ResolveAsync(context, grade, CancellationToken.None));
    }

    [Fact]
    public async Task SchoolYearResolver_ResolvesNoYear_ForAnEntityWithoutAYear()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();
        var subject = new Subject { Name = "Subject A", ShortCode = "SA" };

        Assert.Null(SchoolYearResolver.Resolve(context, subject));
        Assert.Null(await SchoolYearResolver.ResolveAsync(context, subject, CancellationToken.None));
    }

    [Fact]
    public async Task SchoolYearResolver_ResolvesNoYear_ForAGradeWhoseBucketDoesNotExist()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();
        var grade = new Grade { GradeBucketId = 9999, StudentId = 1, Value = 2.0m, RecordedOn = Day };

        Assert.Null(SchoolYearResolver.Resolve(context, grade));
        Assert.Null(await SchoolYearResolver.ResolveAsync(context, grade, CancellationToken.None));
    }

    private static object BuildEntity(string entityName, GradeSheetSeed seed, int studentId) => entityName switch
    {
        nameof(Grade) => new Grade { GradeBucketId = seed.BucketId, StudentId = studentId, Value = 2.0m, RecordedOn = Day },
        nameof(Assessment) => new Assessment { GradeBucketId = seed.BucketId, Title = "Test one", Date = Day },
        nameof(GradeBucket) => new GradeBucket { SubjectInstanceId = seed.SubjectInstanceId, Name = "Other", Weight = 10m },
        nameof(SubjectInstance) => new SubjectInstance { ClassInstanceId = seed.ClassInstanceId, SubjectId = 1 },
        nameof(SubjectParticipation) => new SubjectParticipation { SubjectInstanceId = seed.SubjectInstanceId, StudentId = studentId, Mode = ParticipationMode.Exempt },
        nameof(FinalGrade) => new FinalGrade { SubjectInstanceId = seed.SubjectInstanceId, StudentId = studentId },
        nameof(Enrollment) => new Enrollment { ClassInstanceId = seed.ClassInstanceId, StudentId = studentId, JoinedOn = GradeSheetSeed.YearStart },
        nameof(Note) => new Note { StudentId = studentId, SchoolYearId = seed.YearId, Text = "Test note" },
        nameof(ClassInstance) => new ClassInstance { SchoolYearId = seed.YearId, ClassGroupId = 1, Name = "5B" },
        _ => throw new ArgumentOutOfRangeException(nameof(entityName)),
    };
}
