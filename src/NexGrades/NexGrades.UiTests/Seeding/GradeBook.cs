using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Grading;
using NexGrades.Domain.SchoolYears;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;

namespace NexGrades.UiTests.Seeding;

/// <summary>
/// Fills a new database through the Domain services before the app starts, so that a test begins where its scenario
/// begins and the data obeys the same rules as data typed into the app. Synthetic data only.
/// </summary>
internal sealed class GradeBook
{
    private readonly SeedContextFactory _factory;
    private readonly SeedClock _clock = new();

    private GradeBook(string databasePath) => _factory = new SeedContextFactory(databasePath);

    /// <summary>The first day of the Active school year the book was created with.</summary>
    public DateOnly FirstDay { get; private set; }

    /// <summary>The label of the Active school year the book was created with.</summary>
    public string YearLabel { get; private set; } = string.Empty;

    /// <summary>The id of the Active school year the book was created with.</summary>
    public int YearId { get; private set; }

    /// <summary>Creates the database at this path with its Active school year.</summary>
    /// <param name="databasePath">Where to create it.</param>
    /// <param name="lastDay">
    /// The last day of that year, for a year that is ending or over. Without it, it is the year the app creates, which
    /// contains today.
    /// </param>
    public static async Task<GradeBook> CreateAsync(string databasePath, DateOnly? lastDay = null)
    {
        var book = new GradeBook(databasePath);
        await using (var context = book._factory.CreateDbContext())
        {
            await context.Database.MigrateAsync();
            if (lastDay is { } end)
            {
                // Written directly, because the app only creates the year that contains today.
                // Never 29 February, whose next year would begin a day too early.
                var dayAfter = end.AddDays(1);
                var firstDay = (dayAfter is { Month: 2, Day: 29 } ? dayAfter.AddDays(1) : dayAfter).AddYears(-1);
                _ = context.SchoolYears.Add(new SchoolYear
                {
                    Label = LabelFor(firstDay.Year),
                    StartDate = firstDay.ToDateTime(TimeOnly.MinValue),
                    EndDate = end.ToDateTime(TimeOnly.MinValue),
                    Status = SchoolYearStatus.Active,
                });
                _ = await context.SaveChangesAsync();
            }
        }

        var years = new SchoolYearService(book._factory, book._clock, NullLogger<SchoolYearService>.Instance);
        await years.EnsureActiveYearAsync();
        var year = await years.GetActiveYearAsync() ?? throw new InvalidOperationException("There is no Active school year.");
        book.FirstDay = DateOnly.FromDateTime(year.StartDate);
        book.YearLabel = year.Label;
        book.YearId = year.Id;
        book._clock.Now = year.StartDate;
        return book;
    }

    /// <summary>The label of a school year that starts in this calendar year, such as 2025/26.</summary>
    public static string LabelFor(int startYear) => string.Create(CultureInfo.InvariantCulture, $"{startYear}/{(startYear + 1) % 100:00}");

    public async Task<int> AddClassAsync(string name) => (await new ClassService(_factory).CreateClassAsync(name)).Id;

    public async Task<int> AddStudentAsync(int classId, string firstName, string lastName, DateOnly joinedOn)
    {
        var student = await new StudentService(_factory, _clock).CreateStudentAsync(firstName, lastName, classId);
        await new EnrollmentService(_factory).UpdateJoinedOnAsync(classId, student.Id, joinedOn.ToDateTime(TimeOnly.MinValue));
        return student.Id;
    }

    /// <summary>Lets a student leave the class. Written directly, because no service and no page can do it.</summary>
    public async Task LeaveAsync(int classId, int studentId, DateOnly leftOn)
    {
        await using var context = _factory.CreateDbContext();
        var enrollment = await context.Enrollments.SingleAsync(e => e.ClassInstanceId == classId && e.StudentId == studentId);
        enrollment.LeftOn = leftOn.ToDateTime(TimeOnly.MinValue);
        _ = await context.SaveChangesAsync();
    }

    /// <summary>Adds a subject with these grade categories and assigns it to the class. Returns the subject of that class.</summary>
    public async Task<int> AddSubjectAsync(int classId, string name, string shortCode, params (string Name, decimal Weight)[] categories)
    {
        var subject = await new SubjectService(_factory, _clock).CreateSubjectAsync(
            name, shortCode, [.. categories.Select(c => new BucketTemplateDraft(null, c.Name, c.Weight, IsArchived: false))]);
        var assigned = await new SubjectAssignmentService(_factory, _clock).AssignSubjectsAsync(classId, [subject.Id], "Grades");
        return assigned[0].Id;
    }

    public async Task<int> AddAssessmentAsync(int classSubjectId, string category, string title, DateOnly date)
    {
        await using var context = _factory.CreateDbContext();
        var categoryId = await context.GradeBuckets
            .Where(b => b.SubjectInstanceId == classSubjectId && b.Name == category)
            .Select(b => b.Id)
            .SingleAsync();
        return (await new AssessmentService(_factory, _clock).CreateAssessmentAsync(categoryId, title, date)).Id;
    }

    /// <summary>Records a grade such as "2-" for an assessment.</summary>
    public Task AddGradeAsync(int assessmentId, int studentId, string token) =>
        new GradeService(_factory, _clock).RecordAssessmentGradeAsync(assessmentId, studentId, GradingScale.ValueForToken(token));

    /// <summary>Hides a subject in the class again, as "Unassign" does.</summary>
    public Task UnassignAsync(int classSubjectId) => new SubjectAssignmentService(_factory, _clock).UnassignSubjectAsync(classSubjectId);

    /// <summary>
    /// Sets the weight of a category of the class only. Written directly, because the form refuses weights that do not
    /// total 100.
    /// </summary>
    public async Task SetWeightAsync(int classSubjectId, string category, decimal weight)
    {
        await using var context = _factory.CreateDbContext();
        (await context.GradeBuckets.SingleAsync(b => b.SubjectInstanceId == classSubjectId && b.Name == category)).Weight = weight;
        _ = await context.SaveChangesAsync();
    }

    /// <summary>
    /// Ends the school year today: creates the next one as proposed, rolls its only class forward under this name, closes
    /// the year and activates the next one.
    /// </summary>
    public async Task CloseYearAsync(int classId, string nextClassName)
    {
        _clock.Now = DateTime.Now;
        var years = new SchoolYearService(_factory, _clock, NullLogger<SchoolYearService>.Instance);
        var next = await years.CreateNextYearAsync(YearId, await years.ProposeNextYearAsync(YearId));
        _ = await new RolloverService(_factory, _clock).RollClassInstanceForwardAsync(classId, next.Id, nextClassName, "Grades");
        await new YearCloseService(_factory, _clock, NullLogger<YearCloseService>.Instance).CloseAndActivateNextYearAsync(YearId, next.Id);
    }

    /// <summary>Sets a final grade such as "3" over the proposal.</summary>
    public Task OverrideFinalGradeAsync(int classSubjectId, int studentId, string token) =>
        new GradeService(_factory, _clock).SetFinalGradeOverrideAsync(classSubjectId, studentId, GradingScale.ValueForToken(token));

    /// <summary>Exempts a student from a subject. Written directly, because no service and no page can do it.</summary>
    public async Task ExemptAsync(int classSubjectId, int studentId)
    {
        await using var context = _factory.CreateDbContext();
        _ = context.SubjectParticipations.Add(new SubjectParticipation
        {
            SubjectInstanceId = classSubjectId,
            StudentId = studentId,
            Mode = ParticipationMode.Exempt,
        });
        _ = await context.SaveChangesAsync();
    }
}
