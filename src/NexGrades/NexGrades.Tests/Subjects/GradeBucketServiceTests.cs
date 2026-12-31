using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

public class GradeBucketServiceTests
{
    private static readonly DateOnly Day = new(2025, 9, 15);

    private static readonly DateTime Now = new(2025, 10, 1, 10, 0, 0);

    private static readonly DateTime ClosedNow = new(2026, 8, 15, 10, 0, 0);

    private const string Reason = "Corrected a bucket weight";

    private sealed record Seeded(SqliteTestDatabase Db, GradeSheetSeed Seed, FixedClock Clock, int WrittenId, int OralId);

    private sealed record BucketRow(int Id, int SubjectInstanceId, string Name, decimal Weight, int SortOrder, DateTime? ArchivedOn);

    /// <summary>Seeds a year with one subject instance and two buckets: Written (60) and Oral (40).</summary>
    private static async Task<Seeded> SeedAsync(
        SchoolYearStatus status = SchoolYearStatus.Active, bool withInterceptor = false, DateTime? now = null)
    {
        var clock = new FixedClock(now ?? Now);
        var db = withInterceptor ? new SqliteTestDatabase(new ClosedYearAuditInterceptor(clock)) : new SqliteTestDatabase();
        try
        {
            var seed = await GradeSheetSeed.CreateAsync(db, status, bucketWeight: 60m);
            var oral = await seed.AddBucketAsync("Oral", 40m, sortOrder: 2);
            return new Seeded(db, seed, clock, seed.BucketId, oral);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static GradeBucketService CreateService(Seeded s) => new(s.Db.CreateContextFactory(), s.Clock);

    private static GradeBucketDraft Draft(int? id, string name, decimal weight, bool archived = false) => new(id, name, weight, archived);

    private static async Task<List<BucketRow>> LoadAllAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        return await context.GradeBuckets.AsNoTracking().OrderBy(b => b.Id)
            .Select(b => new BucketRow(b.Id, b.SubjectInstanceId, b.Name, b.Weight, b.SortOrder, b.ArchivedOn))
            .ToListAsync();
    }

    private static async Task<BucketRow> LoadAsync(SqliteTestDatabase db, int id) =>
        (await LoadAllAsync(db)).Single(b => b.Id == id);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateBucketsAsync_Throws_ForALayoutWithSubcategories(bool childArchived)
    {
        var s = await SeedAsync();
        using var db = s.Db;
        var child = await s.Seed.AddBucketAsync("Poem", 100m, sortOrder: 3, s.OralId);
        if (childArchived)
        {
            await ArchiveDirectlyAsync(db, child, Now);
        }

        var before = await LoadAllAsync(db);

        // The drafts are a valid flat layout, so only the stored parent stands against the save.
        var error = await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [
                Draft(s.WrittenId, "Written", childArchived ? 60m : 30m),
                Draft(s.OralId, "Oral", childArchived ? 40m : 30m),
                Draft(child, "Poem", 40m, childArchived),
            ]));

