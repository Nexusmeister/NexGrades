using NexGrades.Data.Entities;
using NexGrades.Domain.Onboarding;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Onboarding;

public class OnboardingServiceTests
{
    private static async Task SeedYearAsync(SqliteTestDatabase db, SchoolYearStatus status = SchoolYearStatus.Active)
    {
        await using var context = db.CreateContext();
        context.SchoolYears.Add(NewYear(status));
        await context.SaveChangesAsync();
    }

    private static SchoolYear NewYear(SchoolYearStatus status) => new()
    {
        Label = "2025/26",
        StartDate = new DateTime(2025, 8, 1),
        EndDate = new DateTime(2026, 7, 31),
        Status = status,
        ClosedOn = status == SchoolYearStatus.Closed ? new DateTime(2026, 7, 31) : null,
    };

    private static async Task SeedClassAsync(SqliteTestDatabase db, SchoolYearStatus yearStatus, ClassInstanceStatus classStatus)
    {
        await using var context = db.CreateContext();
        var year = NewYear(yearStatus);
        var group = new ClassGroup { CohortLabel = "Cohort Test", FoundedInSchoolYear = year };
        context.AddRange(year, group, new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "Class A", Status = classStatus });
        await context.SaveChangesAsync();
    }

    private static async Task SeedSubjectAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        context.Subjects.Add(new Subject { Name = "Subject A", ShortCode = "SA" });
        await context.SaveChangesAsync();
    }

    private static async Task SeedStudentAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        context.Students.Add(new Student { FirstName = "First", LastName = "Last" });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsTrue_ForNotStartedWithOnlySchoolYears()
    {
        using var db = new SqliteTestDatabase();
        await SeedYearAsync(db);
        await SeedYearAsync(db, SchoolYearStatus.Planned);

        var offer = await new OnboardingService(db.CreateContextFactory()).ShouldOfferAutomaticallyAsync(OnboardingState.NotStarted);

        Assert.True(offer);
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsFalse_WhenAClassExists()
    {
        using var db = new SqliteTestDatabase();
        await SeedClassAsync(db, SchoolYearStatus.Active, ClassInstanceStatus.Active);

        var offer = await new OnboardingService(db.CreateContextFactory()).ShouldOfferAutomaticallyAsync(OnboardingState.NotStarted);

        Assert.False(offer);
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsFalse_WhenASubjectExists()
    {
        using var db = new SqliteTestDatabase();
        await SeedYearAsync(db);
        await SeedSubjectAsync(db);

        var offer = await new OnboardingService(db.CreateContextFactory()).ShouldOfferAutomaticallyAsync(OnboardingState.NotStarted);

        Assert.False(offer);
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsFalse_WhenAStudentExistsWithoutEnrollment()
    {
        using var db = new SqliteTestDatabase();
        await SeedYearAsync(db);
        await SeedStudentAsync(db);

        var offer = await new OnboardingService(db.CreateContextFactory()).ShouldOfferAutomaticallyAsync(OnboardingState.NotStarted);

        Assert.False(offer);
    }

    [Theory]
    [InlineData(OnboardingState.Completed)]
    [InlineData(OnboardingState.Dismissed)]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsFalse_ForFinishedStatesEvenWhenEmpty(OnboardingState state)
    {
        using var db = new SqliteTestDatabase();
        await SeedYearAsync(db);

        var offer = await new OnboardingService(db.CreateContextFactory()).ShouldOfferAutomaticallyAsync(state);

        Assert.False(offer);
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsFalse_ForAnUndefinedState()
    {
        using var db = new SqliteTestDatabase();
        await SeedYearAsync(db);

        var offer = await new OnboardingService(db.CreateContextFactory()).ShouldOfferAutomaticallyAsync((OnboardingState)99);

        Assert.False(offer);
    }

    [Fact]
    public async Task IsGradeBookEmptyAsync_ReturnsTrue_ForAnEmptyDatabaseWithAYear()
    {
        using var db = new SqliteTestDatabase();
        await SeedYearAsync(db);

        Assert.True(await new OnboardingService(db.CreateContextFactory()).IsGradeBookEmptyAsync());
    }

    [Fact]
    public async Task IsGradeBookEmptyAsync_ReturnsFalse_ForAnArchivedClassInAClosedYear()
    {
        using var db = new SqliteTestDatabase();
        await SeedClassAsync(db, SchoolYearStatus.Closed, ClassInstanceStatus.Archived);

        Assert.False(await new OnboardingService(db.CreateContextFactory()).IsGradeBookEmptyAsync());
    }

    [Fact]
    public async Task IsGradeBookEmptyAsync_ReturnsFalse_ForAClassGroupWithoutInstance()
    {
        using var db = new SqliteTestDatabase();
        await using (var context = db.CreateContext())
        {
            var year = NewYear(SchoolYearStatus.Active);
            context.AddRange(year, new ClassGroup { CohortLabel = "Cohort Test", FoundedInSchoolYear = year });
            await context.SaveChangesAsync();
        }

        Assert.False(await new OnboardingService(db.CreateContextFactory()).IsGradeBookEmptyAsync());
    }
}
