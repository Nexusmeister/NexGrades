using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

/// <summary>Creating, changing and reading a subject whose templates have subcategories.</summary>
public class NestedTemplateTests
{
    private const string DefaultName = "Overall";

    private static readonly FixedClock Clock = new(new DateTime(2026, 7, 15, 10, 0, 0));

    private static SubjectService Service(SqliteTestDatabase db, FixedClock? clock = null) =>
        new(db.CreateContextFactory(), clock ?? Clock);

    private static BucketTemplateDraft T(string name, decimal weight, params BucketTemplateDraft[] children) =>
        new(null, name, weight, IsArchived: false, children.Length == 0 ? null : children);

    /// <summary>"Oral" (30) with "Poem" (40) and "Lessons" (60, with "Tasks" and "Talk"), and "Written" (70).</summary>
    private static BucketTemplateDraft[] Layout() =>
    [
        T("Oral", 30m, T("Poem", 40m), T("Lessons", 60m, T("Tasks", 50m), T("Talk", 50m))),
        T("Written", 70m),
    ];

    private static readonly string[] Stored =
    [
        "Oral 30 1", "Oral > Poem 40 2", "Oral > Lessons 60 3", "Oral > Lessons > Tasks 50 4",
        "Oral > Lessons > Talk 50 5", "Written 70 6",
    ];

    private static async Task<int> CreateAsync(SqliteTestDatabase db) =>
        (await Service(db).CreateSubjectAsync("Subject A", "SA", Layout())).Id;

