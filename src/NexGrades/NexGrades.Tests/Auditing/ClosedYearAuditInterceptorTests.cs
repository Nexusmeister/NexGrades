using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.SchoolYears;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Auditing;

public class ClosedYearAuditInterceptorTests
{
    private static async Task<(SqliteTestDatabase Db, int YearId, int ClassInstanceId)> SeedClosedYearAsync(
        FixedClock clock, DateTime? unlockedUntil = null, string? unlockReason = null)
    {
        var interceptor = new ClosedYearAuditInterceptor(clock);
        var db = new SqliteTestDatabase(interceptor);
        await using var seedContext = db.CreateContext();
        var year = new SchoolYear
        {
            Label = "2024/25",
            StartDate = new DateTime(2024, 8, 1),
            EndDate = new DateTime(2025, 7, 31),
            Status = SchoolYearStatus.Closed,
            ClosedOn = new DateTime(2025, 7, 31),
            UnlockedUntil = unlockedUntil,
            UnlockReason = unlockReason,
        };
        var group = new ClassGroup { CohortLabel = "Kohorte 2018", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "6A" };
        seedContext.AddRange(year, group, instance);
        await seedContext.SaveChangesAsync();

        return (db, year.Id, instance.Id);
    }

    [Fact]
    public async Task Write_ToLockedClosedYear_Throws_AndPersistsNothing()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 1));
        var (db, _, instanceId) = await SeedClosedYearAsync(clock, unlockedUntil: null);
        using var _ = db;

        await using var context = db.CreateContext();
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.Students.Add(student);
        context.Enrollments.Add(new Enrollment { Student = student, ClassInstanceId = instanceId, JoinedOn = clock.Now });

        await Assert.ThrowsAsync<ClosedYearException>(() => context.SaveChangesAsync());

        await using var verifyContext = db.CreateContext();
        Assert.Empty(await verifyContext.Enrollments.ToListAsync());
    }

    [Fact]
    public async Task Write_ToUnlockedClosedYear_Succeeds_AndProducesAnAuditEntry()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 1));
        var (db, _, instanceId) = await SeedClosedYearAsync(clock, unlockedUntil: new DateTime(2025, 9, 2), unlockReason: "Corrected a transcription error");
        using var _ = db;

        await using var context = db.CreateContext();
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.Students.Add(student);
        context.Enrollments.Add(new Enrollment { Student = student, ClassInstanceId = instanceId, JoinedOn = clock.Now });
        await context.SaveChangesAsync();

        await using var verifyContext = db.CreateContext();
        var enrollments = await verifyContext.Enrollments.ToListAsync();
        Assert.Single(enrollments);

        var auditEntries = await verifyContext.AuditEntries.Where(a => a.EntityType == nameof(Enrollment)).ToListAsync();
        Assert.NotEmpty(auditEntries);
        Assert.All(auditEntries, a => Assert.Equal("Corrected a transcription error", a.Reason));
    }

    private static UnlockService CreateUnlockService(SqliteTestDatabase db, FixedClock clock) =>
        new(db.CreateContextFactory(), clock, NullLogger<UnlockService>.Instance);

    [Fact]
    public async Task Write_AfterUnlockAsync_CarriesTheReason_WithFreshContextAndInterceptor()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 1));
        var (db, yearId, instanceId) = await SeedClosedYearAsync(clock);
        using var _ = db;
        await CreateUnlockService(db, clock).UnlockAsync(yearId, clock.Now.AddHours(1), "  Corrected a typo ");

        // A restart: only the database file survives, so the reason must come from the database.
        var restartedOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(db.ConnectionString)
            .AddInterceptors(new ClosedYearAuditInterceptor(clock))
            .Options;
        await using (var context = new AppDbContext(restartedOptions))
        {
            var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
            context.Students.Add(student);
            context.Enrollments.Add(new Enrollment { Student = student, ClassInstanceId = instanceId, JoinedOn = clock.Now });
            await context.SaveChangesAsync();
        }

        await using var verifyContext = db.CreateContext();
        var auditEntries = await verifyContext.AuditEntries.Where(a => a.EntityType == nameof(Enrollment)).ToListAsync();
        Assert.NotEmpty(auditEntries);
        Assert.All(auditEntries, a => Assert.Equal("Corrected a typo", a.Reason));
    }

    [Fact]
    public async Task Write_AfterRelockAsync_Throws_ClosedYearException_AndPersistsNothing()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 1));
        var (db, yearId, instanceId) = await SeedClosedYearAsync(clock);
        using var _ = db;
        var service = CreateUnlockService(db, clock);
        await service.UnlockAsync(yearId, clock.Now.AddHours(1), "Corrected a typo");
        await service.RelockAsync(yearId);

        await using var context = db.CreateContext();
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.Students.Add(student);
        context.Enrollments.Add(new Enrollment { Student = student, ClassInstanceId = instanceId, JoinedOn = clock.Now });

        await Assert.ThrowsAsync<ClosedYearException>(() => context.SaveChangesAsync());

        await using var verifyContext = db.CreateContext();
        Assert.Empty(await verifyContext.Enrollments.ToListAsync());
        Assert.Empty(await verifyContext.AuditEntries.ToListAsync());
    }

    [Fact]
    public async Task Write_ToUnlockedClosedYear_Throws_OnceUnlockWindowHasExpired()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 5));
        // Unlock window already in the past relative to the clock.
        var (db, _, instanceId) = await SeedClosedYearAsync(clock, unlockedUntil: new DateTime(2025, 9, 2), unlockReason: "Should not matter");
        using var _ = db;

        await using var context = db.CreateContext();
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.Students.Add(student);
        context.Enrollments.Add(new Enrollment { Student = student, ClassInstanceId = instanceId, JoinedOn = clock.Now });

        await Assert.ThrowsAsync<ClosedYearException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Delete_IsAlwaysRejected_EvenForAnEntityNotReachableFromAnySchoolYear()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 1));
        var interceptor = new ClosedYearAuditInterceptor(clock);
        using var db = new SqliteTestDatabase(interceptor);

        await using var seedContext = db.CreateContext();
        var subject = new Subject { Name = "Mathematik", ShortCode = "MA" };
        seedContext.Subjects.Add(subject);
        await seedContext.SaveChangesAsync();

        await using var context = db.CreateContext();
        var tracked = await context.Subjects.FirstAsync(s => s.Id == subject.Id);
        context.Subjects.Remove(tracked);

        await Assert.ThrowsAsync<InvariantViolationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Write_ToAnOpenSchoolYear_IsUnrestricted_AndProducesNoAuditEntry()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 1));
        var interceptor = new ClosedYearAuditInterceptor(clock);
        using var db = new SqliteTestDatabase(interceptor);

        await using var seedContext = db.CreateContext();
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        seedContext.AddRange(year, group, instance);
        await seedContext.SaveChangesAsync();

        await using var context = db.CreateContext();
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.Students.Add(student);
        context.Enrollments.Add(new Enrollment { Student = student, ClassInstance = await context.ClassInstances.FirstAsync(), JoinedOn = clock.Now });
        await context.SaveChangesAsync();

        await using var verifyContext = db.CreateContext();
        Assert.Empty(await verifyContext.AuditEntries.ToListAsync());
    }

    // A parent has to be stored before its children: with both in one save, the audit would record a temporary id.
    [Fact]
    public async Task Write_OfParentId_ToUnlockedClosedYear_IsAuditedWithTheStoredId()
    {
        var clock = new FixedClock(new DateTime(2025, 9, 1));
        var (db, _, instanceId) = await SeedClosedYearAsync(clock, unlockedUntil: new DateTime(2025, 9, 2), unlockReason: "Corrected");
        using var _ = db;
        var subjectInstance = new SubjectInstance { ClassInstanceId = instanceId, Subject = new Subject { Name = "Subject A", ShortCode = "SA" } };
        var parent = new GradeBucket { SubjectInstance = subjectInstance, Name = "Oral", Weight = 100m };
        var other = new GradeBucket { SubjectInstance = subjectInstance, Name = "Written", Weight = 100m };
        await using (var context = db.CreateContext())
        {
            context.AddRange(parent, other);
            await context.SaveChangesAsync();
        }

        var child = new GradeBucket { SubjectInstanceId = parent.SubjectInstanceId, ParentId = parent.Id, Name = "Poem", Weight = 100m };
        await using (var context = db.CreateContext())
        {
            context.Add(child);
            await context.SaveChangesAsync();
            child.ParentId = other.Id;
            await context.SaveChangesAsync();
        }

        await using var verify = db.CreateContext();
        var entries = await verify.AuditEntries.Where(a => a.EntityType == nameof(GradeBucket) && a.EntityId == child.Id)
            .OrderBy(a => a.Id)
            .ToListAsync();
        var created = Assert.Single(entries, a => a.Field == "<created>");
        Assert.Contains($"ParentId={parent.Id};", created.NewValue, StringComparison.Ordinal);
        var moved = Assert.Single(entries, a => a.Field == "ParentId");
        Assert.Equal(($"{parent.Id}", $"{other.Id}"), (moved.OldValue, moved.NewValue));
    }

    private static readonly DateOnly GradeDay = new(2025, 9, 15);

    private static readonly FixedClock RecentClock = new(new DateTime(2026, 8, 15, 10, 0, 0));

    /// <summary>
    /// A database with the interceptor and one student with a grade, in a year that is Active, or Closed and then
    /// either locked or unlocked.
    /// </summary>
    private static async Task<(SqliteTestDatabase Db, GradeSheetSeed Seed, int StudentId, int GradeId)> SeedGradeAsync(
        SchoolYearStatus status, bool unlocked = false)
    {
        var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(RecentClock));
        try
        {
            var seed = await GradeSheetSeed.CreateAsync(db);
            var studentId = await seed.AddStudentAsync("Test", "Alpha");
            var gradeId = await seed.AddGradeAsync(studentId, 2.0m, GradeDay);
            if (status != SchoolYearStatus.Active)
            {
                await seed.SetYearStatusAsync(
                    status,
                    unlocked ? new DateTime(2026, 8, 16) : null,
                    unlocked ? "Corrected a transcription error" : null);
            }

            return (db, seed, studentId, gradeId);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_IsRejected_ForAGradeInAnOpenOrUnlockedClosedYear(bool unlockedClosed)
    {
        var (db, _, _, gradeId) = unlockedClosed
            ? await SeedGradeAsync(SchoolYearStatus.Closed, unlocked: true)
            : await SeedGradeAsync(SchoolYearStatus.Active);
        using var _ = db;

        await using var context = db.CreateContext();
        context.Grades.Remove(await context.Grades.SingleAsync(g => g.Id == gradeId));

        // In a closed year the more specific ClosedYearException is thrown, even while the year is unlocked.
        if (unlockedClosed)
        {
            await Assert.ThrowsAsync<ClosedYearException>(() => context.SaveChangesAsync());
        }
        else
        {
            await Assert.ThrowsAsync<InvariantViolationException>(() => context.SaveChangesAsync());
        }

        await using var verify = db.CreateContext();
        Assert.True(await verify.Grades.AnyAsync(g => g.Id == gradeId));
    }

    [Fact]
    public async Task Write_Throws_ClosedYearException_ForASubjectParticipationInALockedYear()
    {
        var (db, seed, studentId, _) = await SeedGradeAsync(SchoolYearStatus.Closed);
        using var _ = db;

        await using var context = db.CreateContext();
        context.SubjectParticipations.Add(new SubjectParticipation
        {
            SubjectInstanceId = seed.SubjectInstanceId,
            StudentId = studentId,
            Mode = ParticipationMode.Exempt,
        });

        await Assert.ThrowsAsync<ClosedYearException>(() => context.SaveChangesAsync());

        await using var verify = db.CreateContext();
        Assert.Empty(await verify.SubjectParticipations.ToListAsync());
        Assert.Empty(await verify.AuditEntries.ToListAsync());
    }

    [Fact]
    public async Task Write_ProducesAnAuditEntryWithTheReason_ForASubjectParticipationInAnUnlockedYear()
    {
        var (db, seed, studentId, _) = await SeedGradeAsync(SchoolYearStatus.Closed, unlocked: true);
        using var _ = db;

        await using (var context = db.CreateContext())
        {
            context.SubjectParticipations.Add(new SubjectParticipation
            {
                SubjectInstanceId = seed.SubjectInstanceId,
                StudentId = studentId,
                Mode = ParticipationMode.Exempt,
            });
            await context.SaveChangesAsync();
        }

        await using var verify = db.CreateContext();
        Assert.Single(await verify.SubjectParticipations.ToListAsync());
        var audits = await verify.AuditEntries.Where(a => a.EntityType == nameof(SubjectParticipation)).ToListAsync();
        Assert.NotEmpty(audits);
        Assert.All(audits, a => Assert.Equal("Corrected a transcription error", a.Reason));
    }
}
