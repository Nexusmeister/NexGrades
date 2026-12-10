using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grades;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Grades;

public class GradeServiceTests
{
    private static readonly DateOnly Day = new(2025, 9, 15);

    private static GradeService CreateService(SqliteTestDatabase db) => new(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 10, 1, 10, 0, 0)));

    private static async Task<Grade> LoadGradeAsync(SqliteTestDatabase db, int gradeId)
    {
        await using var context = db.CreateContext();
        return await context.Grades.AsNoTracking().SingleAsync(g => g.Id == gradeId);
    }

    private static async Task<int> CountGradesAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        return await context.Grades.CountAsync();
    }

    private static async Task<(NexGrades.Data.AppDbContext Context, GradeBucket Bucket, Student Student, SubjectInstance SubjectInstance)> SeedAsync(
        SqliteTestDatabase db, DateTime enrolledFrom, DateTime? enrolledTo = null)
    {
        var context = db.CreateContext();

        var year = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = year };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var subject = new Subject { Name = "Mathematik", ShortCode = "MA" };
        var subjectInstance = new SubjectInstance { ClassInstance = classInstance, Subject = subject };
        var bucket = new GradeBucket { SubjectInstance = subjectInstance, Name = "Schriftlich", Weight = 100m };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        var enrollment = new Enrollment { Student = student, ClassInstance = classInstance, JoinedOn = enrolledFrom, LeftOn = enrolledTo };

        context.AddRange(year, group, classInstance, subject, subjectInstance, bucket, student, enrollment);
        await context.SaveChangesAsync();

        return (context, bucket, student, subjectInstance);
    }

    [Fact]
    public async Task RecordGradeAsync_Succeeds_ForAnEnrolledParticipatingStudent()
    {
        using var db = new SqliteTestDatabase();
        var (context, bucket, student, _) = await SeedAsync(db, enrolledFrom: new DateTime(2025, 8, 1));
        await using var _ = context;

        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));
        var grade = await service.RecordGradeAsync(bucket.Id, student.Id, 2.0m, new DateOnly(2025, 9, 15));

        Assert.NotEqual(0, grade.Id);
        Assert.Equal(2.0m, grade.Value);
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_ForIllegalGradeValue()
    {
        using var db = new SqliteTestDatabase();
        var (context, bucket, student, _) = await SeedAsync(db, enrolledFrom: new DateTime(2025, 8, 1));
        await using var _ = context;

        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RecordGradeAsync(bucket.Id, student.Id, 2.5m, new DateOnly(2025, 9, 15)));
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_WhenStudentNotYetEnrolledOnRecordedDate()
    {
        using var db = new SqliteTestDatabase();
        var (context, bucket, student, _) = await SeedAsync(db, enrolledFrom: new DateTime(2025, 10, 1));
        await using var _ = context;

        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));

        // RecordedOn is before the enrollment even started.
        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RecordGradeAsync(bucket.Id, student.Id, 2.0m, new DateOnly(2025, 9, 1)));
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_WhenStudentHasSinceLeftTheClass()
    {
        using var db = new SqliteTestDatabase();
        var (context, bucket, student, _) = await SeedAsync(
            db, enrolledFrom: new DateTime(2025, 8, 1), enrolledTo: new DateTime(2025, 12, 1));
        await using var _ = context;

        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));

        // RecordedOn is after LeftOn.
        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RecordGradeAsync(bucket.Id, student.Id, 2.0m, new DateOnly(2026, 1, 15)));
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_WhenStudentIsExemptFromTheSubject()
    {
        using var db = new SqliteTestDatabase();
        var (context, bucket, student, subjectInstance) = await SeedAsync(db, enrolledFrom: new DateTime(2025, 8, 1));
        await using var _ = context;

        context.SubjectParticipations.Add(new SubjectParticipation
        {
            SubjectInstance = subjectInstance,
            Student = student,
            Mode = ParticipationMode.Exempt,
        });
        await context.SaveChangesAsync();

        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RecordGradeAsync(bucket.Id, student.Id, 2.0m, new DateOnly(2025, 9, 15)));
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_AndStoresNothing_ForBucketOfUnassignedSubjectInstance()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        await seed.MarkUnassignedAsync(new DateTime(2025, 9, 1));
        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RecordGradeAsync(seed.BucketId, student, 2.0m, new DateOnly(2025, 9, 15)));

        await using var verify = db.CreateContext();
        Assert.Empty(verify.Grades);
    }

    [Fact]
    public async Task RecordGradeAsync_Succeeds_AfterTheSubjectInstanceWasAssignedAgain()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        await seed.MarkUnassignedAsync(new DateTime(2025, 9, 1));
        await using (var context = db.CreateContext())
        {
            (await context.SubjectInstances.FindAsync(seed.SubjectInstanceId))!.UnassignedOn = null;
            await context.SaveChangesAsync();
        }

        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));
        var grade = await service.RecordGradeAsync(seed.BucketId, student, 2.0m, new DateOnly(2025, 9, 15));

        Assert.NotEqual(0, grade.Id);
    }

    [Fact]
    public async Task RecordAssessmentGradeAsync_Throws_AndStoresNothing_ForAssessmentOfUnassignedSubjectInstance()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        var assessment = await seed.AddAssessmentAsync("Test one", new DateOnly(2025, 9, 15));
        await seed.MarkUnassignedAsync(new DateTime(2025, 9, 1));
        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));

        await Assert.ThrowsAsync<InvariantViolationException>(() => service.RecordAssessmentGradeAsync(assessment, student, 2.0m));

        await using var verify = db.CreateContext();
        Assert.Empty(verify.Grades);
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_ForAnArchivedBucket()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        await seed.SetBucketArchivedAsync(new DateTime(2025, 9, 1));
        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 10, 1)));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RecordGradeAsync(seed.BucketId, student, 2.0m, new DateOnly(2025, 9, 15)));

        await using var verify = db.CreateContext();
        Assert.Empty(verify.Grades);
    }

    [Fact]
    public async Task RecordGradeAsync_Succeeds_AfterTheArchivedBucketIsRestored()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        await seed.SetBucketArchivedAsync(new DateTime(2025, 9, 1));
        await seed.SetBucketArchivedAsync(null);
        var service = new GradeService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 10, 1)));

        var grade = await service.RecordGradeAsync(seed.BucketId, student, 2.0m, new DateOnly(2025, 9, 15));

        Assert.NotEqual(0, grade.Id);
    }

    [Fact]
    public async Task RecordGradeAsync_Succeeds_OnTheJoinDay_WhenJoinedOnHasATimeOfDay()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha", joinedOn: new DateTime(2025, 9, 15, 9, 15, 0));

        var grade = await CreateService(db).RecordGradeAsync(seed.BucketId, student, 2.0m, Day);

        Assert.Equal(Day, (await LoadGradeAsync(db, grade.Id)).RecordedOn);
    }

    [Fact]
    public async Task RecordGradeAsync_Throws_TheDayBeforeTheJoinDay_WhenJoinedOnHasATimeOfDay()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha", joinedOn: new DateTime(2025, 9, 15, 9, 15, 0));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).RecordGradeAsync(seed.BucketId, student, 2.0m, Day.AddDays(-1)));

        Assert.Equal(0, await CountGradesAsync(db));
    }

    [Theory]
    [InlineData("2025-08-01")]
    [InlineData("2026-07-31")]
    public async Task RecordGradeAsync_Succeeds_OnTheFirstAndLastDayOfTheYear(string date)
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        var day = DateOnly.Parse(date, CultureInfo.InvariantCulture);

        var grade = await CreateService(db).RecordGradeAsync(seed.BucketId, student, 2.0m, day);

        Assert.Equal(day, (await LoadGradeAsync(db, grade.Id)).RecordedOn);
    }

    [Theory]
    [InlineData("2025-07-31")]
    [InlineData("2026-08-01")]
    public async Task RecordGradeAsync_Throws_ForDateOutsideTheYear(string date)
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha", joinedOn: new DateTime(2025, 1, 1));
        var day = DateOnly.Parse(date, CultureInfo.InvariantCulture);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).RecordGradeAsync(seed.BucketId, student, 2.0m, day));

        Assert.Equal(0, await CountGradesAsync(db));
    }
}