    /// <summary>The stored templates from top to bottom: path, weight, sort order and whether archived.</summary>
    private static async Task<List<string>> ReadAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        var templates = await context.BucketTemplates.AsNoTracking().ToListAsync();
        return [.. BucketTree.Flatten(BucketTree.Build(templates, t => t.Id, t => t.ParentId, t => t.SortOrder, t => t.Name))
            .Select(n => $"{n.Path} {n.Item.Weight:0} {n.Item.SortOrder}{(n.Item.ArchivedOn is null ? string.Empty : " archived")}")];
    }

    /// <summary>The stored tree as the drafts a form would send back unchanged.</summary>
    private static async Task<Dictionary<string, BucketTemplateDraft>> DraftsAsync(SqliteTestDatabase db, int subjectId)
    {
        var details = (await Service(db).GetSubjectForEditAsync(subjectId, DefaultName))!;
        var byName = new Dictionary<string, BucketTemplateDraft>(StringComparer.Ordinal);
        Add(details.Templates);
        return byName;

        void Add(IReadOnlyList<BucketTemplateDetails> siblings)
        {
            foreach (var template in siblings)
            {
                byName.Add(template.Name, new BucketTemplateDraft(template.Id, template.Name, template.Weight, template.IsArchived));
                Add(template.Children ?? []);
            }
        }
    }

    private static BucketTemplateDraft With(
        Dictionary<string, BucketTemplateDraft> drafts, string name, decimal weight, params BucketTemplateDraft[] children) =>
        drafts[name] with { Weight = weight, Children = children };

    [Fact]
    public async Task CreateSubjectAsync_StoresATreeOfThreeLevels_InReadingOrder()
    {
        using var db = new SqliteTestDatabase();

        await CreateAsync(db);

        Assert.Equal(Stored, await ReadAsync(db));
    }

    [Theory]
    [InlineData("total")]
    [InlineData("tooDeep")]
    [InlineData("blankName")]
    [InlineData("id")]
    [InlineData("archived")]
    public async Task CreateSubjectAsync_ThrowsAndSavesNothing_ForARejectedTree(string kind)
    {
        using var db = new SqliteTestDatabase();
        BucketTemplateDraft[] layout = kind switch
        {
            "total" => [T("A", 100m, T("B", 60m), T("C", 30m))],
            "tooDeep" => [T("1", 100m, T("2", 100m, T("3", 100m, T("4", 100m, T("5", 100m, T("6", 100m))))))],
            "blankName" => [T("A", 100m, T(" ", 100m))],
            "id" => [T("A", 100m, T("B", 100m) with { Id = 5 })],
            _ => [T("A", 100m, T("B", 100m), T("C", 10m) with { IsArchived = true })],
        };

        await Assert.ThrowsAsync<InvariantViolationException>(() => Service(db).CreateSubjectAsync("Subject A", "SA", layout));

        await using var context = db.CreateContext();
        Assert.Equal(0, await context.Subjects.CountAsync());
        Assert.Equal(0, await context.BucketTemplates.CountAsync());
    }

    [Fact]
    public async Task CreateSubjectAsync_AllowsFiveLevels()
    {
        using var db = new SqliteTestDatabase();

        await Service(db).CreateSubjectAsync("Subject A", "SA", [T("1", 100m, T("2", 100m, T("3", 100m, T("4", 100m, T("5", 100m)))))]);

        Assert.Equal("1 > 2 > 3 > 4 > 5 100 5", (await ReadAsync(db))[^1]);
    }

    [Fact]
    public async Task UpdateSubjectAsync_KeepsIds_AndMovesRowsBetweenParents()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var d = await DraftsAsync(db, subjectId);

        // "Lessons" comes out on top and "Oral" goes below it; "Poem" gets a new subcategory.
        await Service(db).UpdateSubjectAsync(subjectId, "Subject A", "SA",
        [
            With(d, "Lessons", 30m,
                With(d, "Oral", 100m, With(d, "Poem", 100m, T("Recital", 100m)), With(d, "Tasks", 10m) with { IsArchived = true }, With(d, "Talk", 10m) with { IsArchived = true })),
            With(d, "Written", 70m),
        ]);

        Assert.Equal(
            [
                "Lessons 30 1", "Lessons > Oral 100 2", "Lessons > Oral > Poem 100 3", "Lessons > Oral > Poem > Recital 100 4",
                "Lessons > Oral > Tasks 10 5 archived", "Lessons > Oral > Talk 10 6 archived", "Written 70 7",
            ],
            await ReadAsync(db));
        var after = await DraftsAsync(db, subjectId);
        Assert.All(d, pair => Assert.Equal(pair.Value.Id, after[pair.Key].Id));
    }

    [Fact]
    public async Task UpdateSubjectAsync_ArchivesASubtreeWithOneTime_AndKeepsAnEarlierArchiveApart()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var clock = new FixedClock(Clock.Now);
        var d = await DraftsAsync(db, subjectId);

        // First "Talk" alone.
        await Service(db, clock).UpdateSubjectAsync(subjectId, "Subject A", "SA",
        [
            With(d, "Oral", 30m, With(d, "Poem", 40m), With(d, "Lessons", 60m, With(d, "Tasks", 100m), With(d, "Talk", 50m) with { IsArchived = true })),
            With(d, "Written", 70m),
        ]);
        clock.Now = clock.Now.AddDays(1);

        // Then the whole of "Oral".
        await Service(db, clock).UpdateSubjectAsync(subjectId, "Subject A", "SA",
        [
            With(d, "Written", 100m),
            With(d, "Oral", 30m,
                With(d, "Poem", 40m) with { IsArchived = true },
                With(d, "Lessons", 60m, With(d, "Tasks", 100m) with { IsArchived = true }, With(d, "Talk", 50m) with { IsArchived = true }) with { IsArchived = true })
                with { IsArchived = true },
        ]);

        var details = (await Service(db).GetSubjectForEditAsync(subjectId, DefaultName))!;
        var oral = details.Templates[1];
        Assert.True(oral.IsArchived);
        Assert.False(oral.ArchivedWithParent);
        Assert.All(oral.Children!, child => Assert.True(child.ArchivedWithParent));
        var lessons = oral.Children![1];
        Assert.Equal([true, false], lessons.Children!.Select(c => c.ArchivedWithParent));

        // Restoring what was archived together is a valid save; "Talk" stays archived.
        await Service(db, clock).UpdateSubjectAsync(subjectId, "Subject A", "SA",
        [
            With(d, "Written", 70m),
            With(d, "Oral", 30m, With(d, "Poem", 40m), With(d, "Lessons", 60m, With(d, "Tasks", 100m), With(d, "Talk", 50m) with { IsArchived = true })),
        ]);

        Assert.Equal(
            [
                "Written 70 1", "Oral 30 2", "Oral > Poem 40 3", "Oral > Lessons 60 4", "Oral > Lessons > Tasks 100 5",
                "Oral > Lessons > Talk 50 6 archived",
            ],
            await ReadAsync(db));
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("total")]
    [InlineData("activeUnderArchived")]
    [InlineData("newArchived")]
    public async Task UpdateSubjectAsync_ThrowsAndChangesNothing_ForARejectedTree(string kind)
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var otherId = (await Service(db).CreateSubjectAsync("Subject B", "SB", [T("Foreign", 100m)])).Id;
        var d = await DraftsAsync(db, subjectId);
        var foreign = (await DraftsAsync(db, otherId))["Foreign"];
        var before = await ReadAsync(db);

        var talk = With(d, "Talk", 50m);
        BucketTemplateDraft[] below = kind switch
        {
            "foreign" => [talk, foreign with { IsArchived = true }],
            "missing" => [],
            "duplicate" => [talk, talk with { IsArchived = true }],
            "total" => [talk with { Weight = 40m }],
            "newArchived" => [talk, T("New", 10m) with { IsArchived = true }],
            _ => [talk],
        };
        var lessons = With(d, "Lessons", 60m, [With(d, "Tasks", 50m), .. below]);
        if (string.Equals(kind, "activeUnderArchived", StringComparison.Ordinal))
        {
            lessons = lessons with { IsArchived = true };
        }

        await Assert.ThrowsAsync<InvariantViolationException>(() => Service(db).UpdateSubjectAsync(
            subjectId, "Renamed", "RN", [With(d, "Oral", 30m, With(d, "Poem", 40m), lessons), With(d, "Written", 70m)]));

        Assert.Equal(before, await ReadAsync(db));
        await using var context = db.CreateContext();
        Assert.Equal("Subject A", (await context.Subjects.SingleAsync(s => s.Id == subjectId)).Name);
    }

    [Fact]
    public async Task AssignmentAndRollover_SnapshotTheSavedTree_AndEditingItLaterChangesNoClass()
    {
        using var db = new SqliteTestDatabase();
        var factory = db.CreateContextFactory();
        var subjectId = await CreateAsync(db);
        int classId;
        int targetYearId;
        await using (var context = db.CreateContext())
        {
            var year = new SchoolYear
            {
                Label = "2025/26",
                StartDate = new DateTime(2025, 8, 1),
                EndDate = new DateTime(2026, 7, 31),
                Status = SchoolYearStatus.Active,
            };
            var target = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
            var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
            var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
            context.AddRange(year, target, group, classInstance);
            await context.SaveChangesAsync();
            (classId, targetYearId) = (classInstance.Id, target.Id);
        }

        await new SubjectAssignmentService(factory, Clock).AssignSubjectsAsync(classId, [subjectId], DefaultName);
        Assert.Equal(Stored, await ReadBucketsAsync(db, classId));

        var d = await DraftsAsync(db, subjectId);
        await Service(db).UpdateSubjectAsync(subjectId, "Subject A", "SA",
        [
            With(d, "Oral", 40m,
                With(d, "Poem", 100m),
                With(d, "Lessons", 60m, With(d, "Tasks", 50m) with { IsArchived = true }, With(d, "Talk", 50m) with { IsArchived = true }) with { IsArchived = true }),
            With(d, "Written", 60m),
        ]);

        Assert.Equal(Stored, await ReadBucketsAsync(db, classId));
        var rolled = await new RolloverService(factory, Clock).RollClassInstanceForwardAsync(classId, targetYearId, "6A", DefaultName);
        Assert.Equal(["Oral 40 1", "Oral > Poem 100 2", "Written 60 6"], await ReadBucketsAsync(db, rolled.Id));
        Assert.Equal(Stored, await ReadBucketsAsync(db, classId));
    }

    private static async Task<List<string>> ReadBucketsAsync(SqliteTestDatabase db, int classInstanceId)
    {
        await using var context = db.CreateContext();
        var buckets = await context.GradeBuckets.AsNoTracking()
            .Where(b => b.SubjectInstance.ClassInstanceId == classInstanceId)
            .ToListAsync();
        return [.. BucketTree.Flatten(BucketTree.Build(buckets, b => b.Id, b => b.ParentId, b => b.SortOrder, b => b.Name))
            .Select(n => $"{n.Path} {n.Item.Weight:0} {n.Item.SortOrder}")];
    }
}
