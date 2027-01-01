using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

/// <summary>Which layout a class gets on an assignment and on a rollover, and that nothing changes it afterwards.</summary>
public class LevelSnapshotTests
{
    private const string DefaultName = "Overall";

    private static readonly FixedClock Clock = new(new DateTime(2026, 7, 15));

    private static readonly string[] DefaultLayout = ["Main 100 1"];
    private static readonly string[] Level5 = ["Oral 40 1", "Oral > Poem 100 2", "Written 60 3"];
    private static readonly string[] Level6 = ["Six 100 1"];

    private sealed record Seeded(int YearId, int TargetYearId, int SubjectId);

    private static BucketTemplateDraft T(string name, decimal weight, params BucketTemplateDraft[] children) =>
        new(null, name, weight, IsArchived: false, children);

    private static SubjectAssignmentService Assignments(SqliteTestDatabase db) => new(db.CreateContextFactory(), Clock);

    private static RolloverService Rollovers(SqliteTestDatabase db) => new(db.CreateContextFactory(), Clock);

    private static SubjectService Subjects(SqliteTestDatabase db) => new(db.CreateContextFactory(), Clock);

    /// <summary>An Active and a Planned year, and a subject with a default layout and one for the levels 5 and 6.</summary>
    private static async Task<Seeded> SeedAsync(SqliteTestDatabase db)
    {
        var subject = await Subjects(db).CreateSubjectAsync("Subject A", "SA", [T("Main", 100m)],
            [new(5, [T("Oral", 40m, T("Poem", 100m)), T("Written", 60m)]), new(6, [T("Six", 100m)])]);
        await using var context = db.CreateContext();
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        };
        var target = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
        context.AddRange(year, target);
        await context.SaveChangesAsync();
        return new Seeded(year.Id, target.Id, subject.Id);
    }

    private static async Task<int> AddClassAsync(SqliteTestDatabase db, Seeded seed, string name, int? gradeLevel = null)
    {
        await using var context = db.CreateContext();
        var classInstance = new ClassInstance
        {
            ClassGroup = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYearId = seed.YearId },
            SchoolYearId = seed.YearId,
            Name = name,
            GradeLevelOverride = gradeLevel,
        };
        context.Add(classInstance);
        await context.SaveChangesAsync();
        return classInstance.Id;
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

    private static string[] Expected(string layout) => layout switch
    {
        "5" => Level5,
        "6" => Level6,
        _ => DefaultLayout,
    };

    /// <summary>Removes the layout of level 5, as the form does.</summary>
    private static async Task RemoveLevel5Async(SqliteTestDatabase db, int subjectId)
    {
        var details = (await Subjects(db).GetSubjectForEditAsync(subjectId, DefaultName))!;
        await Subjects(db).UpdateSubjectAsync(subjectId, details.Name, details.ShortCode, Drafts(details.Templates, archive: false),
            [.. details.LevelLayouts.Select(l => new LevelLayoutDraft(l.GradeLevel, Drafts(l.Templates, archive: l.GradeLevel == 5)))]);
    }

    private static BucketTemplateDraft[] Drafts(IReadOnlyList<BucketTemplateDetails> templates, bool archive) =>
        [.. templates.Select(t => new BucketTemplateDraft(t.Id, t.Name, t.Weight, archive, Drafts(t.Children ?? [], archive)))];

    [Theory]
    [InlineData("5A", null, "5")]
    [InlineData("6b", null, "6")]
    [InlineData("7c", null, "default")]
    [InlineData("1/2", null, "default")]
    [InlineData("5/6", null, "default")]
    [InlineData("Igel", null, "default")]
    [InlineData("Igel", 5, "5")]
    [InlineData("5A", 6, "6")]
    [InlineData("5A", 7, "default")]
    public async Task AssignSubjectsAsync_CopiesTheLayoutOfTheLevel_OrTheDefaultOne(string name, int? gradeLevel, string layout)
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var classId = await AddClassAsync(db, seed, name, gradeLevel);

        await Assignments(db).AssignSubjectsAsync(classId, [seed.SubjectId], DefaultName);

        Assert.Equal(Expected(layout), await ReadBucketsAsync(db, classId));
        await using var context = db.CreateContext();
        Assert.Equal(gradeLevel, (await context.ClassInstances.SingleAsync(c => c.Id == classId)).GradeLevelOverride);
    }

    [Theory]
    [InlineData("Igel", null, true)]
    [InlineData("1/2", null, true)]
    [InlineData("Igel", 5, false)]
    [InlineData("Igel", 7, false)]
    [InlineData("5A", null, false)]
    [InlineData("7c", null, false)]
    public async Task ChoiceReads_MarkTheDefaultLayout_OnlyForAClassWithoutAGradeLevel(string name, int? gradeLevel, bool marked)
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var classId = await AddClassAsync(db, seed, name, gradeLevel);

        var overview = await Assignments(db).GetClassSubjectsAsync(classId);
        var choices = await Assignments(db).GetClassesForSubjectAsync(seed.SubjectId);

        var assignable = Assert.Single(overview.Assignable);
        Assert.True(assignable.HasLevelLayout);
        Assert.Equal(marked, assignable.GetsDefaultForUnknownLevel);
        Assert.Equal(marked, Assert.Single(choices.Classes).GetsDefaultForUnknownLevel);
    }

    [Fact]
    public async Task ChoiceReads_MarkNothing_ForASubjectWithoutALevelLayoutInUse()
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var details = (await Subjects(db).GetSubjectForEditAsync(seed.SubjectId, DefaultName))!;
        await Subjects(db).UpdateSubjectAsync(seed.SubjectId, details.Name, details.ShortCode, Drafts(details.Templates, archive: false),
            [.. details.LevelLayouts.Select(l => new LevelLayoutDraft(l.GradeLevel, Drafts(l.Templates, archive: true)))]);
        var classId = await AddClassAsync(db, seed, "Igel");

        var overview = await Assignments(db).GetClassSubjectsAsync(classId);
        var choices = await Assignments(db).GetClassesForSubjectAsync(seed.SubjectId);

        var assignable = Assert.Single(overview.Assignable);
        Assert.False(assignable.HasLevelLayout);
        Assert.False(assignable.GetsDefaultForUnknownLevel);
        Assert.False(Assert.Single(choices.Classes).GetsDefaultForUnknownLevel);
    }

    [Fact]
    public async Task ChoiceReads_MarkNothing_WhenAnUnassignedSubjectKeepsItsCategories()
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var classId = await AddClassAsync(db, seed, "Igel");
        var assigned = await Assignments(db).AssignSubjectsAsync(classId, [seed.SubjectId], DefaultName);
        await Assignments(db).UnassignSubjectAsync(assigned[0].Id);

        var overview = await Assignments(db).GetClassSubjectsAsync(classId);
        var choices = await Assignments(db).GetClassesForSubjectAsync(seed.SubjectId);

        Assert.False(Assert.Single(overview.Assignable).GetsDefaultForUnknownLevel);
        Assert.False(Assert.Single(choices.Classes).GetsDefaultForUnknownLevel);
    }

    [Fact]
    public async Task AssignSubjectToClassesAsync_ChoosesTheLayoutForEachClassSeparately()
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var five = await AddClassAsync(db, seed, "5A");
        var mixed = await AddClassAsync(db, seed, "5/6");
        var six = await AddClassAsync(db, seed, "6A");

        await Assignments(db).AssignSubjectToClassesAsync(seed.SubjectId, [six, mixed, five], DefaultName);

        Assert.Equal(Level5, await ReadBucketsAsync(db, five));
        Assert.Equal(DefaultLayout, await ReadBucketsAsync(db, mixed));
        Assert.Equal(Level6, await ReadBucketsAsync(db, six));
    }

    [Fact]
    public async Task AssignSubjectsAsync_CopiesTheDefaultLayout_WhenTheLevelLayoutWasRemoved()
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        await RemoveLevel5Async(db, seed.SubjectId);
        var classId = await AddClassAsync(db, seed, "5A");

        await Assignments(db).AssignSubjectsAsync(classId, [seed.SubjectId], DefaultName);

        Assert.Equal(DefaultLayout, await ReadBucketsAsync(db, classId));
    }

    [Theory]
    [InlineData("5A", 0)]
    [InlineData("7A", 1)]
    public async Task AssignSubjectsAsync_AddsTheDefaultTemplate_OnlyWhenTheClassNeedsTheDefaultLayout(string name, int added)
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        await using (var context = db.CreateContext())
        {
            await context.BucketTemplates.Where(t => t.GradeLevel == null).ExecuteDeleteAsync();
        }

        var classId = await AddClassAsync(db, seed, name);
        await Assignments(db).AssignSubjectsAsync(classId, [seed.SubjectId], DefaultName);

        Assert.Equal(added == 0 ? Level5 : ["Overall 100 1"], await ReadBucketsAsync(db, classId));
        await using var verify = db.CreateContext();
        Assert.Equal(added, await verify.BucketTemplates.CountAsync(t => t.GradeLevel == null));
        Assert.Equal(4, await verify.BucketTemplates.CountAsync(t => t.GradeLevel != null));
    }

    [Fact]
    public async Task ExistingBuckets_StayUnchanged_WhenTheLevelTheNameOrTheLayoutChanges()
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var classId = await AddClassAsync(db, seed, "5A");
        var instance = (await Assignments(db).AssignSubjectsAsync(classId, [seed.SubjectId], DefaultName)).Single();
        var classes = new ClassService(db.CreateContextFactory());

        await classes.RenameClassAsync(classId, "6A");
        Assert.Equal(Level5, await ReadBucketsAsync(db, classId));

        await classes.SetGradeLevelAsync(classId, 7);
        Assert.Equal(Level5, await ReadBucketsAsync(db, classId));

        await RemoveLevel5Async(db, seed.SubjectId);
        Assert.Equal(Level5, await ReadBucketsAsync(db, classId));

        // Assigning an unassigned subject again brings its old buckets back, not the layout of today's level.
        await Assignments(db).UnassignSubjectAsync(instance.Id);
        await Assignments(db).AssignSubjectsAsync(classId, [seed.SubjectId], DefaultName);
        Assert.Equal(Level5, await ReadBucketsAsync(db, classId));
    }

    [Theory]
    [InlineData("4A", null, "5A", null, "5")]
    [InlineData("5A", null, "6A", null, "6")]
    [InlineData("5A", null, "Igel", null, "default")]
    [InlineData("Igel", 4, "Igel", 5, "5")]
    [InlineData("Igel", 5, "Igel", null, "default")]
    [InlineData("4A", null, "5A", 6, "6")]
    public async Task RollClassInstanceForwardAsync_ChoosesTheLayoutByTheNewClass(
        string oldName, int? oldLevel, string newName, int? newLevel, string layout)
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var classId = await AddClassAsync(db, seed, oldName, oldLevel);
        await Assignments(db).AssignSubjectsAsync(classId, [seed.SubjectId], DefaultName);
        var oldBuckets = await ReadBucketsAsync(db, classId);

        var rolled = await Rollovers(db).RollClassInstanceForwardAsync(classId, seed.TargetYearId, newName, DefaultName, newLevel);

        Assert.Equal(Expected(layout), await ReadBucketsAsync(db, rolled.Id));
        Assert.Equal(oldBuckets, await ReadBucketsAsync(db, classId));
        await using var context = db.CreateContext();
        Assert.Equal(newLevel, (await context.ClassInstances.SingleAsync(c => c.Id == rolled.Id)).GradeLevelOverride);
        Assert.Equal(oldLevel, (await context.ClassInstances.SingleAsync(c => c.Id == classId)).GradeLevelOverride);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    public async Task RollClassInstanceForwardAsync_ThrowsAndChangesNothing_ForALevelOutOfRange(int level)
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        var classId = await AddClassAsync(db, seed, "5A");

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => Rollovers(db).RollClassInstanceForwardAsync(classId, seed.TargetYearId, "6A", DefaultName, level));

        await using var context = db.CreateContext();
        Assert.Equal(ClassInstanceStatus.Active, (await context.ClassInstances.SingleAsync()).Status);
    }

    [Theory]
    [InlineData("5A", null, null)]
    [InlineData("1/2", 1, 2)]
    [InlineData("Igel", 12, 13)]
    [InlineData("Igel", 13, 13)]
    public async Task GetClassRolloverStatesAsync_SuggestsTheNextLevel_OnlyForAStoredOne(string name, int? stored, int? suggested)
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        await AddClassAsync(db, seed, name, stored);

        var state = Assert.Single(await Rollovers(db).GetClassRolloverStatesAsync(seed.YearId, seed.TargetYearId));

        Assert.Equal(suggested, state.SuggestedGradeLevelOverride);
    }
}
