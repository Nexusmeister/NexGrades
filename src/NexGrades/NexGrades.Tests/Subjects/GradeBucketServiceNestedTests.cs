using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Export;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Grading;
using NexGrades.Domain.SchoolYears;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

/// <summary>Editing the subcategories of a class through <see cref="GradeBucketService"/>.</summary>
public class GradeBucketServiceNestedTests
{
    private static readonly DateOnly Day = new(2025, 9, 15);

    private static readonly DateTime Now = new(2025, 10, 1, 10, 0, 0);

    private static readonly DateTime Earlier = new(2025, 9, 20, 8, 0, 0);

    private static readonly DateTime ClosedNow = new(2026, 8, 15, 10, 0, 0);

    private static GradeBucketService Service(SqliteTestDatabase db, DateTime? now = null) =>
        new(db.CreateContextFactory(), new FixedClock(now ?? Now));

    private static GradeSheetService Sheets(SqliteTestDatabase db) => new(db.CreateContextFactory(), new FixedClock(Now));

    private static GradeBucketDraft Active(int? id, string name, decimal weight, params GradeBucketDraft[] children) =>
        new(id, name, weight, IsArchived: false, children);

    private static GradeBucketDraft Archived(int id, string name, decimal weight, params GradeBucketDraft[] children) =>
        new(id, name, weight, IsArchived: true, children);

    /// <summary>The stored tree of <see cref="NestedGradeSeed"/> as drafts, with the given children of "Oral" and weight of "Written".</summary>
    private static GradeBucketDraft[] Layout(NestedGradeSeed seed, params GradeBucketDraft[] oralChildren) =>
        [Active(seed.Oral, "Oral", 30m, oralChildren), Active(seed.Written, "Written", 70m)];

    private static GradeBucketDraft Lessons(NestedGradeSeed seed) =>
        Active(seed.Lessons, "Lessons", 60m, Active(seed.Tasks, "Tasks", 50m), Active(seed.Talk, "Talk", 50m));

