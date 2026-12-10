using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Students;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Students;

public class EnrollmentServiceUpdateJoinedOnTests
{
    private static readonly DateTime Now = new(2025, 10, 1, 9, 0, 0);
    private static readonly DateTime YearStart = new(2025, 8, 1);
    private static readonly DateTime YearEnd = new(2026, 7, 31);
    private static readonly DateTime OriginalJoinedOn = new(2025, 9, 1);

    private sealed record Seed(int ClassId, int StudentId, int OtherStudentId);

    private sealed class Env : IDisposable
    {
        public SqliteTestDatabase Db { get; } = new(new ClosedYearAuditInterceptor(new FixedClock(Now)));
        public EnrollmentService Service { get; }

        public Env() => Service = new EnrollmentService(Db.CreateContextFactory());

        public AppDbContext SeedContext() =>
            new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Db.ConnectionString).Options);

        public void Dispose() => Db.Dispose();
    }

    private static async Task<Seed> SeedAsync(
        Env env,
        SchoolYearStatus status = SchoolYearStatus.Active,
        DateTime? leftOn = null,
        DateTime? unlockedUntil = null,
        string? reason = null)
    {
        await using var context = env.SeedContext();
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = YearStart,
            EndDate = YearEnd,
            Status = status,
            ClosedOn = status == SchoolYearStatus.Closed ? YearEnd : null,
            UnlockedUntil = unlockedUntil,
            UnlockReason = reason,
        };
        var group = new ClassGroup { CohortLabel = "Kohorte", FoundedInSchoolYear = year };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        var other = new Student { FirstName = "Ben", LastName = "Meier" };
        context.AddRange(
            year, group, classInstance, student, other,
            new Enrollment { Student = student, ClassInstance = classInstance, JoinedOn = OriginalJoinedOn, LeftOn = leftOn },
            new Enrollment { Student = other, ClassInstance = classInstance, JoinedOn = OriginalJoinedOn });
        await context.SaveChangesAsync();
        return new Seed(classInstance.Id, student.Id, other.Id);
    }

    private static async Task<Enrollment> LoadAsync(Env env, int classId, int studentId)
    {
        await using var context = env.Db.CreateContext();
        return await context.Enrollments.AsNoTracking()
            .SingleAsync(e => e.ClassInstanceId == classId && e.StudentId == studentId);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_UpdatesDate_ForDateInsideYear()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);

        await env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2025, 9, 15));

        Assert.Equal(new DateTime(2025, 9, 15), (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_StoresDateOnly_ForDateWithTimeOfDay()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);

        await env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2025, 9, 15, 14, 30, 0));

        Assert.Equal(new DateTime(2025, 9, 15), (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_UpdatesDate_ForLeftStudentBeforeLeaveDate()
    {
        using var env = new Env();
        var seed = await SeedAsync(env, leftOn: new DateTime(2026, 1, 15));

        await env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2026, 1, 14));

        var enrollment = await LoadAsync(env, seed.ClassId, seed.StudentId);
        Assert.Equal(new DateTime(2026, 1, 14), enrollment.JoinedOn);
        Assert.Equal(new DateTime(2026, 1, 15), enrollment.LeftOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_UpdatesDate_OnYearStartBoundary()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);

        await env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, YearStart);

        Assert.Equal(YearStart, (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_UpdatesDate_OnYearEndBoundary()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);

        await env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, YearEnd);

        Assert.Equal(YearEnd, (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_LeavesOtherEnrollmentsUnchanged()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);

        await env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2025, 9, 15));

        Assert.Equal(OriginalJoinedOn, (await LoadAsync(env, seed.ClassId, seed.OtherStudentId)).JoinedOn);
        await using var context = env.Db.CreateContext();
        Assert.Equal(2, await context.Enrollments.CountAsync());
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_Throws_ForDateBeforeYearStart()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, YearStart.AddDays(-1)));

        Assert.Equal(OriginalJoinedOn, (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_Throws_ForDateAfterYearEnd()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, YearEnd.AddDays(1)));

        Assert.Equal(OriginalJoinedOn, (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_Throws_ForDateEqualToLeaveDate()
    {
        using var env = new Env();
        var seed = await SeedAsync(env, leftOn: new DateTime(2026, 1, 15));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2026, 1, 15)));

        Assert.Equal(OriginalJoinedOn, (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_Throws_ForDateAfterLeaveDate()
    {
        using var env = new Env();
        var seed = await SeedAsync(env, leftOn: new DateTime(2026, 1, 15));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2026, 2, 1)));

        Assert.Equal(OriginalJoinedOn, (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_Throws_ForStudentWithoutEnrollmentInClass()
    {
        using var env = new Env();
        var seed = await SeedAsync(env);
        int strangerId;
        await using (var context = env.SeedContext())
        {
            var stranger = new Student { FirstName = "Cem", LastName = "Yilmaz" };
            context.Add(stranger);
            await context.SaveChangesAsync();
            strangerId = stranger.Id;
        }

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => env.Service.UpdateJoinedOnAsync(seed.ClassId, strangerId, new DateTime(2025, 9, 15)));

        await using var check = env.Db.CreateContext();
        Assert.Equal(2, await check.Enrollments.CountAsync());
        Assert.Empty(await check.Enrollments.Where(e => e.StudentId == strangerId).ToListAsync());
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_ThrowsClosedYear_ForLockedClosedYear()
    {
        using var env = new Env();
        var seed = await SeedAsync(env, SchoolYearStatus.Closed);

        await Assert.ThrowsAsync<ClosedYearException>(
            () => env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2025, 9, 15)));

        Assert.Equal(OriginalJoinedOn, (await LoadAsync(env, seed.ClassId, seed.StudentId)).JoinedOn);
        await using var context = env.Db.CreateContext();
        Assert.Empty(await context.AuditEntries.ToListAsync());
    }

    [Fact]
    public async Task UpdateJoinedOnAsync_WritesAuditEntryWithReason_ForUnlockedClosedYear()
    {
        using var env = new Env();
        var seed = await SeedAsync(
            env, SchoolYearStatus.Closed, unlockedUntil: Now.AddDays(1), reason: "Correct join date");

        await env.Service.UpdateJoinedOnAsync(seed.ClassId, seed.StudentId, new DateTime(2025, 9, 15));

        var enrollment = await LoadAsync(env, seed.ClassId, seed.StudentId);
        Assert.Equal(new DateTime(2025, 9, 15), enrollment.JoinedOn);
        await using var context = env.Db.CreateContext();
        var entry = Assert.Single(await context.AuditEntries.AsNoTracking()
            .Where(a => a.EntityType == nameof(Enrollment)).ToListAsync());
        Assert.Equal(enrollment.Id, entry.EntityId);
        Assert.Equal(nameof(Enrollment.JoinedOn), entry.Field);
        Assert.Equal("Correct join date", entry.Reason);
    }
}