        Assert.Contains("this version cannot edit", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, await LoadAllAsync(db));
    }

    private static async Task ArchiveDirectlyAsync(SqliteTestDatabase db, int bucketId, DateTime on)
    {
        await using var context = db.CreateContext();
        (await context.GradeBuckets.FindAsync(bucketId))!.ArchivedOn = on;
        await context.SaveChangesAsync();
    }

    private static async Task AssertUnchangedAsync(Seeded s, List<BucketRow> before)
    {
        Assert.Equal(before, await LoadAllAsync(s.Db));
        await using var verify = s.Db.CreateContext();
        Assert.Empty(await verify.AuditEntries.ToListAsync());
    }

    // GetBucketsForEditAsync

    [Fact]
    public async Task GetBucketsForEditAsync_ReturnsActiveThenArchivedBuckets_InSortOrder()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var first = await s.Seed.AddBucketAsync("First", 0m, sortOrder: 0);
        var late = await s.Seed.AddBucketAsync("Late", 0m, sortOrder: 9);
        await ArchiveDirectlyAsync(s.Db, first, Now);
        await ArchiveDirectlyAsync(s.Db, s.WrittenId, Now);

        var result = await CreateService(s).GetBucketsForEditAsync(s.Seed.SubjectInstanceId);

        Assert.NotNull(result);
        Assert.Equal([s.OralId, late, first, s.WrittenId], [.. result.Buckets.Select(b => b.Id)]);
        Assert.Equal([false, false, true, true], [.. result.Buckets.Select(b => b.IsArchived)]);
        Assert.Equal("Testkunde", result.SubjectName);
        Assert.Equal("5A", result.ClassName);
        Assert.Equal("2025/26", result.SchoolYearLabel);
        Assert.Equal(s.Seed.YearId, result.SchoolYearId);
        Assert.Equal(s.Seed.ClassInstanceId, result.ClassInstanceId);
    }

    [Theory]
    [InlineData("grade")]
    [InlineData("voided grade")]
    [InlineData("assessment")]
    [InlineData("voided assessment")]
    public async Task GetBucketsForEditAsync_ReportsGradeRecords_ForBucketWithGradeOrAssessment(string kind)
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var student = await s.Seed.AddStudentAsync("Test", "Alpha");
        switch (kind)
        {
            case "grade":
                await s.Seed.AddGradeAsync(student, 2.0m, Day);
                break;
            case "voided grade":
                await s.Seed.AddGradeAsync(student, 2.0m, Day, voidedOn: Now);
                break;
            case "assessment":
                await s.Seed.AddAssessmentAsync("Test one", Day);
                break;
            default:
                await s.Seed.AddAssessmentAsync("Test one", Day, voidedOn: Now);
                break;
        }

        var result = await CreateService(s).GetBucketsForEditAsync(s.Seed.SubjectInstanceId);

        Assert.NotNull(result);
        Assert.True(result.Buckets.Single(b => b.Id == s.WrittenId).HasGradeRecords);
        Assert.False(result.Buckets.Single(b => b.Id == s.OralId).HasGradeRecords);
    }

    [Fact]
    public async Task GetBucketsForEditAsync_ReturnsNull_ForUnknownSubjectInstance()
    {
        var s = await SeedAsync();
        using var _ = s.Db;

        Assert.Null(await CreateService(s).GetBucketsForEditAsync(9999));
    }

    [Fact]
    public async Task GetBucketsForEditAsync_Throws_ForUnassignedSubjectInstance()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        await s.Seed.MarkUnassignedAsync(Now);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(s).GetBucketsForEditAsync(s.Seed.SubjectInstanceId));
    }

    [Fact]
    public async Task GetBucketsForEditAsync_ReturnsBuckets_InLockedClosedYear()
    {
        var s = await SeedAsync(withInterceptor: true);
        using var _ = s.Db;
        await s.Seed.SetYearStatusAsync(SchoolYearStatus.Closed);

        var result = await CreateService(s).GetBucketsForEditAsync(s.Seed.SubjectInstanceId);

        Assert.NotNull(result);
        Assert.Equal(2, result.Buckets.Count);
    }

    // UpdateBucketsAsync, allowed

    [Fact]
    public async Task UpdateBucketsAsync_RenamesReweightsAndReorders_StoredBuckets()
    {
        var s = await SeedAsync();
        using var _ = s.Db;

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.OralId, "  Spoken  ", 70m), Draft(s.WrittenId, "Exams", 30m)]);

        var oral = await LoadAsync(s.Db, s.OralId);
        var written = await LoadAsync(s.Db, s.WrittenId);
        Assert.Equal(("Spoken", 70m, 1), (oral.Name, oral.Weight, oral.SortOrder));
        Assert.Equal(("Exams", 30m, 2), (written.Name, written.Weight, written.SortOrder));
        Assert.Null(oral.ArchivedOn);
    }

    [Fact]
    public async Task UpdateBucketsAsync_AddsNewBucket_AtItsPosition()
    {
        var s = await SeedAsync();
        using var _ = s.Db;

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 50m), Draft(null, " Project ", 20m), Draft(s.OralId, "Oral", 30m)]);

        var all = await LoadAllAsync(s.Db);
        Assert.Equal(3, all.Count);
        var added = all.Single(b => b.Id != s.WrittenId && b.Id != s.OralId);
        Assert.Equal(("Project", 20m, 2, s.Seed.SubjectInstanceId), (added.Name, added.Weight, added.SortOrder, added.SubjectInstanceId));
        Assert.Null(added.ArchivedOn);
        Assert.Equal(3, (await LoadAsync(s.Db, s.OralId)).SortOrder);
    }

    [Fact]
    public async Task UpdateBucketsAsync_ArchivesBucketWithoutRecords_KeepingItsWeight()
    {
        var s = await SeedAsync();
        using var _ = s.Db;

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 100m), Draft(s.OralId, "Oral", 10m, archived: true)]);

        var oral = await LoadAsync(s.Db, s.OralId);
        Assert.Equal(Now, oral.ArchivedOn);
        Assert.Equal(40m, oral.Weight);
        Assert.Equal(100m, (await LoadAsync(s.Db, s.WrittenId)).Weight);
    }

    [Fact]
    public async Task UpdateBucketsAsync_KeepsArchivedOn_WhenAnArchivedBucketIsSavedAgain()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var service = CreateService(s);
        await service.UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 100m), Draft(s.OralId, "Oral", 40m, archived: true)]);
        s.Clock.Now = Now.AddDays(10);

        await service.UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 100m), Draft(s.OralId, "Oral", 40m, archived: true)]);

        Assert.Equal(Now, (await LoadAsync(s.Db, s.OralId)).ArchivedOn);
    }

    [Fact]
    public async Task UpdateBucketsAsync_RestoresArchivedBucket_WithTheDraftWeight()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        await ArchiveDirectlyAsync(s.Db, s.OralId, Now);

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 75m), Draft(s.OralId, "Oral", 25m)]);

        var oral = await LoadAsync(s.Db, s.OralId);
        Assert.Null(oral.ArchivedOn);
        Assert.Equal(25m, oral.Weight);
    }

    [Fact]
    public async Task UpdateBucketsAsync_AllowsNewBucketToReuseTheNameOfAnArchivedBucket()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        await ArchiveDirectlyAsync(s.Db, s.OralId, Now);

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 60m), Draft(s.OralId, "Oral", 40m, archived: true), Draft(null, "oral", 40m)]);

        var all = await LoadAllAsync(s.Db);
        Assert.Equal(2, all.Count(b => string.Equals(b.Name, "oral", StringComparison.OrdinalIgnoreCase)));
        Assert.Single(all, b => b.ArchivedOn is null && b.Name == "oral");
    }

    [Fact]
    public async Task UpdateBucketsAsync_RenamesAndReweightsBucketWithGrades()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var student = await s.Seed.AddStudentAsync("Test", "Alpha");
        var gradeId = await s.Seed.AddGradeAsync(student, 2.0m, Day);

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Exams", 80m), Draft(s.OralId, "Oral", 20m)]);

        var written = await LoadAsync(s.Db, s.WrittenId);
        Assert.Equal(("Exams", 80m), (written.Name, written.Weight));
        await using var verify = s.Db.CreateContext();
        var grade = await verify.Grades.AsNoTracking().SingleAsync(g => g.Id == gradeId);
        Assert.Equal((s.WrittenId, 2.0m), (grade.GradeBucketId, grade.Value));
    }

    [Fact]
    public async Task UpdateBucketsAsync_LeavesBucketTemplatesUnchanged()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        int subjectId;
        await using (var context = s.Db.CreateContext())
        {
            subjectId = (await context.SubjectInstances.AsNoTracking().SingleAsync()).SubjectId;
            context.Add(new BucketTemplate { SubjectId = subjectId, Name = "Written", Weight = 60m, SortOrder = 1 });
            context.Add(new BucketTemplate { SubjectId = subjectId, Name = "Oral", Weight = 40m, SortOrder = 2 });
            await context.SaveChangesAsync();
        }

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Exams", 90m), Draft(s.OralId, "Spoken", 10m)]);

        await using var verify = s.Db.CreateContext();
        var templates = await verify.BucketTemplates.AsNoTracking().OrderBy(t => t.SortOrder).ToListAsync();
        Assert.Equal([("Written", 60m, (DateTime?)null), ("Oral", 40m, null)], templates.Select(t => (t.Name, t.Weight, t.ArchivedOn)));
    }

    [Fact]
    public async Task GetGradeSheetAsync_UsesTheNewSnapshotWeights_AfterUpdateBucketsAsync()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var student = await s.Seed.AddStudentAsync("Test", "Alpha");
        await s.Seed.AddGradeAsync(student, 1.0m, Day);
        await s.Seed.AddGradeAsync(student, 4.0m, Day, bucketId: s.OralId);
        var sheets = new GradeSheetService(s.Db.CreateContextFactory(), s.Clock);
        // 1.0 * 0.6 + 4.0 * 0.4 = 2.2
        Assert.Equal(2.2m, await SubjectAverageAsync(sheets, s, student));

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 80m), Draft(s.OralId, "Oral", 20m)]);

        // 1.0 * 0.8 + 4.0 * 0.2 = 1.6
        Assert.Equal(1.6m, await SubjectAverageAsync(sheets, s, student));
    }

    private static async Task<decimal?> SubjectAverageAsync(GradeSheetService sheets, Seeded s, int studentId) =>
        (await sheets.GetGradeSheetAsync(s.Seed.SubjectInstanceId)).Students.Single(r => r.StudentId == studentId).SubjectAverage;

    [Fact]
    public async Task UpdateBucketsAsync_Succeeds_InPlannedYear()
    {
        var s = await SeedAsync(SchoolYearStatus.Planned, withInterceptor: true);
        using var _ = s.Db;

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 50m), Draft(s.OralId, "Oral", 50m)]);

        Assert.Equal(50m, (await LoadAsync(s.Db, s.OralId)).Weight);
    }

    [Fact]
    public async Task UpdateBucketsAsync_WritesAuditEntriesWithUnlockReason_InUnlockedClosedYear()
    {
        var s = await SeedAsync(withInterceptor: true, now: ClosedNow);
        using var _ = s.Db;
        await s.Seed.SetYearStatusAsync(SchoolYearStatus.Closed, ClosedNow.AddDays(1), Reason);

        await CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 50m), Draft(s.OralId, "Oral", 30m), Draft(null, "Project", 20m)]);

        await using var verify = s.Db.CreateContext();
        var entries = await verify.AuditEntries.AsNoTracking().Where(a => a.EntityType == nameof(GradeBucket)).ToListAsync();
        Assert.All(entries, e => Assert.Equal(Reason, e.Reason));
        Assert.Contains(entries, e => e.Field == nameof(GradeBucket.Weight) && e.EntityId == s.WrittenId);
        Assert.Contains(entries, e => e.Field == "<created>");
        Assert.Equal(20m, (await LoadAllAsync(s.Db)).Single(b => b.Name == "Project").Weight);
    }

    // UpdateBucketsAsync, rejected

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ForUnknownSubjectInstance()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(s).UpdateBucketsAsync(9999, [Draft(null, "Only", 100m)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ForUnassignedSubjectInstance()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        await s.Seed.MarkUnassignedAsync(Now);
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId, [Draft(s.WrittenId, "Written", 100m), Draft(s.OralId, "Oral", 40m, archived: true)]));

        await AssertUnchangedAsync(s, before);
    }

    [Theory]
    [InlineData("grade")]
    [InlineData("voided grade")]
    [InlineData("assessment")]
    [InlineData("voided assessment")]
    public async Task UpdateBucketsAsync_Throws_WhenArchivingBucketWithGradeOrAssessment(string kind)
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var student = await s.Seed.AddStudentAsync("Test", "Alpha");
        switch (kind)
        {
            case "grade":
                await s.Seed.AddGradeAsync(student, 2.0m, Day, bucketId: s.OralId);
                break;
            case "voided grade":
                await s.Seed.AddGradeAsync(student, 2.0m, Day, bucketId: s.OralId, voidedOn: Now);
                break;
            case "assessment":
                await s.Seed.AddAssessmentAsync("Test one", Day, s.OralId);
                break;
            default:
                await s.Seed.AddAssessmentAsync("Test one", Day, s.OralId, voidedOn: Now);
                break;
        }

        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId, [Draft(s.WrittenId, "Written", 100m), Draft(s.OralId, "Oral", 40m, archived: true)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ForDuplicateActiveNames()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId, [Draft(s.WrittenId, "Same", 60m), Draft(s.OralId, " same ", 40m)]));

        await AssertUnchangedAsync(s, before);
    }

    [Theory]
    [InlineData("", 60, 40)]
    [InlineData("Written", 0, 100)]
    [InlineData("Written", 101, -1)]
    [InlineData("Written", 60.5, 39.5)]
    [InlineData("Written", 60, 30)]
    public async Task UpdateBucketsAsync_Throws_ForInvalidLayout(string firstName, decimal firstWeight, decimal secondWeight)
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId, [Draft(s.WrittenId, firstName, firstWeight), Draft(s.OralId, "Oral", secondWeight)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_WhenNoBucketStaysActive()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 60m, archived: true), Draft(s.OralId, "Oral", 40m, archived: true)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_WhenAStoredBucketIsMissingFromTheList()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(s).UpdateBucketsAsync(s.Seed.SubjectInstanceId, [Draft(s.WrittenId, "Written", 100m)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ForBucketOfAnotherSubjectInstance()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        int foreignId;
        await using (var context = s.Db.CreateContext())
        {
            var classInstance = await context.ClassInstances.SingleAsync();
            var subject = new Subject { Name = "Other", ShortCode = "OT" };
            var other = new SubjectInstance { ClassInstanceId = classInstance.Id, Subject = subject };
            var foreign = new GradeBucket { SubjectInstance = other, Name = "Foreign", Weight = 100m, SortOrder = 1 };
            context.AddRange(subject, other, foreign);
            await context.SaveChangesAsync();
            foreignId = foreign.Id;
        }

        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 60m), Draft(s.OralId, "Oral", 20m), Draft(foreignId, "Taken", 20m)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_WhenABucketIdIsListedTwice()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 60m), Draft(s.OralId, "Oral", 20m), Draft(s.OralId, "Oral two", 20m)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ForNewDraftThatIsArchived()
    {
        var s = await SeedAsync();
        using var _ = s.Db;
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<InvariantViolationException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId,
            [Draft(s.WrittenId, "Written", 60m), Draft(s.OralId, "Oral", 40m), Draft(null, "Gone", 10m, archived: true)]));

        await AssertUnchangedAsync(s, before);
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ClosedYearException_InLockedClosedYear()
    {
        var s = await SeedAsync(withInterceptor: true, now: ClosedNow);
        using var _ = s.Db;
        await s.Seed.SetYearStatusAsync(SchoolYearStatus.Closed);
        var before = await LoadAllAsync(s.Db);

        await Assert.ThrowsAsync<ClosedYearException>(() => CreateService(s).UpdateBucketsAsync(
            s.Seed.SubjectInstanceId, [Draft(s.WrittenId, "Written", 50m), Draft(s.OralId, "Oral", 50m)]));

        await AssertUnchangedAsync(s, before);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("weight")]
    [InlineData("tooLong")]
    [InlineData("archivedWithRecords")]
    [InlineData("missing")]
    public async Task UpdateBucketsAsync_ThrowsMessageWithoutTheBucketName_ForRejectedLayout(string scenario)
    {
        const string Secret = "Zebra";
        var s = await SeedAsync();
        using var _ = s.Db;
        await using (var context = s.Db.CreateContext())
        {
            (await context.GradeBuckets.FindAsync(s.OralId))!.Name = Secret;
            await context.SaveChangesAsync();
        }

        var student = await s.Seed.AddStudentAsync("Test", "Alpha");
        await s.Seed.AddGradeAsync(student, 2.0m, Day, bucketId: s.OralId);
        var longName = Secret + new string('x', 60);
        IReadOnlyList<GradeBucketDraft> layout = scenario switch
        {
            "duplicate" => [Draft(s.WrittenId, "zebra", 60m), Draft(s.OralId, Secret, 40m)],
            "weight" => [Draft(s.WrittenId, "Written", 60m), Draft(s.OralId, Secret, 30m)],
            "tooLong" => [Draft(s.WrittenId, "Written", 60m), Draft(s.OralId, longName, 40m)],
            "archivedWithRecords" => [Draft(s.WrittenId, "Written", 100m), Draft(s.OralId, Secret, 40m, archived: true)],
            _ => [Draft(s.OralId, Secret, 100m)],
        };

        var ex = await Assert.ThrowsAsync<InvariantViolationException>(
            () => CreateService(s).UpdateBucketsAsync(s.Seed.SubjectInstanceId, layout));

        Assert.DoesNotContain(Secret, ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
