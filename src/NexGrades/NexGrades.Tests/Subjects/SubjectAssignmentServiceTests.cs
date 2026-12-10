using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

public class SubjectAssignmentServiceTests
{
    private const string DefaultName = "Overall";

    private static readonly DateTime Now = new(2025, 10, 1, 10, 0, 0);

    private static readonly DateOnly Day = new(2025, 9, 15);

    private sealed record Template(string Name, decimal Weight, int SortOrder, bool Archived = false);

    private sealed record Seeded(int YearId, int ClassId);

    private sealed record Counts(int SubjectInstances, int Buckets, int Templates, int Audits);

    private static SubjectAssignmentService CreateService(SqliteTestDatabase db) => new(db.CreateContextFactory(), new FixedClock(Now));

    private static async Task<Seeded> SeedAsync(
        SqliteTestDatabase db,
        SchoolYearStatus yearStatus = SchoolYearStatus.Active,
        ClassInstanceStatus classStatus = ClassInstanceStatus.Active,
        DateTime? unlockedUntil = null)
    {
        await using var context = db.CreateContext();
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = yearStatus,
            UnlockedUntil = unlockedUntil,
            UnlockReason = unlockedUntil is null ? null : "Test unlock",
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A", Status = classStatus };
        context.AddRange(year, group, classInstance);
        await context.SaveChangesAsync();
        return new Seeded(year.Id, classInstance.Id);
    }