    private static async Task<List<GradeBucket>> LoadAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        return await context.GradeBuckets.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();
    }

    /// <summary>Every stored value of every bucket and the number of audit entries, to show that a refused save wrote nothing.</summary>
    private static async Task<List<string>> DumpAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        var audits = await context.AuditEntries.CountAsync();
        return
        [
            .. (await LoadAsync(db)).Select(b => string.Create(
                CultureInfo.InvariantCulture, $"{b.Id}|{b.ParentId}|{b.Name}|{b.Weight}|{b.SortOrder}|{b.ArchivedOn:O}")),
            $"audits {audits}",
        ];
    }

    private static async Task AssertRefusedAsync(
        SqliteTestDatabase db, NestedGradeSeed seed, IReadOnlyList<GradeBucketDraft> layout, string message)
    {
        var before = await DumpAsync(db);

        var error = await Assert.ThrowsAsync<InvariantViolationException>(
            () => Service(db).UpdateBucketsAsync(seed.Sheet.SubjectInstanceId, layout));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        Assert.Equal(before, await DumpAsync(db));
    }

    private static async Task AddRecordAsync(GradeSheetSeed seed, int bucketId, string kind)
    {
        var voidedOn = kind.StartsWith("voided", StringComparison.Ordinal) ? Now : (DateTime?)null;
        if (kind.EndsWith("grade", StringComparison.Ordinal))
        {
            await seed.AddGradeAsync(await seed.AddStudentAsync("Test", "Alpha"), 2m, Day, bucketId: bucketId, voidedOn: voidedOn);
        }
        else
        {
            await seed.AddAssessmentAsync("Test one", Day, bucketId, voidedOn);
        }
    }

    // Storing a tree

    [Fact]
    public async Task UpdateBucketsAsync_StoresATreeOfThreeLevels_FromAFlatLayout()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);

        await Service(db).UpdateBucketsAsync(
            seed.SubjectInstanceId,
            [
                Active(null, " Oral ", 30m, Active(null, "Poem", 40m), Active(null, "Lessons", 60m, Active(null, "Talk", 100m))),
                Active(seed.BucketId, "Written", 70m),
            ]);

        var stored = await LoadAsync(db);
        Assert.Equal(["Oral", "Poem", "Lessons", "Talk", "Written"], [.. stored.Select(b => b.Name)]);
        Assert.Equal([1, 2, 3, 4, 5], [.. stored.Select(b => b.SortOrder)]);
        Assert.Equal([null, stored[0].Id, stored[0].Id, stored[2].Id, null], [.. stored.Select(b => b.ParentId)]);
        Assert.Equal(seed.BucketId, stored[4].Id);
        Assert.All(stored, b => Assert.Equal(seed.SubjectInstanceId, b.SubjectInstanceId));
    }

    [Fact]
    public async Task UpdateBucketsAsync_AllowsAParentAndItsChildToChangePlaces()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);

        await Service(db).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            [
                Active(seed.Lessons, "Lessons", 30m, Active(seed.Oral, "Oral", 100m, Active(seed.Poem, "Poem", 100m))),
                Active(seed.Written, "Written", 70m, Active(seed.Tasks, "Tasks", 50m), Active(seed.Talk, "Talk", 50m)),
            ]);

        var parents = (await LoadAsync(db)).ToDictionary(b => b.Id, b => b.ParentId);
        Assert.Null(parents[seed.Lessons]);
        Assert.Equal(seed.Lessons, parents[seed.Oral]);
        Assert.Equal(seed.Oral, parents[seed.Poem]);
        Assert.Equal(seed.Written, parents[seed.Tasks]);
        Assert.Equal(seed.Written, parents[seed.Talk]);
    }

    [Fact]
    public async Task GetBucketsForEditAsync_ReturnsTheTree_WithArchivedSiblingsLastAndTheRestoreFlag()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await seed.Sheet.AddGradeAsync(await seed.Sheet.AddStudentAsync("Test", "Alpha"), 2m, Day, bucketId: seed.Poem);
        await seed.Sheet.SetBucketArchivedAsync(Earlier, seed.Tasks);
        await seed.Sheet.SetBucketArchivedAsync(Now, seed.Talk);
        await seed.Sheet.SetBucketArchivedAsync(Now, seed.Lessons);
        var late = await seed.Sheet.AddBucketAsync("Late", 0m, sortOrder: 9, seed.Oral);

        var result = await Service(db).GetBucketsForEditAsync(seed.Sheet.SubjectInstanceId);

        Assert.NotNull(result);
        Assert.Equal([seed.Oral, seed.Written], [.. result.Buckets.Select(b => b.Id)]);
        Assert.Null(result.Buckets[1].Children);
        var oral = result.Buckets[0];
        Assert.False(oral.HasGradeRecords);
        Assert.Equal([seed.Poem, late, seed.Lessons], [.. oral.Children!.Select(b => b.Id)]);
        Assert.True(oral.Children![0].HasGradeRecords);
        var lessons = oral.Children![2];
        Assert.True(lessons.IsArchived);
        Assert.False(lessons.ArchivedWithParent);
        Assert.Equal(
            [(seed.Tasks, false), (seed.Talk, true)],
            [.. lessons.Children!.Select(b => (b.Id, b.ArchivedWithParent))]);
    }

    // Splitting a category with grades

    [Fact]
    public async Task UpdateBucketsAsync_KeepsBucketsOfGradesAndExactAverages_WhenACategoryWithGradesIsSplit()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db, bucketWeight: 60m);
        var oral = await seed.AddBucketAsync("Oral", 40m, sortOrder: 2);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        var assessment = await seed.AddAssessmentAsync("Test one", Day);
        // Written 1, 2, 2 has the mean 5/3, which no decimal holds; with Oral 3 the subject is (5/3 * 60 + 3 * 40) / 100 = 2.2.
        List<int> grades =
        [
            await seed.AddGradeAsync(student, 1m, Day, assessment),
            await seed.AddGradeAsync(student, 2m, Day),
            await seed.AddGradeAsync(student, 2m, Day),
        ];
        await seed.AddGradeAsync(student, 3m, Day, bucketId: oral);
        var before = (await Sheets(db).GetGradeSheetAsync(seed.SubjectInstanceId)).Students.Single();
        Assert.Equal(2.2m, before.SubjectAverage);

        await Service(db).UpdateBucketsAsync(
            seed.SubjectInstanceId,
            [
                Active(null, "Written", 60m, Active(seed.BucketId, "Tests", 50m), Active(null, "Projects", 50m)),
                Active(oral, "Oral", 40m),
            ]);

        var sheet = await Sheets(db).GetGradeSheetAsync(seed.SubjectInstanceId);
        var after = sheet.Students.Single();
        Assert.Equal(["Written", "Written > Tests", "Written > Projects", "Oral"], [.. sheet.Buckets.Select(b => b.Path)]);
        Assert.Equal(before.SubjectAverage, after.SubjectAverage);
        Assert.Equal(before.BucketAverages[seed.BucketId], after.BucketAverages[seed.BucketId]);
        Assert.Equal(before.BucketAverages[seed.BucketId], after.BucketAverages[sheet.Buckets[0].Id]);
        Assert.Null(after.BucketAverages[sheet.Buckets[2].Id]);

        await using (var context = db.CreateContext())
        {
            Assert.Equal(3, await context.Grades.CountAsync(g => grades.Contains(g.Id) && g.GradeBucketId == seed.BucketId));
            Assert.Equal(seed.BucketId, (await context.Assessments.SingleAsync()).GradeBucketId);
        }

        // A grade in the second half counts: Written (5/3 * 50 + 5 * 50) / 100 = 10/3, subject (10/3 * 60 + 3 * 40) / 100 = 3.2.
        await seed.AddGradeAsync(student, 5m, Day, bucketId: sheet.Buckets[2].Id);
        Assert.Equal(3.2m, (await Sheets(db).GetGradeSheetAsync(seed.SubjectInstanceId)).Students.Single().SubjectAverage);
    }

    [Fact]
    public async Task UpdateBucketsAsync_AllowsASplitAtLevelFour_WithArchivedChildrenThatMoveToLevelSix()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        var two = await seed.AddBucketAsync("Two", 100m, sortOrder: 2, seed.BucketId);
        var three = await seed.AddBucketAsync("Three", 100m, sortOrder: 3, two);
        var four = await seed.AddBucketAsync("Four", 100m, sortOrder: 4, three);
        var old = await seed.AddBucketAsync("Old", 100m, sortOrder: 5, four);
        await seed.SetBucketArchivedAsync(Earlier, old);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        await seed.AddGradeAsync(student, 2m, Day, bucketId: four);

        await Service(db).UpdateBucketsAsync(
            seed.SubjectInstanceId,
            [
                Active(seed.BucketId, "Written", 100m, Active(two, "Two", 100m, Active(three, "Three", 100m, Active(
                    null, "Four", 100m, Active(four, "Four", 50m, Archived(old, "Old", 100m)), Active(null, "New", 50m))))),
            ]);

        var stored = (await LoadAsync(db)).ToDictionary(b => b.Id);
        Assert.Equal(four, stored[old].ParentId);
        Assert.Equal(Earlier, stored[old].ArchivedOn);
        Assert.Equal(three, stored[stored[four].ParentId!.Value].ParentId);
        var sheet = await Sheets(db).GetGradeSheetAsync(seed.SubjectInstanceId);
        Assert.Equal(5, sheet.Buckets.Max(b => b.Depth));
        Assert.Equal(2m, sheet.Students.Single().SubjectAverage);
    }

    [Theory]
    [InlineData("grade", true)]
    [InlineData("grade", false)]
    [InlineData("voided grade", true)]
    [InlineData("assessment", true)]
    [InlineData("voided assessment", true)]
    public async Task UpdateBucketsAsync_Throws_WhenACategoryWithRecordsGetsASubcategory(string kind, bool newChild)
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await AddRecordAsync(seed.Sheet, seed.Written, kind);

        // The subcategory is a new one, or a stored one that is moved there.
        var layout = newChild
            ? [Active(seed.Oral, "Oral", 30m, Active(seed.Poem, "Poem", 40m), Lessons(seed)), Active(seed.Written, "Written", 70m, Active(null, "New", 100m))]
            : (GradeBucketDraft[])[Active(seed.Oral, "Oral", 30m, Lessons(seed) with { Weight = 100m }), Active(seed.Written, "Written", 70m, Active(seed.Poem, "Poem", 100m))];

        await AssertRefusedAsync(db, seed, layout, "cannot get subcategories");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateBucketsAsync_Throws_WhenACategoryWithRecordsAndOnlyAnArchivedChildGetsAnActiveOne(bool restored)
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var old = await seed.Sheet.AddBucketAsync("Old", 100m, sortOrder: 0, seed.Written);
        await using (var context = db.CreateContext())
        {
            (await context.GradeBuckets.FindAsync(old))!.ArchivedOn = Earlier;
            await context.SaveChangesAsync();
        }

        await AddRecordAsync(seed.Sheet, seed.Written, "grade");

        // The archived child does not make "Written" a group: its grades count, and must go on counting.
        GradeBucketDraft[] children = restored
            ? [Active(old, "Old", 100m)]
            : [Active(null, "New", 100m), Archived(old, "Old", 100m)];
        await AssertRefusedAsync(
            db,
            seed,
            [Active(seed.Oral, "Oral", 30m, Active(seed.Poem, "Poem", 40m), Lessons(seed)), Active(seed.Written, "Written", 70m, children)],
            "cannot get subcategories");
    }

    [Fact]
    public async Task UpdateBucketsAsync_StillEditsAGroupWithGradesOfItsOwn_FromAnOlderVersion()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await AddRecordAsync(seed.Sheet, seed.Oral, "grade");

        await Service(db).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            Layout(seed, Active(seed.Poem, "Poems", 20m), Lessons(seed), Active(null, "Songs", 20m)));

        var songs = (await LoadAsync(db)).Single(b => b.Name == "Songs");
        Assert.Equal(seed.Oral, songs.ParentId);
    }

    // Archiving and restoring

    [Theory]
    [InlineData("grade")]
    [InlineData("voided grade")]
    [InlineData("assessment")]
    [InlineData("voided assessment")]
    public async Task UpdateBucketsAsync_Throws_WhenArchivingAGroupWithARecordInADescendant(string kind)
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await AddRecordAsync(seed.Sheet, seed.Talk, kind);

        await AssertRefusedAsync(
            db,
            seed,
            [
                Archived(
                    seed.Oral, "Oral", 30m, Archived(seed.Poem, "Poem", 40m),
                    Archived(seed.Lessons, "Lessons", 60m, Archived(seed.Tasks, "Tasks", 50m), Archived(seed.Talk, "Talk", 50m))),
                Active(seed.Written, "Written", 100m),
            ],
            $"Grade bucket {seed.Talk} of");
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_WhenArchivingAGroupWithARecordInADescendantThatIsAlreadyArchived()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await AddRecordAsync(seed.Sheet, seed.Poem, "grade");
        await seed.Sheet.SetBucketArchivedAsync(Earlier, seed.Poem);

        await AssertRefusedAsync(
            db,
            seed,
            [
                Archived(
                    seed.Oral, "Oral", 30m, Archived(seed.Poem, "Poem", 40m),
                    Archived(seed.Lessons, "Lessons", 60m, Archived(seed.Tasks, "Tasks", 50m), Archived(seed.Talk, "Talk", 50m))),
                Active(seed.Written, "Written", 100m),
            ],
            "cannot be archived");
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_WhenASubcategoryOfAnArchivedCategoryStaysActive()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);

        await AssertRefusedAsync(
            db,
            seed,
            [
                Archived(
                    seed.Oral, "Oral", 30m, Archived(seed.Poem, "Poem", 40m),
                    Archived(seed.Lessons, "Lessons", 60m, Archived(seed.Tasks, "Tasks", 50m), Active(seed.Talk, "Talk", 50m))),
                Active(seed.Written, "Written", 100m),
            ],
            "is active, but the one it is in is archived");
    }

    [Fact]
    public async Task UpdateBucketsAsync_ArchivesASubtreeWithOneTime_AndKeepsTheTimeOfRowsArchivedEarlier()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        await seed.Sheet.SetBucketArchivedAsync(Earlier, seed.Poem);
        var service = Service(db);

        await service.UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            [
                Archived(
                    seed.Oral, "Oral", 30m, Archived(seed.Poem, "Poem", 40m),
                    Archived(seed.Lessons, "Lessons", 60m, Archived(seed.Tasks, "Tasks", 50m), Archived(seed.Talk, "Talk", 50m))),
                Active(seed.Written, "Written", 100m),
            ]);

        var stored = (await LoadAsync(db)).ToDictionary(b => b.Id);
        Assert.All([seed.Oral, seed.Lessons, seed.Tasks, seed.Talk], id => Assert.Equal(Now, stored[id].ArchivedOn));
        Assert.Equal(Earlier, stored[seed.Poem].ArchivedOn);
        var details = await service.GetBucketsForEditAsync(seed.Sheet.SubjectInstanceId);
        var oral = details!.Buckets.Single(b => b.Id == seed.Oral);
        Assert.False(oral.Children!.Single(b => b.Id == seed.Poem).ArchivedWithParent);
        Assert.True(oral.Children!.Single(b => b.Id == seed.Lessons).ArchivedWithParent);
        Assert.Equal(["Written"], [.. (await Sheets(db).GetGradeSheetAsync(seed.Sheet.SubjectInstanceId)).Buckets.Select(b => b.Path)]);
    }

    [Fact]
    public async Task UpdateBucketsAsync_TurnsAGroupIntoALeafAgain_WhenAllItsChildrenAreArchived()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);

        await Service(db).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            Layout(
                seed,
                Active(seed.Poem, "Poem", 40m),
                Active(seed.Lessons, "Lessons", 60m, Archived(seed.Tasks, "Tasks", 50m), Archived(seed.Talk, "Talk", 50m))));

        var sheet = await Sheets(db).GetGradeSheetAsync(seed.Sheet.SubjectInstanceId);
        Assert.True(sheet.Buckets.Single(b => b.Id == seed.Lessons).IsLeaf);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");
        await new GradeService(db.CreateContextFactory(), new FixedClock(Now)).RecordGradeAsync(seed.Lessons, student, 2m, Day);
    }

    [Fact]
    public async Task UpdateBucketsAsync_LetsTheGroupsOwnGradesCountAgain_WhenItsLastSubcategoryIsArchived()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");
        await seed.Sheet.AddGradeAsync(student, 1m, Day, bucketId: seed.Lessons);
        await seed.Sheet.AddGradeAsync(student, 4m, Day, bucketId: seed.Poem);
        Assert.Equal(4m, (await Sheets(db).GetGradeSheetAsync(seed.Sheet.SubjectInstanceId)).Students.Single().SubjectAverage);

        await Service(db).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            Layout(
                seed,
                Active(seed.Poem, "Poem", 50m),
                Active(seed.Lessons, "Lessons", 50m, Archived(seed.Tasks, "Tasks", 50m), Archived(seed.Talk, "Talk", 50m))));

        Assert.Equal(2.5m, (await Sheets(db).GetGradeSheetAsync(seed.Sheet.SubjectInstanceId)).Students.Single().SubjectAverage);
    }

    [Fact]
    public async Task UpdateBucketsAsync_RemovesALevel_WhenTheOnlyChildTakesThePlaceOfItsArchivedGroup()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db, bucketWeight: 100m);
        var tests = await seed.AddBucketAsync("Tests", 100m, sortOrder: 2, seed.BucketId);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        await seed.AddGradeAsync(student, 2m, Day, bucketId: tests);

        await Service(db).UpdateBucketsAsync(
            seed.SubjectInstanceId, [Active(tests, "Tests", 100m), Archived(seed.BucketId, "Written", 100m)]);

        var stored = (await LoadAsync(db)).ToDictionary(b => b.Id);
        Assert.Null(stored[tests].ParentId);
        Assert.Equal(Now, stored[seed.BucketId].ArchivedOn);
        var sheet = await Sheets(db).GetGradeSheetAsync(seed.SubjectInstanceId);
        Assert.Equal(["Tests"], [.. sheet.Buckets.Select(b => b.Path)]);
        Assert.Equal(2m, sheet.Students.Single().SubjectAverage);
    }

    // Which buckets a layout may name

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ForASubcategoryOfAnotherSubjectInstance()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        int foreign;
        await using (var context = db.CreateContext())
        {
            var bucket = new GradeBucket
            {
                SubjectInstance = new SubjectInstance
                {
                    ClassInstanceId = seed.Sheet.ClassInstanceId,
                    Subject = new Subject { Name = "Other", ShortCode = "OT" },
                },
                Name = "Foreign",
                Weight = 100m,
            };
            context.Add(bucket);
            await context.SaveChangesAsync();
            foreign = bucket.Id;
        }

        await AssertRefusedAsync(
            db,
            seed,
            Layout(
                seed,
                Active(seed.Poem, "Poem", 40m),
                Active(
                    seed.Lessons, "Lessons", 60m, Active(seed.Tasks, "Tasks", 50m), Active(seed.Talk, "Talk", 25m),
                    Active(foreign, "Taken", 25m))),
            $"Grade bucket {foreign} does not belong");
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_WhenABucketIsListedAtTwoLevels()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);

        await AssertRefusedAsync(
            db, seed, Layout(seed, Active(seed.Poem, "Poem", 40m, Active(seed.Talk, "Talk", 100m)), Lessons(seed)), "listed more than once");
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_WhenAStoredSubcategoryIsMissing()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);

        await AssertRefusedAsync(
            db,
            seed,
            Layout(seed, Active(seed.Poem, "Poem", 40m), Active(seed.Lessons, "Lessons", 60m, Active(seed.Tasks, "Tasks", 100m))),
            $"Grade bucket {seed.Talk} of subject instance {seed.Sheet.SubjectInstanceId} is missing");
    }

    [Fact]
    public async Task UpdateBucketsAsync_Throws_ForANewSubcategoryThatIsArchived()
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);

        await AssertRefusedAsync(
            db,
            seed,
            Layout(seed, Active(seed.Poem, "Poem", 40m, new GradeBucketDraft(null, "Gone", 10m, IsArchived: true)), Lessons(seed)),
            "The new grade bucket at index 2");
    }

    [Theory]
    [InlineData("total", "index 0 of subject instance 1 have a weight total of 90")]
    [InlineData("name", "index 2 of subject instance 1 is already used")]
    [InlineData("depth", "is deeper than level 5")]
    public async Task UpdateBucketsAsync_Throws_ForABrokenRuleBelowTheTopLevel(string rule, string message)
    {
        using var db = new SqliteTestDatabase();
        var seed = await NestedGradeSeed.CreateAsync(db);
        var layout = rule switch
        {
            "total" => Layout(seed, Active(seed.Poem, "Poem", 30m), Lessons(seed)),
            "name" => Layout(seed, Active(seed.Poem, "lessons ", 40m), Lessons(seed)),
            _ => Layout(seed, Lessons(seed), Active(seed.Poem, "Poem", 40m, Active(null, "Three", 100m, Active(
                null, "Four", 100m, Active(null, "Five", 100m, Active(null, "Six", 100m)))))),
        };

        await AssertRefusedAsync(db, seed, layout, message);
    }

    // The transaction, the year lock and the audit

    [Fact]
    public async Task UpdateBucketsAsync_KeepsOtherWritersOut_BetweenTheChecksAndTheSave()
    {
        var gap = new AfterRecordCheckInterceptor();
        using var db = new SqliteTestDatabase(gap);
        var seed = await NestedGradeSeed.CreateAsync(db);
        var student = await seed.Sheet.AddStudentAsync("Test", "Alpha");

        // Another connection records a grade right after the check found none. It waits one second at most.
        var other = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(db.ConnectionString + ";Default Timeout=1").Options;
        SqliteException? refused = null;
        gap.Action = async () =>
        {
            await using var context = new AppDbContext(other);
            context.Grades.Add(new Grade { GradeBucketId = seed.Poem, StudentId = student, Value = 2m, RecordedOn = Day });
            refused = (await Record.ExceptionAsync(() => context.SaveChangesAsync()))?.GetBaseException() as SqliteException;
        };

        await Service(db).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId, Layout(seed, Archived(seed.Poem, "Poem", 40m), Lessons(seed) with { Weight = 100m }));

        const int SqliteBusy = 5;
        Assert.Null(gap.Action);
        Assert.Equal(SqliteBusy, refused?.SqliteErrorCode);
        await using var check = db.CreateContext();
        Assert.False(await check.Grades.AnyAsync());
    }

    [Fact]
    public async Task UpdateBucketsAsync_RollsBackTheUpperLevels_WhenALowerLevelFails()
    {
        var failure = new FailOnSaveInterceptor(number: 3);
        using var db = new SqliteTestDatabase(failure);
        var seed = await NestedGradeSeed.CreateAsync(db);
        var before = await DumpAsync(db);
        failure.Armed = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            [
                Active(seed.Written, "Exams", 60m),
                Active(seed.Oral, "Spoken", 40m, Active(null, "Songs", 100m, Active(seed.Poem, "Poem", 40m), Lessons(seed))),
            ]));

        failure.Armed = false;
        Assert.Equal(before, await DumpAsync(db));
    }

    [Fact]
    public async Task UpdateBucketsAsync_ThrowsClosedYearException_WhenOnlyALowerLevelChangesInALockedYear()
    {
        using var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(new FixedClock(ClosedNow)));
        var seed = await NestedGradeSeed.CreateAsync(db);
        await using (var context = db.CreateContext())
        {
            var order = 0;
            foreach (var id in new[] { seed.Oral, seed.Poem, seed.Lessons, seed.Tasks, seed.Talk, seed.Written })
            {
                (await context.GradeBuckets.FindAsync(id))!.SortOrder = ++order;
            }

            await context.SaveChangesAsync();
        }

        await seed.Sheet.SetYearStatusAsync(SchoolYearStatus.Closed);
        var before = await DumpAsync(db);

        await Assert.ThrowsAsync<ClosedYearException>(() => Service(db, ClosedNow).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            Layout(
                seed,
                Active(seed.Poem, "Poem", 40m),
                Active(seed.Lessons, "Lessons", 60m, Active(seed.Tasks, "Tasks", 40m), Active(seed.Talk, "Talk", 60m)))));

        Assert.Equal(before, await DumpAsync(db));
    }

    [Fact]
    public async Task UpdateBucketsAsync_AuditsStoredParentIds_ForNewAndMovedRowsInAnUnlockedYear()
    {
        using var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(new FixedClock(ClosedNow)));
        var seed = await NestedGradeSeed.CreateAsync(db);
        await seed.Sheet.SetYearStatusAsync(SchoolYearStatus.Closed, ClosedNow.AddDays(1), "Corrected");

        // New groups on three levels, with new and with stored rows below them, and stored rows that swap their level.
        await Service(db, ClosedNow).UpdateBucketsAsync(
            seed.Sheet.SubjectInstanceId,
            [
                Active(null, "Work", 70m, Active(null, "Exams", 100m, Active(seed.Written, "Written", 50m), Active(null, "Oral exam", 50m))),
                Active(
                    seed.Lessons, "Lessons", 30m,
                    Active(seed.Oral, "Oral", 40m, Active(seed.Poem, "Poem", 100m)),
                    Active(null, "Group", 60m, Active(seed.Tasks, "Tasks", 50m), Active(seed.Talk, "Talk", 50m))),
            ]);

        var stored = await LoadAsync(db);
        await using var verify = db.CreateContext();
        var entries = await verify.AuditEntries.AsNoTracking().ToListAsync();
        Assert.All(entries, e => Assert.Equal("Corrected", e.Reason));
        Assert.DoesNotContain(entries, e => e.EntityId <= 0);

        // Every value of ParentId in the audit, wherever it stands, is the id the row is stored with.
        var created = entries.Where(e => e.Field == "<created>").ToDictionary(e => e.EntityId);
        Assert.Equal(["Exams", "Group", "Oral exam", "Work"], [.. created.Keys.Select(id => stored.Single(b => b.Id == id).Name).Order(StringComparer.Ordinal)]);
        Assert.All(created, e =>
        {
            var parentId = stored.Single(b => b.Id == e.Key).ParentId;
            var expected = parentId?.ToString(CultureInfo.InvariantCulture) ?? "<null>";
            Assert.Contains($"ParentId={expected};", e.Value.NewValue!, StringComparison.Ordinal);
        });
        var moved = entries.Where(e => e.Field == nameof(GradeBucket.ParentId)).ToDictionary(e => e.EntityId);
        Assert.Equal(
            new[] { seed.Written, seed.Lessons, seed.Oral, seed.Tasks, seed.Talk }.Order(), [.. moved.Keys.Order()]);
        Assert.All(moved, e =>
            Assert.Equal(stored.Single(b => b.Id == e.Key).ParentId?.ToString(CultureInfo.InvariantCulture), e.Value.NewValue));
        Assert.DoesNotContain(entries, e => (e.NewValue ?? string.Empty).Contains("Id=-", StringComparison.Ordinal));
    }

    // The whole way through the real services

    [Fact]
    public async Task ALayoutSavedByTheService_ShowsInTheSheetStudentGradesExportAndReadiness()
    {
        using var db = new SqliteTestDatabase();
        var factory = db.CreateContextFactory();
        var clock = new FixedClock(Now);
        var seed = await GradeSheetSeed.CreateAsync(db);
        var student = await seed.AddStudentAsync("Test", "Alpha");
        await seed.AddStudentAsync("Test", "Beta");
        await Service(db).UpdateBucketsAsync(
            seed.SubjectInstanceId,
            [
                Active(null, "Oral", 30m, Active(null, "Poem", 40m), Active(null, "Lessons", 60m, Active(null, "Tasks", 50m), Active(null, "Talk", 50m))),
                Active(seed.BucketId, "Written", 70m),
            ]);
        var ids = (await LoadAsync(db)).ToDictionary(b => b.Name, b => b.Id);

        // Poem 3, Tasks 1, Talk 3, Written 4: Lessons 2, Oral 0.4 * 3 + 0.6 * 2 = 2.4, subject 0.3 * 2.4 + 0.7 * 4 = 3.52.
        var grades = new GradeService(factory, clock);
        var assessment = await new AssessmentService(factory, clock).CreateAssessmentAsync(ids["Poem"], "Test one", Day);
        await grades.RecordAssessmentGradeAsync(assessment.Id, student, 3m);
        await grades.RecordGradeAsync(ids["Tasks"], student, 1m, Day);
        await grades.RecordGradeAsync(ids["Talk"], student, 3m, Day);
        await grades.RecordGradeAsync(ids["Written"], student, 4m, Day);

        await Assert.ThrowsAsync<InvariantViolationException>(() => grades.RecordGradeAsync(ids["Lessons"], student, 1m, Day));

        var row = (await Sheets(db).GetGradeSheetAsync(seed.SubjectInstanceId)).Students.Single(s => s.StudentId == student);
        Assert.Equal((2m, 2.4m, 3.52m), (row.BucketAverages[ids["Lessons"]], row.BucketAverages[ids["Oral"]], row.SubjectAverage));
        Assert.Equal(4m, GradingScale.ProposeFinalGrade(row.SubjectAverage!.Value));

        var subject = Assert.Single((await Sheets(db).GetStudentGradesAsync(student, seed.YearId)).Subjects);
        Assert.Equal(3.52m, subject.SubjectAverage);
        Assert.Equal(
            ["Oral", "Oral > Poem", "Oral > Lessons", "Oral > Lessons > Tasks", "Oral > Lessons > Talk", "Written"],
            [.. subject.Buckets.Select(b => b.Path)]);

        var table = await new SubjectOverviewExportService(factory).BuildAsync(seed.SubjectInstanceId);
        var cells = table.Rows.Single(r => r.Cells[0].Text == "Alpha, Test").Cells;
        Assert.Equal(2.4m, cells[Column(table, "Oral")].Number);
        Assert.Equal(2m, cells[Column(table, "Oral > Lessons")].Number);

        var readiness = await new YearCloseService(factory, clock, NullLogger<YearCloseService>.Instance).GetCloseReadinessAsync(seed.YearId);
        Assert.DoesNotContain(readiness.Warnings, w => w.Kind == CloseReadinessIssueKind.BucketWeightsNotHundred);
        Assert.Single(readiness.Warnings, w => w.Kind == CloseReadinessIssueKind.StudentWithoutGrade);
    }

    private static int Column(SubjectOverviewTable table, string bucketPath) =>
        table.Columns.ToList().FindIndex(c => c.Kind == SubjectOverviewColumnKind.BucketAverage && c.BucketName == bucketPath);
}
