using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grades;
using NexGrades.Domain.SchoolYears;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Classes;

public class RolloverServiceTests
{
    [Fact]
    public async Task RollClassInstanceForwardAsync_MarksOldInstanceRolledForward_AndCreatesNewOne()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var yearOld = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var yearNew = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = yearOld };
        var oldInstance = new ClassInstance { ClassGroup = group, SchoolYear = yearOld, Name = "5A" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        var enrollment = new Enrollment { Student = student, ClassInstance = oldInstance, JoinedOn = yearOld.StartDate };
        context.AddRange(yearOld, yearNew, group, oldInstance, student, enrollment);
        await context.SaveChangesAsync();

        var clock = new FixedClock(new DateTime(2026, 7, 15));
        var service = new RolloverService(db.CreateContextFactory(), clock);
        var newInstance = await service.RollClassInstanceForwardAsync(oldInstance.Id, yearNew.Id, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var refreshedOld = await verify.ClassInstances.FirstAsync(ci => ci.Id == oldInstance.Id);
        Assert.Equal(ClassInstanceStatus.RolledForward, refreshedOld.Status);

        Assert.Equal("6A", newInstance.Name);
        Assert.Equal(group.Id, newInstance.ClassGroupId);
        Assert.Equal(yearNew.Id, newInstance.SchoolYearId);
        Assert.Equal(ClassInstanceStatus.Active, newInstance.Status);

        var newEnrollments = await verify.Enrollments.Where(e => e.ClassInstanceId == newInstance.Id).ToListAsync();
        Assert.Single(newEnrollments);
        Assert.Equal(student.Id, newEnrollments[0].StudentId);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_CopiesBucketsFromCurrentTemplate_NotFromOldSnapshot()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var yearOld = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var yearNew = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = yearOld };
        var oldInstance = new ClassInstance { ClassGroup = group, SchoolYear = yearOld, Name = "5A" };
        var subject = new Subject { Name = "Mathematik", ShortCode = "MA" };
        var template = new BucketTemplate { Subject = subject, Name = "Schriftlich", Weight = 60m };
        var subjectInstance = new SubjectInstance { ClassInstance = oldInstance, Subject = subject };
        // Old snapshot deliberately diverges from the (later-edited) template, to prove rollover uses the template.
        var oldBucket = new GradeBucket { SubjectInstance = subjectInstance, Name = "Schriftlich", Weight = 50m };
        context.AddRange(yearOld, yearNew, group, oldInstance, subject, template, subjectInstance, oldBucket);
        await context.SaveChangesAsync();

        // Template is edited after the old instance's snapshot was taken.
        template.Weight = 80m;
        await context.SaveChangesAsync();

        var clock = new FixedClock(new DateTime(2026, 7, 15));
        var service = new RolloverService(db.CreateContextFactory(), clock);
        var newInstance = await service.RollClassInstanceForwardAsync(oldInstance.Id, yearNew.Id, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var newBuckets = await verify.GradeBuckets
            .Where(gb => gb.SubjectInstance.ClassInstanceId == newInstance.Id)
            .ToListAsync();

        Assert.Single(newBuckets);
        Assert.Equal(80m, newBuckets[0].Weight); // current template weight, not the old 50m snapshot.

        var refreshedOldBucket = await verify.GradeBuckets.FirstAsync(gb => gb.Id == oldBucket.Id);
        Assert.Equal(50m, refreshedOldBucket.Weight); // old snapshot itself is untouched.
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Throws_WhenInstanceIsNotActive()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var year = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A", Status = ClassInstanceStatus.Archived };
        context.AddRange(year, group, instance);
        await context.SaveChangesAsync();

        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RollClassInstanceForwardAsync(instance.Id, year.Id, "6A", DefaultName));
    }

    [Fact]
    public async Task ArchiveClassInstanceAsync_UnassignsTeacher_AndOptionallyEndsClassGroup()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var year = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var teacher = new Teacher { DisplayName = "Frau Meier" };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "9A", Teacher = teacher };
        context.AddRange(year, teacher, group, instance);
        await context.SaveChangesAsync();

        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 9, 1)));
        await service.ArchiveClassInstanceAsync(instance.Id, endClassGroup: true);

        await using var verify = db.CreateContext();
        var refreshedInstance = await verify.ClassInstances.FirstAsync(ci => ci.Id == instance.Id);
        var refreshedGroup = await verify.ClassGroups.FirstAsync(g => g.Id == group.Id);

        Assert.Equal(ClassInstanceStatus.Archived, refreshedInstance.Status);
        Assert.Null(refreshedInstance.TeacherId);
        Assert.Equal(ClassGroupStatus.Ended, refreshedGroup.Status);
    }

    private const string DefaultName = "Overall";

    private static readonly DateTime Now = new(2026, 7, 15);

    private sealed record Years(int OldId, int TargetId);

    private static RolloverService CreateService(SqliteTestDatabase db) => new(db.CreateContextFactory(), new FixedClock(Now));

    private static async Task<Years> SeedYearsAsync(
        SqliteTestDatabase db,
        SchoolYearStatus oldStatus = SchoolYearStatus.Active,
        SchoolYearStatus targetStatus = SchoolYearStatus.Planned,
        DateTime? oldUnlockedUntil = null)
    {
        await using var context = db.CreateContext();
        var oldYear = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = oldStatus,
            UnlockedUntil = oldUnlockedUntil,
            UnlockReason = oldUnlockedUntil is null ? null : "Test unlock",
        };
        var targetYear = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31), Status = targetStatus };
        context.AddRange(oldYear, targetYear);
        await context.SaveChangesAsync();
        return new Years(oldYear.Id, targetYear.Id);
    }

    private static async Task<(int ClassId, int GroupId)> AddClassAsync(
        SqliteTestDatabase db, int yearId, string name, ClassInstanceStatus status = ClassInstanceStatus.Active)
    {
        await using var context = db.CreateContext();
        var group = new ClassGroup { CohortLabel = $"Cohort {name}", FoundedInSchoolYearId = yearId };
        var instance = new ClassInstance { ClassGroup = group, SchoolYearId = yearId, Name = name, Status = status };
        context.AddRange(group, instance);
        await context.SaveChangesAsync();
        return (instance.Id, group.Id);
    }

    private static async Task<int> AddStudentAsync(
        SqliteTestDatabase db, int classId, string lastName, DateTime joinedOn, DateTime? leftOn = null)
    {
        await using var context = db.CreateContext();
        var student = new Student { FirstName = "Student", LastName = lastName };
        context.Students.Add(student);
        context.Enrollments.Add(new Enrollment { Student = student, ClassInstanceId = classId, JoinedOn = joinedOn, LeftOn = leftOn });
        await context.SaveChangesAsync();
        return student.Id;
    }

    private static async Task<int> CountAuditsAsync(SqliteTestDatabase db, string entityType)
    {
        await using var context = db.CreateContext();
        return await context.AuditEntries.CountAsync(a => a.EntityType == entityType);
    }

    private static async Task AssertNothingCreatedInTargetAsync(SqliteTestDatabase db, int targetYearId)
    {
        await using var verify = db.CreateContext();
        Assert.Empty(await verify.ClassInstances.Where(ci => ci.SchoolYearId == targetYearId).ToListAsync());
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Succeeds_AfterThePlannedYearWasEdited()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        await AddStudentAsync(db, classId, "Test", new DateTime(2025, 8, 1));
        var schoolYears = new SchoolYearService(db.CreateContextFactory(), new FixedClock(Now), NullLogger<SchoolYearService>.Instance);
        await schoolYears.UpdatePlannedYearAsync(years.TargetId, new SchoolYearDraft("Edited", new DateTime(2026, 9, 1), new DateTime(2027, 8, 15)));

        var rolled = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        Assert.Equal(years.TargetId, rolled.SchoolYearId);
        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.RolledForward, (await verify.ClassInstances.AsNoTracking().SingleAsync(ci => ci.Id == classId)).Status);
        Assert.Single(await verify.Enrollments.AsNoTracking().Where(e => e.ClassInstanceId == rolled.Id).ToListAsync());
    }

    [Fact]
    public async Task UpdatePlannedYearAsync_Succeeds_AfterClassesWereRolledIntoThePlannedYear()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        await AddStudentAsync(db, classId, "Test", new DateTime(2025, 8, 1));
        var rolled = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);
        var schoolYears = new SchoolYearService(db.CreateContextFactory(), new FixedClock(Now), NullLogger<SchoolYearService>.Instance);

        await schoolYears.UpdatePlannedYearAsync(years.TargetId, new SchoolYearDraft("Edited", new DateTime(2026, 9, 1), new DateTime(2027, 8, 15)));

        await using var verify = db.CreateContext();
        var target = await verify.SchoolYears.AsNoTracking().SingleAsync(sy => sy.Id == years.TargetId);
        Assert.Equal("Edited", target.Label);
        Assert.Equal(SchoolYearStatus.Planned, target.Status);
        Assert.Equal(years.TargetId, (await verify.ClassInstances.AsNoTracking().SingleAsync(ci => ci.Id == rolled.Id)).SchoolYearId);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Throws_WhenTargetYearIsMissing()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).RollClassInstanceForwardAsync(classId, 4711, "6A", DefaultName));

        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(SchoolYearStatus.Active)]
    [InlineData(SchoolYearStatus.Closed)]
    public async Task RollClassInstanceForwardAsync_Throws_WhenTargetYearIsNotPlanned(SchoolYearStatus targetStatus)
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db, targetStatus: targetStatus);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName));

        await AssertNothingCreatedInTargetAsync(db, years.TargetId);
        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync()).Status);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Throws_WhenTargetIsTheSourceYear()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db, oldStatus: SchoolYearStatus.Planned);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).RollClassInstanceForwardAsync(classId, years.OldId, "6A", DefaultName));

        await using var verify = db.CreateContext();
        var instance = await verify.ClassInstances.SingleAsync();
        Assert.Equal(ClassInstanceStatus.Active, instance.Status);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Throws_WhenTargetStartsBeforeSourceYear()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.TargetId, "5A");
        await using (var context = db.CreateContext())
        {
            // The class lives in the later year; the "target" is the earlier, Planned one.
            (await context.SchoolYears.SingleAsync(sy => sy.Id == years.OldId)).Status = SchoolYearStatus.Planned;
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).RollClassInstanceForwardAsync(classId, years.OldId, "4A", DefaultName));

        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync()).Status);
        Assert.Equal(1, await verify.ClassInstances.CountAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RollClassInstanceForwardAsync_Throws_ForEmptyName(string name)
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, name, DefaultName));

        await AssertNothingCreatedInTargetAsync(db, years.TargetId);
        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync()).Status);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_TrimsName()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");

        var created = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "  6A  ", DefaultName);

        Assert.Equal("6A", created.Name);
        await using var verify = db.CreateContext();
        Assert.Equal("6A", (await verify.ClassInstances.SingleAsync(ci => ci.Id == created.Id)).Name);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Throws_WhenClassGroupAlreadyHasInstanceInTargetYear()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, groupId) = await AddClassAsync(db, years.OldId, "5A");
        await using (var context = db.CreateContext())
        {
            context.ClassInstances.Add(new ClassInstance { ClassGroupId = groupId, SchoolYearId = years.TargetId, Name = "6A" });
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6B", DefaultName));

        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync(ci => ci.Id == classId)).Status);
        Assert.Equal(1, await verify.ClassInstances.CountAsync(ci => ci.SchoolYearId == years.TargetId));
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_RollsBackEverything_WhenStudentIsAlreadyEnrolledInTargetYear()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var studentId = await AddStudentAsync(db, classId, "A", new DateTime(2025, 8, 1));
        var (otherClassId, _) = await AddClassAsync(db, years.TargetId, "6X");
        await using (var context = db.CreateContext())
        {
            context.Enrollments.Add(new Enrollment { StudentId = studentId, ClassInstanceId = otherClassId, JoinedOn = new DateTime(2026, 8, 1) });
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName));

        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync(ci => ci.Id == classId)).Status);
        Assert.Equal(1, await verify.ClassInstances.CountAsync(ci => ci.SchoolYearId == years.TargetId));
        Assert.Equal(2, await verify.Enrollments.CountAsync());
    }

    [Fact]
    public async Task GetClassRolloverStatesAsync_CountsOnlyCurrentlyActiveStudents_ForActiveClass()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        await AddStudentAsync(db, classId, "A", new DateTime(2025, 8, 1));
        await AddStudentAsync(db, classId, "B", new DateTime(2025, 8, 1), leftOn: new DateTime(2026, 1, 31));
        await AddStudentAsync(db, classId, "C", new DateTime(2026, 9, 1));

        var states = await CreateService(db).GetClassRolloverStatesAsync(years.OldId, years.TargetId);

        var state = Assert.Single(states);
        Assert.Equal(classId, state.ClassInstanceId);
        Assert.Equal("5A", state.Name);
        Assert.Equal(ClassInstanceStatus.Active, state.Status);
        Assert.Equal(1, state.CarryOverStudentCount);
        Assert.Equal("6A", state.SuggestedName);
        Assert.Null(state.SuccessorClassInstanceId);
        Assert.Null(state.SuccessorName);
        Assert.False(state.IsClassGroupEnded);
    }

    [Fact]
    public async Task GetClassRolloverStatesAsync_ReportsSuccessor_ForRolledForwardClass()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        await AddStudentAsync(db, classId, "A", new DateTime(2025, 8, 1));
        await AddStudentAsync(db, classId, "B", new DateTime(2025, 8, 1));
        var service = CreateService(db);
        var successor = await service.RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        var states = await service.GetClassRolloverStatesAsync(years.OldId, years.TargetId);

        var state = Assert.Single(states);
        Assert.Equal(ClassInstanceStatus.RolledForward, state.Status);
        Assert.Equal(2, state.CarryOverStudentCount);
        Assert.Equal(successor.Id, state.SuccessorClassInstanceId);
        Assert.Equal("6A", state.SuccessorName);
    }

    [Fact]
    public async Task GetClassRolloverStatesAsync_ReportsEndedGroup_ForArchivedClass()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "9A");
        await AddStudentAsync(db, classId, "A", new DateTime(2025, 8, 1));
        var service = CreateService(db);
        await service.ArchiveClassInstanceAsync(classId, endClassGroup: true);

        var states = await service.GetClassRolloverStatesAsync(years.OldId, years.TargetId);

        var state = Assert.Single(states);
        Assert.Equal(ClassInstanceStatus.Archived, state.Status);
        Assert.Equal(0, state.CarryOverStudentCount);
        Assert.True(state.IsClassGroupEnded);
        Assert.Null(state.SuccessorClassInstanceId);
    }

    [Fact]
    public async Task GetClassRolloverStatesAsync_Throws_ForMissingYear()
    {
        using var db = new SqliteTestDatabase();

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).GetClassRolloverStatesAsync(4711, null));
    }

    [Fact]
    public async Task GetClassRolloverStatesAsync_Throws_ForMissingTargetYear()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).GetClassRolloverStatesAsync(years.OldId, 4711));
    }

    [Fact]
    public async Task EndOfYearFlow_CanResumeAndComplete_AfterOneClassFailedOnConflict()
    {
        using var db = new SqliteTestDatabase();
        var clock = new FixedClock(Now);
        var years = await SeedYearsAsync(db);
        var (classAId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (classBId, _) = await AddClassAsync(db, years.OldId, "5B");
        await AddStudentAsync(db, classAId, "A", new DateTime(2025, 8, 1));
        var conflictedStudentId = await AddStudentAsync(db, classBId, "B", new DateTime(2025, 8, 1));
        var (blockerClassId, _) = await AddClassAsync(db, years.TargetId, "6X");
        int blockerEnrollmentId;
        await using (var context = db.CreateContext())
        {
            var blocker = new Enrollment { StudentId = conflictedStudentId, ClassInstanceId = blockerClassId, JoinedOn = new DateTime(2026, 8, 1) };
            context.Enrollments.Add(blocker);
            await context.SaveChangesAsync();
            blockerEnrollmentId = blocker.Id;
        }

        var rollover = new RolloverService(db.CreateContextFactory(), clock);
        var close = new YearCloseService(db.CreateContextFactory(), clock, NullLogger<YearCloseService>.Instance);

        await rollover.RollClassInstanceForwardAsync(classAId, years.TargetId, "6A", DefaultName);
        await Assert.ThrowsAsync<InvariantViolationException>(() => rollover.RollClassInstanceForwardAsync(classBId, years.TargetId, "6B", DefaultName));

        var midStates = await rollover.GetClassRolloverStatesAsync(years.OldId, years.TargetId);
        Assert.Equal(ClassInstanceStatus.RolledForward, midStates.Single(s => s.ClassInstanceId == classAId).Status);
        Assert.Equal(ClassInstanceStatus.Active, midStates.Single(s => s.ClassInstanceId == classBId).Status);
        await Assert.ThrowsAsync<InvariantViolationException>(() => close.CloseAndActivateNextYearAsync(years.OldId, years.TargetId));

        await using (var context = db.CreateContext())
        {
            // Resolve the conflict in test setup (the product never deletes) and retry only the failed class.
            context.Enrollments.Remove(await context.Enrollments.SingleAsync(e => e.Id == blockerEnrollmentId));
            await context.SaveChangesAsync();
        }

        await rollover.RollClassInstanceForwardAsync(classBId, years.TargetId, "6B", DefaultName);
        await close.CloseAndActivateNextYearAsync(years.OldId, years.TargetId);

        await using var verify = db.CreateContext();
        Assert.Equal(SchoolYearStatus.Closed, (await verify.SchoolYears.SingleAsync(sy => sy.Id == years.OldId)).Status);
        Assert.Equal(SchoolYearStatus.Active, (await verify.SchoolYears.SingleAsync(sy => sy.Id == years.TargetId)).Status);
    }

    private static async Task<(int ClassId, int TargetYearId)> SeedForNameAsync(SqliteTestDatabase db, string oldName)
    {
        await using var context = db.CreateContext();
        var yearOld = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var yearNew = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Cohort A", FoundedInSchoolYear = yearOld };
        var oldInstance = new ClassInstance { ClassGroup = group, SchoolYear = yearOld, Name = oldName };
        context.AddRange(yearOld, yearNew, group, oldInstance);
        await context.SaveChangesAsync();
        return (oldInstance.Id, yearNew.Id);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Throws_AndChangesNothing_WhenNewNameIsTooLong()
    {
        using var db = new SqliteTestDatabase();
        var (classId, targetId) = await SeedForNameAsync(db, "5A");
        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2026, 7, 15)));

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.RollClassInstanceForwardAsync(classId, targetId, new string('x', ClassService.MaxNameLength + 1), DefaultName));

        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.AsNoTracking().SingleAsync(ci => ci.Id == classId)).Status);
        Assert.Equal(1, await verify.ClassInstances.CountAsync());
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Accepts_NewNameOfMaximumLength()
    {
        using var db = new SqliteTestDatabase();
        var (classId, targetId) = await SeedForNameAsync(db, "5A");
        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2026, 7, 15)));
        var name = new string('x', ClassService.MaxNameLength);

        var created = await service.RollClassInstanceForwardAsync(classId, targetId, name, DefaultName);

        Assert.Equal(name, created.Name);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Accepts_UnchangedLegacyNameLongerThanMaximum()
    {
        using var db = new SqliteTestDatabase();
        var legacyName = new string('y', ClassService.MaxNameLength + 5);
        var (classId, targetId) = await SeedForNameAsync(db, legacyName);
        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2026, 7, 15)));

        var created = await service.RollClassInstanceForwardAsync(classId, targetId, "  " + legacyName + " ", DefaultName);

        Assert.Equal(legacyName, created.Name);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_CopiesOnlyActiveTemplates_InSortOrder()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var yearOld = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var yearNew = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Kohorte 2019", FoundedInSchoolYear = yearOld };
        var oldInstance = new ClassInstance { ClassGroup = group, SchoolYear = yearOld, Name = "5A" };
        var subject = new Subject { Name = "Mathematik", ShortCode = "MA" };
        var subjectInstance = new SubjectInstance { ClassInstance = oldInstance, Subject = subject };
        context.AddRange(yearOld, yearNew, group, oldInstance, subject, subjectInstance);
        context.BucketTemplates.AddRange(
            new BucketTemplate { Subject = subject, Name = "Mitarbeit", Weight = 20m, SortOrder = 3 },
            new BucketTemplate { Subject = subject, Name = "Alt", Weight = 50m, SortOrder = 2, ArchivedOn = new DateTime(2026, 1, 1) },
            new BucketTemplate { Subject = subject, Name = "Schriftlich", Weight = 80m, SortOrder = 1 });
        await context.SaveChangesAsync();

        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2026, 7, 15)));
        var newInstance = await service.RollClassInstanceForwardAsync(oldInstance.Id, yearNew.Id, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var buckets = await verify.GradeBuckets.AsNoTracking()
            .Where(gb => gb.SubjectInstance.ClassInstanceId == newInstance.Id)
            .OrderBy(gb => gb.Id)
            .ToListAsync();
        Assert.Equal(["Schriftlich", "Mitarbeit"], buckets.Select(b => b.Name));
        Assert.Equal([80m, 20m], buckets.Select(b => b.Weight));
        Assert.Equal([1, 3], buckets.Select(b => b.SortOrder));
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_SkipsUnassignedSubjectInstances_AndCarriesTheAssignedOnes()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        var yearOld = new SchoolYear { Label = "2025/26", StartDate = new DateTime(2025, 8, 1), EndDate = new DateTime(2026, 7, 31) };
        var yearNew = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = yearOld };
        var oldInstance = new ClassInstance { ClassGroup = group, SchoolYear = yearOld, Name = "5A" };
        var kept = new Subject { Name = "Subject A", ShortCode = "SA" };
        var dropped = new Subject { Name = "Subject B", ShortCode = "SB" };
        var keptTemplate = new BucketTemplate { Subject = kept, Name = "Written", Weight = 100m };
        var droppedTemplate = new BucketTemplate { Subject = dropped, Name = "Written", Weight = 100m };
        var keptInstance = new SubjectInstance { ClassInstance = oldInstance, Subject = kept };
        var droppedInstance = new SubjectInstance { ClassInstance = oldInstance, Subject = dropped, UnassignedOn = new DateTime(2026, 1, 1) };
        context.AddRange(yearOld, yearNew, group, oldInstance, kept, dropped, keptTemplate, droppedTemplate, keptInstance, droppedInstance);
        await context.SaveChangesAsync();

        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2026, 7, 15)));
        var newInstance = await service.RollClassInstanceForwardAsync(oldInstance.Id, yearNew.Id, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var carried = await verify.SubjectInstances.Where(si => si.ClassInstanceId == newInstance.Id).ToListAsync();
        var carriedInstance = Assert.Single(carried);
        Assert.Equal(kept.Id, carriedInstance.SubjectId);
        Assert.Null(carriedInstance.UnassignedOn);
        Assert.Equal(1, await verify.GradeBuckets.CountAsync(gb => gb.SubjectInstanceId == carriedInstance.Id));
    }

    private static async Task<(int SubjectId, int SubjectInstanceId)> AddSubjectAsync(
        SqliteTestDatabase db, int classId, string name, params BucketTemplate[] templates)
    {
        await using var context = db.CreateContext();
        var subject = new Subject { Name = name, ShortCode = name[..2].ToUpperInvariant() };
        foreach (var template in templates)
        {
            subject.BucketTemplates.Add(template);
        }

        var subjectInstance = new SubjectInstance { ClassInstanceId = classId, Subject = subject };
        context.SubjectInstances.Add(subjectInstance);
        await context.SaveChangesAsync();
        return (subject.Id, subjectInstance.Id);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_AddsDefaultTemplateAndBucket_WhenCarriedSubjectHasNoTemplate()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(db, classId, "Mathematik");

        var rolled = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var template = await verify.BucketTemplates.AsNoTracking().SingleAsync(t => t.SubjectId == subjectId);
        Assert.Equal(DefaultName, template.Name);
        Assert.Equal(100m, template.Weight);
        Assert.Null(template.ArchivedOn);
        var bucket = await verify.GradeBuckets.AsNoTracking().SingleAsync(gb => gb.SubjectInstance.ClassInstanceId == rolled.Id);
        Assert.Equal(DefaultName, bucket.Name);
        Assert.Equal(100m, bucket.Weight);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_AddsDefaultTemplateAfterArchivedOnes_WhenCarriedSubjectHasOnlyArchivedTemplates()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(
            db, classId, "Mathematik",
            new BucketTemplate { Name = "Alt", Weight = 50m, SortOrder = 4, ArchivedOn = new DateTime(2026, 1, 1) });

        var rolled = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var templates = await verify.BucketTemplates.AsNoTracking().Where(t => t.SubjectId == subjectId).OrderBy(t => t.SortOrder).ToListAsync();
        Assert.Equal(["Alt", DefaultName], templates.Select(t => t.Name));
        Assert.Equal([4, 5], templates.Select(t => t.SortOrder));
        Assert.NotNull(templates[0].ArchivedOn);
        Assert.Null(templates[1].ArchivedOn);
        var bucket = await verify.GradeBuckets.AsNoTracking().SingleAsync(gb => gb.SubjectInstance.ClassInstanceId == rolled.Id);
        Assert.Equal(DefaultName, bucket.Name);
        Assert.Equal(100m, bucket.Weight);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_AddsNoTemplate_WhenCarriedSubjectHasActiveTemplates()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(
            db, classId, "Mathematik",
            new BucketTemplate { Name = "Schriftlich", Weight = 60m, SortOrder = 1 },
            new BucketTemplate { Name = "Mitarbeit", Weight = 40m, SortOrder = 2 });

        var rolled = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var templates = await verify.BucketTemplates.AsNoTracking().Where(t => t.SubjectId == subjectId).ToListAsync();
        Assert.Equal(2, templates.Count);
        Assert.DoesNotContain(templates, t => t.Name == DefaultName);
        var buckets = await verify.GradeBuckets.AsNoTracking()
            .Where(gb => gb.SubjectInstance.ClassInstanceId == rolled.Id).OrderBy(gb => gb.SortOrder).ToListAsync();
        Assert.Equal(["Schriftlich", "Mitarbeit"], buckets.Select(b => b.Name));
        Assert.Equal([60m, 40m], buckets.Select(b => b.Weight));
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_LeavesOldYearBucketsUntouched_WhenDefaultTemplateIsAdded()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (_, oldSubjectInstanceId) = await AddSubjectAsync(db, classId, "Mathematik");
        await using (var context = db.CreateContext())
        {
            context.GradeBuckets.Add(new GradeBucket { SubjectInstanceId = oldSubjectInstanceId, Name = "Old snapshot", Weight = 70m, SortOrder = 1 });
            await context.SaveChangesAsync();
        }

        await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var oldBucket = await verify.GradeBuckets.AsNoTracking().SingleAsync(gb => gb.SubjectInstanceId == oldSubjectInstanceId);
        Assert.Equal("Old snapshot", oldBucket.Name);
        Assert.Equal(70m, oldBucket.Weight);
        Assert.Equal(2, await verify.GradeBuckets.CountAsync());
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_AddsDefaultTemplate_WhenActiveYearHasInterceptorAttached()
    {
        using var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(new FixedClock(Now)));
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(db, classId, "Mathematik");

        await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        Assert.Equal(1, await verify.BucketTemplates.CountAsync(t => t.SubjectId == subjectId));
        Assert.Equal(0, await verify.AuditEntries.CountAsync());
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_RollsBackEverything_WhenTheSaveFailsAfterTheTemplateIsAdded()
    {
        using var db = new SqliteTestDatabase(new ThrowAfterSaveInterceptor<GradeBucket>());
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(db, classId, "Mathematik");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName));

        await AssertNothingCreatedInTargetAsync(db, years.TargetId);
        await using var verify = db.CreateContext();
        Assert.Empty(await verify.BucketTemplates.Where(t => t.SubjectId == subjectId).ToListAsync());
        Assert.Empty(await verify.GradeBuckets.ToListAsync());
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync(ci => ci.Id == classId)).Status);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_AddsNoTemplate_WhenSubjectInstanceIsUnassigned()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, subjectInstanceId) = await AddSubjectAsync(db, classId, "Mathematik");
        await using (var context = db.CreateContext())
        {
            (await context.SubjectInstances.SingleAsync(si => si.Id == subjectInstanceId)).UnassignedOn = new DateTime(2026, 1, 1);
            await context.SaveChangesAsync();
        }

        var rolled = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        Assert.Empty(await verify.SubjectInstances.Where(si => si.ClassInstanceId == rolled.Id).ToListAsync());
        Assert.Empty(await verify.BucketTemplates.Where(t => t.SubjectId == subjectId).ToListAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("TooLong")]
    public async Task RollClassInstanceForwardAsync_Throws_AndCreatesNothing_ForInvalidDefaultTemplateName(string defaultName)
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(db, classId, "Mathematik");
        var name = defaultName == "TooLong" ? new string('x', BucketTemplateLayout.MaxNameLength + 1) : defaultName;

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", name));

        await AssertNothingCreatedInTargetAsync(db, years.TargetId);
        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync(ci => ci.Id == classId)).Status);
        Assert.Empty(await verify.BucketTemplates.Where(t => t.SubjectId == subjectId).ToListAsync());
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Accepts_DefaultTemplateNameOfMaximumLength()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(db, classId, "Mathematik");
        var name = new string('x', BucketTemplateLayout.MaxNameLength);

        await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", name);

        await using var verify = db.CreateContext();
        Assert.Equal(name, (await verify.BucketTemplates.SingleAsync(t => t.SubjectId == subjectId)).Name);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_AddsDefaultTemplateWithoutAuditEntry_WhenSourceYearIsClosedButUnlocked()
    {
        using var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(new FixedClock(Now)));
        var years = await SeedYearsAsync(db, oldStatus: SchoolYearStatus.Closed, oldUnlockedUntil: Now.AddDays(1));
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (subjectId, _) = await AddSubjectAsync(db, classId, "Mathematik");
        // The rollover's status change of the class is audited on top of the seeding writes, which proves the interceptor ran.
        var auditedClassWrites = await CountAuditsAsync(db, nameof(ClassInstance));
        var rolled = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        Assert.True(await CountAuditsAsync(db, nameof(ClassInstance)) > auditedClassWrites);
        Assert.Equal(DefaultName, (await verify.BucketTemplates.SingleAsync(t => t.SubjectId == subjectId)).Name);
        Assert.Equal(1, await verify.GradeBuckets.CountAsync(gb => gb.SubjectInstance.ClassInstanceId == rolled.Id));
        Assert.Equal(0, await verify.AuditEntries.CountAsync(a => a.EntityType == nameof(BucketTemplate)));
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_Throws_ForInvalidDefaultTemplateName_EvenWhenNoSubjectNeedsIt()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", " "));

        await AssertNothingCreatedInTargetAsync(db, years.TargetId);
        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await verify.ClassInstances.SingleAsync(ci => ci.Id == classId)).Status);
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_CopiesParticipationOverrides_ForCarriedStudentsOnly()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var carriedId = await AddStudentAsync(db, classId, "Carried", new DateTime(2025, 8, 1));
        var leftId = await AddStudentAsync(db, classId, "Left", new DateTime(2025, 8, 1), leftOn: new DateTime(2026, 2, 1));
        var noRowId = await AddStudentAsync(db, classId, "NoRow", new DateTime(2025, 8, 1));
        var (_, subjectInstanceId) = await AddSubjectAsync(db, classId, "Subject A", new BucketTemplate { Name = "Written", Weight = 100m });

        var from = new DateTime(2025, 9, 1);
        var to = new DateTime(2026, 1, 31);
        int oldCarriedRowId;
        await using (var seed = db.CreateContext())
        {
            var carriedRow = new SubjectParticipation { SubjectInstanceId = subjectInstanceId, StudentId = carriedId, Mode = ParticipationMode.Exempt, From = from, To = to };
            seed.SubjectParticipations.AddRange(
                carriedRow,
                new SubjectParticipation { SubjectInstanceId = subjectInstanceId, StudentId = leftId, Mode = ParticipationMode.Exempt });
            await seed.SaveChangesAsync();
            oldCarriedRowId = carriedRow.Id;
        }

        var newInstance = await CreateService(db).RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        await using var verify = db.CreateContext();
        var newSubjectInstanceId = (await verify.SubjectInstances.SingleAsync(si => si.ClassInstanceId == newInstance.Id)).Id;
        var copied = await verify.SubjectParticipations.Where(p => p.SubjectInstanceId == newSubjectInstanceId).ToListAsync();
        var copy = Assert.Single(copied);
        Assert.Equal(carriedId, copy.StudentId);
        Assert.NotEqual(oldCarriedRowId, copy.Id);
        Assert.Equal(ParticipationMode.Exempt, copy.Mode);
        Assert.Equal(from, copy.From);
        Assert.Equal(to, copy.To);
        Assert.DoesNotContain(copied, p => p.StudentId == leftId || p.StudentId == noRowId);

        var oldRows = await verify.SubjectParticipations.Where(p => p.SubjectInstanceId == subjectInstanceId).ToListAsync();
        Assert.Equal(2, oldRows.Count);
        var oldCarried = oldRows.Single(p => p.Id == oldCarriedRowId);
        Assert.Equal(carriedId, oldCarried.StudentId);
        Assert.Equal(from, oldCarried.From);
        Assert.Equal(to, oldCarried.To);
    }

    [Fact]
    public async Task ArchiveClassInstanceAsync_KeepsClassGroupActive_WhenNotEndingTheGroup()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, groupId) = await AddClassAsync(db, years.OldId, "9A");

        await CreateService(db).ArchiveClassInstanceAsync(classId, endClassGroup: false);

        await using var verify = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Archived, (await verify.ClassInstances.SingleAsync(ci => ci.Id == classId)).Status);
        Assert.Equal(ClassGroupStatus.Active, (await verify.ClassGroups.SingleAsync(g => g.Id == groupId)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ArchiveClassInstanceAsync_KeepsEnrollmentsAndGrades_WhetherOrNotTheGroupEnds(bool endClassGroup)
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "9A");
        var joinedOn = new DateTime(2025, 8, 1);
        var studentId = await AddStudentAsync(db, classId, "Graded", joinedOn);
        var (_, subjectInstanceId) = await AddSubjectAsync(db, classId, "Testkunde");
        await using (var context = db.CreateContext())
        {
            context.Grades.Add(new Grade
            {
                GradeBucket = new GradeBucket { SubjectInstanceId = subjectInstanceId, Name = "Written", Weight = 100m },
                StudentId = studentId,
                Value = 2m,
                RecordedOn = new DateOnly(2025, 10, 1),
            });
            await context.SaveChangesAsync();
        }

        await CreateService(db).ArchiveClassInstanceAsync(classId, endClassGroup);

        Assert.Equal([(studentId, joinedOn, null)], await ReadEnrollmentDatesAsync(db, classId));
        await using var verify = db.CreateContext();
        var grade = await verify.Grades.Include(g => g.GradeBucket).SingleAsync();
        Assert.Equal((studentId, 2m, null), (grade.StudentId, grade.Value, grade.VoidedOn));
        Assert.Equal((subjectInstanceId, 100m, null), (grade.GradeBucket.SubjectInstanceId, grade.GradeBucket.Weight, grade.GradeBucket.ArchivedOn));
    }

    [Theory]
    [InlineData(ClassInstanceStatus.RolledForward)]
    [InlineData(ClassInstanceStatus.Archived)]
    public async Task ArchiveClassInstanceAsync_Throws_AndChangesNothing_ForNonActiveInstance(ClassInstanceStatus status)
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, groupId) = await AddClassAsync(db, years.OldId, "9A", status);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).ArchiveClassInstanceAsync(classId, endClassGroup: true));

        await using var verify = db.CreateContext();
        Assert.Equal(status, (await verify.ClassInstances.SingleAsync(ci => ci.Id == classId)).Status);
        Assert.Equal(ClassGroupStatus.Active, (await verify.ClassGroups.SingleAsync(g => g.Id == groupId)).Status);
    }

    [Fact]
    public async Task ArchiveClassInstanceAsync_Throws_ForUnknownInstance()
    {
        using var db = new SqliteTestDatabase();
        await SeedYearsAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).ArchiveClassInstanceAsync(9999, endClassGroup: true));
    }

    [Theory]
    [InlineData("2026-07-05T09:15:00")] // ended early, as the reminder on Home suggests
    [InlineData("2026-08-01T00:00:00")] // on the first day of the new year
    [InlineData("2026-11-20T14:30:00")] // ended late, in the middle of the new year
    public async Task RollClassInstanceForwardAsync_SetsJoinedOnToTheFirstDayOfTheTargetYear_WheneverItRuns(string now)
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        await using (var context = db.CreateContext())
        {
            // A start with a time of day, to show that the joined date is stored date-only.
            var target = await context.SchoolYears.SingleAsync(y => y.Id == years.TargetId);
            target.StartDate = new DateTime(2026, 8, 1, 13, 45, 0);
            await context.SaveChangesAsync();
        }

        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var stayed = await AddStudentAsync(db, classId, "Stayed", new DateTime(2025, 8, 1));
        var joinedLate = await AddStudentAsync(db, classId, "Later", new DateTime(2026, 3, 9, 10, 0, 0));
        var left = await AddStudentAsync(db, classId, "Left", new DateTime(2025, 8, 1), new DateTime(2026, 2, 1));
        var sourceBefore = await ReadEnrollmentDatesAsync(db, classId);

        var service = new RolloverService(db.CreateContextFactory(), new FixedClock(DateTime.Parse(now, CultureInfo.InvariantCulture)));
        var rolled = await service.RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        var carried = await ReadEnrollmentDatesAsync(db, rolled.Id);
        Assert.Equal(
            [(stayed, new DateTime(2026, 8, 1), null), (joinedLate, new DateTime(2026, 8, 1), (DateTime?)null)],
            carried);
        Assert.DoesNotContain(carried, e => e.StudentId == left);
        Assert.Equal(sourceBefore, await ReadEnrollmentDatesAsync(db, classId));
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_SetsTheSameJoinedOn_WhenAPartlyFinishedRolloverIsResumed()
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (firstId, _) = await AddClassAsync(db, years.OldId, "5A");
        var (secondId, _) = await AddClassAsync(db, years.OldId, "7B");
        await AddStudentAsync(db, firstId, "First", new DateTime(2025, 8, 1));
        await AddStudentAsync(db, secondId, "Second", new DateTime(2025, 8, 1));
        var first = await new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2026, 7, 10)))
            .RollClassInstanceForwardAsync(firstId, years.TargetId, "6A", DefaultName);
        var resumed = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2026, 9, 20)));
        var states = await resumed.GetClassRolloverStatesAsync(years.OldId, years.TargetId);

        var second = await resumed.RollClassInstanceForwardAsync(secondId, years.TargetId, "8B", DefaultName);

        Assert.Equal([1, 1], states.Select(s => s.CarryOverStudentCount));
        Assert.Equal(new DateTime(2026, 8, 1), Assert.Single(await ReadEnrollmentDatesAsync(db, first.Id)).JoinedOn);
        Assert.Equal(new DateTime(2026, 8, 1), Assert.Single(await ReadEnrollmentDatesAsync(db, second.Id)).JoinedOn);
    }

    [Theory]
    [InlineData("2026-07-05")]
    [InlineData("2026-09-15")]
    public async Task RollClassInstanceForwardAsync_LetsTheStudentBeGraded_FromTheFirstDayOfTheNewYear(string rolloverDay)
    {
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        var studentId = await AddStudentAsync(db, classId, "Test", new DateTime(2025, 8, 1));
        await AddSubjectAsync(db, classId, "Mathematik");
        var clock = new FixedClock(DateTime.Parse(rolloverDay, CultureInfo.InvariantCulture));
        var rolled = await new RolloverService(db.CreateContextFactory(), clock)
            .RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);
        await new YearCloseService(db.CreateContextFactory(), clock, NullLogger<YearCloseService>.Instance)
            .CloseAndActivateNextYearAsync(years.OldId, years.TargetId);
        int bucketId;
        await using (var context = db.CreateContext())
        {
            bucketId = (await context.GradeBuckets.SingleAsync(b => b.SubjectInstance.ClassInstanceId == rolled.Id)).Id;
        }

        var grades = new GradeService(db.CreateContextFactory(), clock);
        var grade = await grades.RecordGradeAsync(bucketId, studentId, 2.0m, new DateOnly(2026, 8, 1));

        Assert.NotEqual(0, grade.Id);
        await Assert.ThrowsAsync<InvariantViolationException>(
            () => grades.RecordGradeAsync(bucketId, studentId, 2.0m, new DateOnly(2026, 7, 31)));
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_CarriesStudentsAgain_BeforeTheirYearHasStarted()
    {
        // A year that was ended early is Active before its first day, so its joined dates are still ahead.
        using var db = new SqliteTestDatabase();
        var years = await SeedYearsAsync(db, SchoolYearStatus.Active);
        var (classId, _) = await AddClassAsync(db, years.OldId, "5A");
        await AddStudentAsync(db, classId, "Test", new DateTime(2025, 8, 1));

        var early = new RolloverService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 7, 20)));

        var states = await early.GetClassRolloverStatesAsync(years.OldId, years.TargetId);
        var rolled = await early.RollClassInstanceForwardAsync(classId, years.TargetId, "6A", DefaultName);

        Assert.Equal(1, Assert.Single(states).CarryOverStudentCount);
        Assert.Single(await ReadEnrollmentDatesAsync(db, rolled.Id));
    }

    private static async Task<List<(int StudentId, DateTime JoinedOn, DateTime? LeftOn)>> ReadEnrollmentDatesAsync(
        SqliteTestDatabase db, int classId)
    {
        await using var context = db.CreateContext();
        var enrollments = await context.Enrollments.AsNoTracking()
            .Where(e => e.ClassInstanceId == classId)
            .OrderBy(e => e.StudentId)
            .ToListAsync();
        return [.. enrollments.Select(e => (e.StudentId, e.JoinedOn, e.LeftOn))];
    }
}