    private static async Task<int> AddClassAsync(
        SqliteTestDatabase db, int yearId, string name, ClassInstanceStatus status = ClassInstanceStatus.Active)
    {
        await using var context = db.CreateContext();
        var group = new ClassGroup { CohortLabel = $"Cohort {name}", FoundedInSchoolYearId = yearId };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYearId = yearId, Name = name, Status = status };
        context.AddRange(group, classInstance);
        await context.SaveChangesAsync();
        return classInstance.Id;
    }

    private static async Task<int> AddYearAsync(SqliteTestDatabase db, string label, SchoolYearStatus status)
    {
        await using var context = db.CreateContext();
        var year = new SchoolYear { Label = label, StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31), Status = status };
        context.Add(year);
        await context.SaveChangesAsync();
        return year.Id;
    }

    private static async Task<int> AddSubjectAsync(SqliteTestDatabase db, string name, params Template[] templates)
    {
        await using var context = db.CreateContext();
        var subject = new Subject { Name = name, ShortCode = name[..2].ToUpperInvariant() };
        foreach (var template in templates)
        {
            subject.BucketTemplates.Add(new BucketTemplate
            {
                Name = template.Name,
                Weight = template.Weight,
                SortOrder = template.SortOrder,
                ArchivedOn = template.Archived ? new DateTime(2025, 1, 1) : null,
            });
        }

        context.Add(subject);
        await context.SaveChangesAsync();
        return subject.Id;
    }

    private static async Task<int> AddInstanceAsync(
        SqliteTestDatabase db, int classId, int subjectId, DateTime? unassignedOn = null, params Template[] buckets)
    {
        await using var context = db.CreateContext();
        var subjectInstance = new SubjectInstance { ClassInstanceId = classId, SubjectId = subjectId, UnassignedOn = unassignedOn };
        foreach (var bucket in buckets)
        {
            subjectInstance.GradeBuckets.Add(new GradeBucket { Name = bucket.Name, Weight = bucket.Weight, SortOrder = bucket.SortOrder });
        }

        context.Add(subjectInstance);
        await context.SaveChangesAsync();
        return subjectInstance.Id;
    }

    private static async Task<Counts> CountAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        return new Counts(
            await context.SubjectInstances.CountAsync(),
            await context.GradeBuckets.CountAsync(),
            await context.BucketTemplates.CountAsync(),
            await context.AuditEntries.CountAsync());
    }

    private static async Task<List<SubjectInstance>> LoadInstancesAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        return await context.SubjectInstances.AsNoTracking().Include(si => si.GradeBuckets).OrderBy(si => si.Id).ToListAsync();
    }

    private static async Task<SubjectInstance> LoadInstanceAsync(SqliteTestDatabase db, int id)
    {
        await using var context = db.CreateContext();
        return await context.SubjectInstances.AsNoTracking().Include(si => si.GradeBuckets).SingleAsync(si => si.Id == id);
    }

    /// <summary>Adds one kind of grade record to the seeded subject instance: grade, voided grade, assessment, voided assessment or final grade.</summary>
    private static async Task AddGradeRecordAsync(SqliteTestDatabase db, GradeSheetSeed seed, string kind)
    {
        var studentId = await seed.AddStudentAsync("Student", "1");
        switch (kind)
        {
            case "Grade":
                await seed.AddGradeAsync(studentId, 2.0m, Day);
                break;
            case "VoidedGrade":
                await seed.AddGradeAsync(studentId, 2.0m, Day, voidedOn: Now);
                break;
            case "Assessment":
                await seed.AddAssessmentAsync("Test one", Day);
                break;
            case "VoidedAssessment":
                await seed.AddAssessmentAsync("Test one", Day, voidedOn: Now);
                break;
            case "FinalGrade":
            case "ClearedFinalGrade":
                await using (var context = db.CreateContext())
                {
                    context.Add(new FinalGrade
                    {
                        SubjectInstanceId = seed.SubjectInstanceId,
                        StudentId = studentId,
                        OverrideValue = kind == "FinalGrade" ? 2m : null,
                    });
                    await context.SaveChangesAsync();
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    // AssignSubjectsAsync: allowed

    [Fact]
    public async Task AssignSubjectsAsync_CopiesActiveTemplatesInSortOrder_AsBuckets()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(
            db, "Subject A", new Template("Oral", 20m, 3), new Template("Old", 50m, 2, Archived: true), new Template("Written", 80m, 1));

        var assigned = await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName);

        var instance = await LoadInstanceAsync(db, Assert.Single(assigned).Id);
        Assert.Null(instance.UnassignedOn);
        Assert.Equal(seeded.ClassId, instance.ClassInstanceId);
        var buckets = instance.GradeBuckets.OrderBy(b => b.Id).ToList();
        Assert.Equal(["Written", "Oral"], buckets.Select(b => b.Name));
        Assert.Equal([80m, 20m], buckets.Select(b => b.Weight));
        Assert.Equal([1, 3], buckets.Select(b => b.SortOrder));
    }

    [Fact]
    public async Task AssignSubjectsAsync_AddsDefaultTemplateAndBucket_ForSubjectWithoutTemplates()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");

        var assigned = await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName);

        await using var verify = db.CreateContext();
        var template = await verify.BucketTemplates.AsNoTracking().SingleAsync();
        Assert.Equal(subjectId, template.SubjectId);
        Assert.Equal(DefaultName, template.Name);
        Assert.Equal(100m, template.Weight);
        Assert.Equal(1, template.SortOrder);
        Assert.Null(template.ArchivedOn);
        var bucket = await verify.GradeBuckets.AsNoTracking().SingleAsync();
        Assert.Equal(assigned[0].Id, bucket.SubjectInstanceId);
        Assert.Equal(DefaultName, bucket.Name);
        Assert.Equal(100m, bucket.Weight);
        Assert.Equal(1, bucket.SortOrder);
    }

    [Fact]
    public async Task AssignSubjectsAsync_AddsDefaultTemplateAfterTheArchivedOnes_ForSubjectWithOnlyArchivedTemplates()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A", new Template("Old", 100m, 4, Archived: true));

        await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName);

        await using var verify = db.CreateContext();
        var added = await verify.BucketTemplates.AsNoTracking().SingleAsync(t => t.ArchivedOn == null);
        Assert.Equal(DefaultName, added.Name);
        Assert.Equal(5, added.SortOrder);
        var bucket = await verify.GradeBuckets.AsNoTracking().SingleAsync();
        Assert.Equal(DefaultName, bucket.Name);
        Assert.Equal(5, bucket.SortOrder);
    }

    [Fact]
    public async Task AssignSubjectsAsync_TrimsTheDefaultTemplateName()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");

        await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], "  Overall  ");

        await using var verify = db.CreateContext();
        Assert.Equal(DefaultName, (await verify.BucketTemplates.AsNoTracking().SingleAsync()).Name);
    }

    [Fact]
    public async Task AssignSubjectsAsync_LeavesTemplatesUnchanged_ForSubjectWithTemplates()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A", new Template("Written", 100m, 1));

        await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName);

        await using var verify = db.CreateContext();
        var template = await verify.BucketTemplates.AsNoTracking().SingleAsync();
        Assert.Equal("Written", template.Name);
        Assert.Equal(100m, template.Weight);
        Assert.Equal(1, template.SortOrder);
    }

    [Fact]
    public async Task AssignSubjectsAsync_AssignsSeveralSubjects_InOneCall()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var first = await AddSubjectAsync(db, "Subject A", new Template("Written", 100m, 1));
        var second = await AddSubjectAsync(db, "Subject B");

        var assigned = await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [second, first], DefaultName);

        Assert.Equal([second, first], assigned.Select(si => si.SubjectId));
        var instances = await LoadInstancesAsync(db);
        Assert.Equal(2, instances.Count);
        Assert.All(instances, si => Assert.Single(si.GradeBuckets));
    }

    // AssignSubjectsAsync: rejected

    [Theory]
    [InlineData(SchoolYearStatus.Planned)]
    [InlineData(SchoolYearStatus.Closed)]
    public async Task AssignSubjectsAsync_Throws_ForClassInANonActiveYear(SchoolYearStatus yearStatus)
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db, yearStatus);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Throws_AndWritesNoAuditEntry_ForClosedButUnlockedYear()
    {
        var clock = new FixedClock(Now);
        using var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(clock));
        var seeded = await SeedAsync(db, SchoolYearStatus.Closed, unlockedUntil: Now.AddDays(1));
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName));

        var after = await CountAsync(db);
        Assert.Equal(before, after);
        Assert.Equal(0, after.Audits);
    }

    [Theory]
    [InlineData(ClassInstanceStatus.RolledForward)]
    [InlineData(ClassInstanceStatus.Archived)]
    public async Task AssignSubjectsAsync_Throws_ForAClassThatIsNotActive(ClassInstanceStatus classStatus)
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db, classStatus: classStatus);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Throws_ForUnknownClass()
    {
        using var db = new SqliteTestDatabase();
        await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(9999, [subjectId], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Throws_AndAssignsNothing_ForUnknownSubject()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId, 9999], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Throws_ForEmptySubjectList()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Throws_ForDuplicateSubjectIds()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId, subjectId], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AssignSubjectsAsync_Throws_ForEmptyDefaultTemplateName(string name)
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], name));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Throws_ForTooLongDefaultTemplateName()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], new string('x', BucketTemplateLayout.MaxNameLength + 1)));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Accepts_DefaultTemplateNameOfMaximumLength()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");

        await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], new string('x', BucketTemplateLayout.MaxNameLength));

        Assert.Single(await LoadInstancesAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_Throws_AndKeepsOneRow_WhenSubjectIsAlreadyAssigned()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A", new Template("Written", 100m, 1));
        var other = await AddSubjectAsync(db, "Subject B");
        await AddInstanceAsync(db, seeded.ClassId, subjectId, null, new Template("Written", 100m, 1));
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectsAsync(seeded.ClassId, [other, subjectId], DefaultName));

        Assert.Equal(before, await CountAsync(db));
        Assert.Single(await LoadInstancesAsync(db));
    }

    // AssignSubjectsAsync: restore

    [Fact]
    public async Task AssignSubjectsAsync_RestoresTheSameRow_KeepingBucketsAndParticipations()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A", new Template("Template bucket", 100m, 1));
        var instanceId = await AddInstanceAsync(db, seeded.ClassId, subjectId, Now.AddDays(-1), new Template("Kept bucket", 60m, 7));
        await using (var context = db.CreateContext())
        {
            var student = new Student { FirstName = "Student", LastName = "1" };
            context.Add(new SubjectParticipation { SubjectInstanceId = instanceId, Student = student, Mode = ParticipationMode.Exempt });
            await context.SaveChangesAsync();
        }

        var assigned = await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName);

        Assert.Equal(instanceId, Assert.Single(assigned).Id);
        var instance = await LoadInstanceAsync(db, instanceId);
        Assert.Null(instance.UnassignedOn);
        var bucket = Assert.Single(instance.GradeBuckets);
        Assert.Equal("Kept bucket", bucket.Name);
        Assert.Equal(60m, bucket.Weight);
        Assert.Equal(7, bucket.SortOrder);
        await using var verify = db.CreateContext();
        Assert.Equal(1, await verify.SubjectParticipations.CountAsync(p => p.SubjectInstanceId == instanceId));
        Assert.Single(await LoadInstancesAsync(db));
    }

    [Fact]
    public async Task AssignSubjectsAsync_GivesBuckets_ToARestoredInstanceWithoutBuckets()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A", new Template("Written", 100m, 1));
        var instanceId = await AddInstanceAsync(db, seeded.ClassId, subjectId, Now.AddDays(-1));

        await CreateService(db).AssignSubjectsAsync(seeded.ClassId, [subjectId], DefaultName);

        var instance = await LoadInstanceAsync(db, instanceId);
        Assert.Null(instance.UnassignedOn);
        Assert.Equal("Written", Assert.Single(instance.GradeBuckets).Name);
    }

    // AssignSubjectToClassesAsync

    [Fact]
    public async Task AssignSubjectToClassesAsync_AssignsTheSubjectToEveryClass()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var secondClass = await AddClassAsync(db, seeded.YearId, "5B");
        var subjectId = await AddSubjectAsync(db, "Subject A", new Template("Written", 100m, 1));

        var assigned = await CreateService(db).AssignSubjectToClassesAsync(subjectId, [secondClass, seeded.ClassId], DefaultName);

        Assert.Equal([secondClass, seeded.ClassId], assigned.Select(si => si.ClassInstanceId));
        var instances = await LoadInstancesAsync(db);
        Assert.Equal(2, instances.Count);
        Assert.All(instances, si => Assert.Equal("Written", Assert.Single(si.GradeBuckets).Name));
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_AddsTheDefaultTemplateOnce_ForManyClasses()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var secondClass = await AddClassAsync(db, seeded.YearId, "5B");
        var thirdClass = await AddClassAsync(db, seeded.YearId, "5C");
        var subjectId = await AddSubjectAsync(db, "Subject A");

        await CreateService(db).AssignSubjectToClassesAsync(subjectId, [seeded.ClassId, secondClass, thirdClass], DefaultName);

        var counts = await CountAsync(db);
        Assert.Equal(1, counts.Templates);
        Assert.Equal(3, counts.SubjectInstances);
        Assert.Equal(3, counts.Buckets);
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_MixesCreatingAndRestoring()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var secondClass = await AddClassAsync(db, seeded.YearId, "5B");
        var subjectId = await AddSubjectAsync(db, "Subject A", new Template("Written", 100m, 1));
        var restoredId = await AddInstanceAsync(db, seeded.ClassId, subjectId, Now.AddDays(-1), new Template("Kept bucket", 100m, 1));

        var assigned = await CreateService(db).AssignSubjectToClassesAsync(subjectId, [seeded.ClassId, secondClass], DefaultName);

        Assert.Equal(restoredId, assigned[0].Id);
        Assert.NotEqual(restoredId, assigned[1].Id);
        var instances = await LoadInstancesAsync(db);
        Assert.Equal(2, instances.Count);
        Assert.All(instances, si => Assert.Null(si.UnassignedOn));
        Assert.Equal("Kept bucket", Assert.Single(instances[0].GradeBuckets).Name);
        Assert.Equal("Written", Assert.Single(instances[1].GradeBuckets).Name);
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_WritesNothing_WhenOneClassAlreadyHasTheSubject()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var secondClass = await AddClassAsync(db, seeded.YearId, "5B");
        var subjectId = await AddSubjectAsync(db, "Subject A");
        await AddInstanceAsync(db, secondClass, subjectId, null, new Template("Written", 100m, 1));
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectToClassesAsync(subjectId, [seeded.ClassId, secondClass], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_WritesNothing_WhenOneClassIsInAPlannedYear()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var plannedYear = await AddYearAsync(db, "2026/27", SchoolYearStatus.Planned);
        var plannedClass = await AddClassAsync(db, plannedYear, "6A");
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectToClassesAsync(subjectId, [seeded.ClassId, plannedClass], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_RollsBackEverything_WhenTheSaveFailsAfterTheFirstWrite()
    {
        using var db = new SqliteTestDatabase(new ThrowAfterSaveInterceptor<GradeBucket>());
        var seeded = await SeedAsync(db);
        var secondClass = await AddClassAsync(db, seeded.YearId, "5B");
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(db).AssignSubjectToClassesAsync(subjectId, [seeded.ClassId, secondClass], DefaultName));

        var after = await CountAsync(db);
        Assert.Equal(before, after);
        Assert.Equal(0, after.SubjectInstances);
        Assert.Equal(0, after.Templates);
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_Throws_ForDuplicateClassIds()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectToClassesAsync(subjectId, [seeded.ClassId, seeded.ClassId], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_Throws_ForEmptyClassList()
    {
        using var db = new SqliteTestDatabase();
        await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectToClassesAsync(subjectId, [], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_Throws_ForUnknownSubject()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(db).AssignSubjectToClassesAsync(9999, [seeded.ClassId], DefaultName));

        Assert.Equal(before, await CountAsync(db));
    }

    // UnassignSubjectAsync

    [Fact]
    public async Task UnassignSubjectAsync_SetsUnassignedOnToNow_KeepingBucketsAndParticipations()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var studentId = await seed.AddStudentAsync("Student", "1");
        await seed.AddExemptionAsync(studentId);

        await CreateService(db).UnassignSubjectAsync(seed.SubjectInstanceId);

        var instance = await LoadInstanceAsync(db, seed.SubjectInstanceId);
        Assert.Equal(Now, instance.UnassignedOn);
        Assert.Single(instance.GradeBuckets);
        await using var verify = db.CreateContext();
        Assert.Equal(1, await verify.SubjectParticipations.CountAsync(p => p.SubjectInstanceId == seed.SubjectInstanceId));
    }

    [Theory]
    [InlineData("Grade")]
    [InlineData("VoidedGrade")]
    [InlineData("Assessment")]
    [InlineData("VoidedAssessment")]
    [InlineData("FinalGrade")]
    [InlineData("ClearedFinalGrade")]
    public async Task UnassignSubjectAsync_Throws_WhenTheInstanceHasGradeRecords(string kind)
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        await AddGradeRecordAsync(db, seed, kind);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).UnassignSubjectAsync(seed.SubjectInstanceId));

        Assert.Null((await LoadInstanceAsync(db, seed.SubjectInstanceId)).UnassignedOn);
    }

    [Fact]
    public async Task UnassignSubjectAsync_Throws_ForUnknownSubjectInstance()
    {
        using var db = new SqliteTestDatabase();
        await GradeSheetSeed.CreateAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).UnassignSubjectAsync(9999));
    }

    [Fact]
    public async Task UnassignSubjectAsync_Throws_AndKeepsTheFirstDate_WhenAlreadyUnassigned()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var firstDate = Now.AddDays(-5);
        await seed.MarkUnassignedAsync(firstDate);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).UnassignSubjectAsync(seed.SubjectInstanceId));

        Assert.Equal(firstDate, (await LoadInstanceAsync(db, seed.SubjectInstanceId)).UnassignedOn);
    }

    [Theory]
    [InlineData(ClassInstanceStatus.RolledForward)]
    [InlineData(ClassInstanceStatus.Archived)]
    public async Task UnassignSubjectAsync_Throws_WhenTheClassIsNotActive(ClassInstanceStatus classStatus)
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        await using (var context = db.CreateContext())
        {
            (await context.ClassInstances.SingleAsync()).Status = classStatus;
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).UnassignSubjectAsync(seed.SubjectInstanceId));

        Assert.Null((await LoadInstanceAsync(db, seed.SubjectInstanceId)).UnassignedOn);
    }

    [Theory]
    [InlineData(SchoolYearStatus.Planned)]
    [InlineData(SchoolYearStatus.Closed)]
    public async Task UnassignSubjectAsync_Throws_WhenTheYearIsNotActive(SchoolYearStatus yearStatus)
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        await seed.SetYearStatusAsync(yearStatus);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).UnassignSubjectAsync(seed.SubjectInstanceId));

        Assert.Null((await LoadInstanceAsync(db, seed.SubjectInstanceId)).UnassignedOn);
    }

    // GetClassSubjectsAsync

    [Fact]
    public async Task GetClassSubjectsAsync_HidesUnassignedInstances_AndListsThemAsAssignable()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var assignedSubject = await AddSubjectAsync(db, "Subject A");
        var unassignedSubject = await AddSubjectAsync(db, "Subject B");
        var assignedId = await AddInstanceAsync(db, seeded.ClassId, assignedSubject);
        await AddInstanceAsync(db, seeded.ClassId, unassignedSubject, Now.AddDays(-1));

        var overview = await CreateService(db).GetClassSubjectsAsync(seeded.ClassId);

        Assert.Equal(seeded.ClassId, overview.ClassInstanceId);
        var row = Assert.Single(overview.Assigned);
        Assert.Equal(assignedId, row.SubjectInstanceId);
        Assert.Equal(assignedSubject, row.SubjectId);
        Assert.Equal("Subject A", row.SubjectName);
        Assert.Equal([unassignedSubject], overview.Assignable.Select(s => s.SubjectId));
    }

    [Fact]
    public async Task GetClassSubjectsAsync_ListsNeverAssignedSubjects_AsAssignableWithNameAndShortCode()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Subject A");

        var overview = await CreateService(db).GetClassSubjectsAsync(seeded.ClassId);

        Assert.Empty(overview.Assigned);
        var assignable = Assert.Single(overview.Assignable);
        Assert.Equal(subjectId, assignable.SubjectId);
        Assert.Equal("Subject A", assignable.Name);
        Assert.Equal("SU", assignable.ShortCode);
    }

    [Fact]
    public async Task GetClassSubjectsAsync_ListsSubjectsAssignedToAnotherClass_AsAssignable()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var otherClass = await AddClassAsync(db, seeded.YearId, "5B");
        var subjectId = await AddSubjectAsync(db, "Subject A");
        await AddInstanceAsync(db, otherClass, subjectId);

        var overview = await CreateService(db).GetClassSubjectsAsync(seeded.ClassId);

        Assert.Empty(overview.Assigned);
        Assert.Equal([subjectId], overview.Assignable.Select(s => s.SubjectId));
    }

    [Fact]
    public async Task GetClassSubjectsAsync_AllowsUnassigning_WhileTheInstanceIsUngraded()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);

        var overview = await CreateService(db).GetClassSubjectsAsync(seed.ClassInstanceId);

        Assert.True(overview.CanChangeSubjects);
        Assert.True(Assert.Single(overview.Assigned).CanUnassign);
    }

    [Theory]
    [InlineData("Grade")]
    [InlineData("VoidedGrade")]
    [InlineData("Assessment")]
    [InlineData("VoidedAssessment")]
    [InlineData("FinalGrade")]
    [InlineData("ClearedFinalGrade")]
    public async Task GetClassSubjectsAsync_ForbidsUnassigning_WhenTheInstanceHasGradeRecords(string kind)
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        await AddGradeRecordAsync(db, seed, kind);

        var overview = await CreateService(db).GetClassSubjectsAsync(seed.ClassInstanceId);

        Assert.True(overview.CanChangeSubjects);
        Assert.False(Assert.Single(overview.Assigned).CanUnassign);
    }

    [Fact]
    public async Task GetClassSubjectsAsync_ForbidsUnassigningOnlyTheGradedInstance()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        await AddGradeRecordAsync(db, seed, "Grade");
        var otherSubject = await AddSubjectAsync(db, "Subject B");
        var otherId = await AddInstanceAsync(db, seed.ClassInstanceId, otherSubject);

        var overview = await CreateService(db).GetClassSubjectsAsync(seed.ClassInstanceId);

        Assert.True(overview.Assigned.Single(s => s.SubjectInstanceId == otherId).CanUnassign);
        Assert.False(overview.Assigned.Single(s => s.SubjectInstanceId == seed.SubjectInstanceId).CanUnassign);
    }

    [Theory]
    [InlineData(SchoolYearStatus.Planned, ClassInstanceStatus.Active)]
    [InlineData(SchoolYearStatus.Closed, ClassInstanceStatus.Active)]
    [InlineData(SchoolYearStatus.Active, ClassInstanceStatus.RolledForward)]
    [InlineData(SchoolYearStatus.Active, ClassInstanceStatus.Archived)]
    public async Task GetClassSubjectsAsync_ForbidsAnyChange_WhenTheClassOrYearIsNotActive(
        SchoolYearStatus yearStatus, ClassInstanceStatus classStatus)
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db, yearStatus, classStatus);
        var subjectId = await AddSubjectAsync(db, "Subject A");
        await AddInstanceAsync(db, seeded.ClassId, subjectId);

        var overview = await CreateService(db).GetClassSubjectsAsync(seeded.ClassId);

        Assert.False(overview.CanChangeSubjects);
        Assert.False(Assert.Single(overview.Assigned).CanUnassign);
    }

    [Fact]
    public async Task GetClassSubjectsAsync_OrdersBothListsByName()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var chemistry = await AddSubjectAsync(db, "Chemistry");
        var art = await AddSubjectAsync(db, "Art");
        var biology = await AddSubjectAsync(db, "Biology");
        var dance = await AddSubjectAsync(db, "Dance");
        var english = await AddSubjectAsync(db, "English");
        await AddInstanceAsync(db, seeded.ClassId, chemistry);
        await AddInstanceAsync(db, seeded.ClassId, art);
        await AddInstanceAsync(db, seeded.ClassId, biology);

        var overview = await CreateService(db).GetClassSubjectsAsync(seeded.ClassId);

        Assert.Equal(["Art", "Biology", "Chemistry"], overview.Assigned.Select(s => s.SubjectName));
        Assert.Equal(["Dance", "English"], overview.Assignable.Select(s => s.Name));
        Assert.Equal([dance, english], overview.Assignable.Select(s => s.SubjectId));
    }

    [Fact]
    public async Task GetClassSubjectsAsync_Throws_ForUnknownClass()
    {
        using var db = new SqliteTestDatabase();
        await SeedAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).GetClassSubjectsAsync(9999));
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_ListsActiveClassesOfTheActiveYear_InNameOrder()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var classB = await AddClassAsync(db, seeded.YearId, "5B");
        var classC = await AddClassAsync(db, seeded.YearId, "4C");
        var subjectId = await AddSubjectAsync(db, "Maths");

        var choices = await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.True(choices.HasActiveYear);
        Assert.Equal(["4C", "5A", "5B"], choices.Classes.Select(c => c.Name));
        Assert.Equal([classC, seeded.ClassId, classB], choices.Classes.Select(c => c.ClassInstanceId));
        Assert.All(choices.Classes, c => Assert.False(c.IsAssigned));
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_MarksOnlyTheClassWithAnAssignedInstance_AsAssigned()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var other = await AddClassAsync(db, seeded.YearId, "5B");
        var subjectId = await AddSubjectAsync(db, "Maths");
        await AddInstanceAsync(db, seeded.ClassId, subjectId);

        var choices = await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.True(choices.Classes.Single(c => c.ClassInstanceId == seeded.ClassId).IsAssigned);
        Assert.False(choices.Classes.Single(c => c.ClassInstanceId == other).IsAssigned);
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_DoesNotMarkAssigned_WhenOnlyAnotherSubjectIsAssigned()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var maths = await AddSubjectAsync(db, "Maths");
        var art = await AddSubjectAsync(db, "Art");
        await AddInstanceAsync(db, seeded.ClassId, art);

        var choices = await CreateService(db).GetClassesForSubjectAsync(maths);

        Assert.False(Assert.Single(choices.Classes).IsAssigned);
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_CountsAnUnassignedInstance_AsNotAssigned()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Maths");
        await AddInstanceAsync(db, seeded.ClassId, subjectId, unassignedOn: Now);

        var choices = await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.False(Assert.Single(choices.Classes).IsAssigned);
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_ShowsAssigned_AfterAssigningAgainFollowingAnUnassign()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Maths", new Template("Written", 100m, 0));
        var service = CreateService(db);
        var instances = await service.AssignSubjectToClassesAsync(subjectId, [seeded.ClassId], DefaultName);
        await service.UnassignSubjectAsync(instances[0].Id);
        Assert.False(Assert.Single((await service.GetClassesForSubjectAsync(subjectId)).Classes).IsAssigned);

        await service.AssignSubjectToClassesAsync(subjectId, [seeded.ClassId], DefaultName);

        Assert.True(Assert.Single((await service.GetClassesForSubjectAsync(subjectId)).Classes).IsAssigned);
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_LeavesOutArchivedClasses()
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        await AddClassAsync(db, seeded.YearId, "5B", ClassInstanceStatus.Archived);
        var subjectId = await AddSubjectAsync(db, "Maths");

        var choices = await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.Equal(seeded.ClassId, Assert.Single(choices.Classes).ClassInstanceId);
    }

    [Theory]
    [InlineData(SchoolYearStatus.Planned)]
    [InlineData(SchoolYearStatus.Closed)]
    public async Task GetClassesForSubjectAsync_LeavesOutClassesOfYearsThatAreNotActive(SchoolYearStatus otherStatus)
    {
        using var db = new SqliteTestDatabase();
        var seeded = await SeedAsync(db);
        var otherYear = await AddYearAsync(db, "2026/27", otherStatus);
        await AddClassAsync(db, otherYear, "6A");
        var subjectId = await AddSubjectAsync(db, "Maths");

        var choices = await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.True(choices.HasActiveYear);
        Assert.Equal(seeded.ClassId, Assert.Single(choices.Classes).ClassInstanceId);
    }

    [Theory]
    [InlineData(SchoolYearStatus.Planned)]
    [InlineData(SchoolYearStatus.Closed)]
    public async Task GetClassesForSubjectAsync_ReportsNoActiveYearAndNoClasses_WhenNoYearIsActive(SchoolYearStatus status)
    {
        using var db = new SqliteTestDatabase();
        await SeedAsync(db, yearStatus: status);
        var subjectId = await AddSubjectAsync(db, "Maths");

        var choices = await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.False(choices.HasActiveYear);
        Assert.Empty(choices.Classes);
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_ReportsNoClasses_WhenTheActiveYearHasNone()
    {
        using var db = new SqliteTestDatabase();
        await AddYearAsync(db, "2025/26", SchoolYearStatus.Active);
        var subjectId = await AddSubjectAsync(db, "Maths");

        var choices = await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.True(choices.HasActiveYear);
        Assert.Empty(choices.Classes);
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_Throws_ForUnknownSubject()
    {
        using var db = new SqliteTestDatabase();
        await SeedAsync(db);
        var before = await CountAsync(db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(db).GetClassesForSubjectAsync(9999));

        Assert.Equal(before, await CountAsync(db));
    }

    [Fact]
    public async Task GetClassesForSubjectAsync_ChangesNothing()
    {
        using var db = new SqliteTestDatabase();
        await SeedAsync(db);
        var subjectId = await AddSubjectAsync(db, "Maths", new Template("Written", 100m, 0));
        var before = await CountAsync(db);

        await CreateService(db).GetClassesForSubjectAsync(subjectId);

        Assert.Equal(before, await CountAsync(db));
    }
}
