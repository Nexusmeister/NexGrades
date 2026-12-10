using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Students;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Students;

public class EnrollmentServiceTests
{
    [Fact]
    public async Task CreateEnrollmentAsync_Succeeds_ForAFirstEnrollmentInAYear()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var year = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = year };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.AddRange(year, group, classInstance, student);
        await context.SaveChangesAsync();

        var service = new EnrollmentService(db.CreateContextFactory());
        var enrollment = await service.CreateEnrollmentAsync(student.Id, classInstance.Id, year.StartDate);

        Assert.NotEqual(0, enrollment.Id);
        Assert.Equal(student.Id, enrollment.StudentId);
        Assert.Equal(classInstance.Id, enrollment.ClassInstanceId);

        await using var verify = db.CreateContext();
        var stored = await verify.Enrollments.AsNoTracking().SingleAsync();
        Assert.Equal(enrollment.Id, stored.Id);
        Assert.Equal(student.Id, stored.StudentId);
        Assert.Equal(classInstance.Id, stored.ClassInstanceId);
        Assert.Equal(year.StartDate, stored.JoinedOn);
    }

    [Fact]
    public async Task CreateEnrollmentAsync_Throws_WhenStudentAlreadyEnrolledElsewhereInSameSchoolYear()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var year = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var groupA = new ClassGroup { CohortLabel = "Kohorte A", FoundedInSchoolYear = year };
        var groupB = new ClassGroup { CohortLabel = "Kohorte B", FoundedInSchoolYear = year };
        var classA = new ClassInstance { ClassGroup = groupA, SchoolYear = year, Name = "5A" };
        var classB = new ClassInstance { ClassGroup = groupB, SchoolYear = year, Name = "5B" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.AddRange(year, groupA, groupB, classA, classB, student);
        await context.SaveChangesAsync();

        var service = new EnrollmentService(db.CreateContextFactory());
        await service.CreateEnrollmentAsync(student.Id, classA.Id, year.StartDate);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.CreateEnrollmentAsync(student.Id, classB.Id, year.StartDate));

        await using var verify = db.CreateContext();
        var stored = await verify.Enrollments.AsNoTracking().SingleAsync();
        Assert.Equal(classA.Id, stored.ClassInstanceId);
    }

    [Fact]
    public async Task CreateEnrollmentAsync_Throws_WhenClassInstanceDoesNotExist()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.Add(student);
        await context.SaveChangesAsync();

        var service = new EnrollmentService(db.CreateContextFactory());

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.CreateEnrollmentAsync(student.Id, classInstanceId: 999, new DateTime(2025, 9, 1)));
    }

    [Fact]
    public async Task CreateEnrollmentAsync_Succeeds_ForStudentEnrolledInAnotherSchoolYear()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var yearOld = new SchoolYear { Label = "2024/25", StartDate = new DateTime(2024, 8, 1), EndDate = new DateTime(2025, 7, 31) };
        var yearNew = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var groupOld = new ClassGroup { CohortLabel = "Kohorte A", FoundedInSchoolYear = yearOld };
        var groupNew = new ClassGroup { CohortLabel = "Kohorte B", FoundedInSchoolYear = yearNew };
        var classOld = new ClassInstance { ClassGroup = groupOld, SchoolYear = yearOld, Name = "5A" };
        var classNew = new ClassInstance { ClassGroup = groupNew, SchoolYear = yearNew, Name = "6A" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.AddRange(yearOld, yearNew, groupOld, groupNew, classOld, classNew, student);
        await context.SaveChangesAsync();

        var service = new EnrollmentService(db.CreateContextFactory());
        await service.CreateEnrollmentAsync(student.Id, classOld.Id, yearOld.StartDate);
        await service.CreateEnrollmentAsync(student.Id, classNew.Id, yearNew.StartDate);

        await using var verify = db.CreateContext();
        var stored = await verify.Enrollments.AsNoTracking().Where(e => e.StudentId == student.Id).ToListAsync();
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, e => e.ClassInstanceId == classOld.Id);
        Assert.Contains(stored, e => e.ClassInstanceId == classNew.Id);
    }

    [Fact]
    public async Task CreateEnrollmentAsync_Succeeds_InTheNextYear_AfterTheStudentLeftAClass()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var yearOld = new SchoolYear { Label = "2024/25", StartDate = new DateTime(2024, 8, 1), EndDate = new DateTime(2025, 7, 31) };
        var yearNew = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var groupOld = new ClassGroup { CohortLabel = "Kohorte A", FoundedInSchoolYear = yearOld };
        var groupNew = new ClassGroup { CohortLabel = "Kohorte B", FoundedInSchoolYear = yearNew };
        var classOld = new ClassInstance { ClassGroup = groupOld, SchoolYear = yearOld, Name = "5A" };
        var classNew = new ClassInstance { ClassGroup = groupNew, SchoolYear = yearNew, Name = "6A" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        var left = new Enrollment
        {
            Student = student,
            ClassInstance = classOld,
            JoinedOn = yearOld.StartDate,
            LeftOn = new DateTime(2025, 2, 1),
        };
        context.AddRange(yearOld, yearNew, groupOld, groupNew, classOld, classNew, student, left);
        await context.SaveChangesAsync();

        var service = new EnrollmentService(db.CreateContextFactory());
        var enrollment = await service.CreateEnrollmentAsync(student.Id, classNew.Id, yearNew.StartDate);

        await using var verify = db.CreateContext();
        var stored = await verify.Enrollments.AsNoTracking().SingleAsync(e => e.Id == enrollment.Id);
        Assert.Equal(classNew.Id, stored.ClassInstanceId);
        Assert.Equal(2, await verify.Enrollments.CountAsync(e => e.StudentId == student.Id));
    }

    [Fact]
    public async Task CreateEnrollmentAsync_Throws_InAnotherClassOfTheSameYear_AfterTheStudentLeftAClass()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var year = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var groupA = new ClassGroup { CohortLabel = "Kohorte A", FoundedInSchoolYear = year };
        var groupB = new ClassGroup { CohortLabel = "Kohorte B", FoundedInSchoolYear = year };
        var classA = new ClassInstance { ClassGroup = groupA, SchoolYear = year, Name = "5A" };
        var classB = new ClassInstance { ClassGroup = groupB, SchoolYear = year, Name = "5B" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        var left = new Enrollment
        {
            Student = student,
            ClassInstance = classA,
            JoinedOn = year.StartDate,
            LeftOn = new DateTime(2025, 10, 1),
        };
        context.AddRange(year, groupA, groupB, classA, classB, student, left);
        await context.SaveChangesAsync();

        var service = new EnrollmentService(db.CreateContextFactory());

        // The at-most-one-enrollment-per-year rule counts rows that already carry a LeftOn.
        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.CreateEnrollmentAsync(student.Id, classB.Id, new DateTime(2025, 10, 1)));

        await using var verify = db.CreateContext();
        var stored = await verify.Enrollments.AsNoTracking().SingleAsync();
        Assert.Equal(classA.Id, stored.ClassInstanceId);
    }
}
