using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

/// <summary>Creating, changing, removing and reading the layouts that a subject has for single grade levels.</summary>
public class LevelLayoutTests
{
    private const string DefaultName = "Overall";

    private static readonly DateTime Start = new(2026, 7, 15, 10, 0, 0);

    private static SubjectService Service(SqliteTestDatabase db, DateTime? now = null) =>
        new(db.CreateContextFactory(), new FixedClock(now ?? Start));

    private static BucketTemplateDraft T(string name, decimal weight, params BucketTemplateDraft[] children) =>
        new(null, name, weight, IsArchived: false, children.Length == 0 ? null : children);

    /// <summary>The default layout "Main", and for level 2 "Oral" (50, with "Poem" and "Talk") and "Written" (50).</summary>
    private static async Task<int> CreateAsync(SqliteTestDatabase db) =>
        (await Service(db).CreateSubjectAsync("Subject A", "SA", [T("Main", 100m)],
            [new LevelLayoutDraft(2, [T("Oral", 50m, T("Poem", 40m), T("Talk", 60m)), T("Written", 50m)])])).Id;

    private static readonly string[] Stored =
        ["- Main 100 1", "2 Oral 50 1", "2 Oral > Poem 40 2", "2 Oral > Talk 60 3", "2 Written 50 4"];

    /// <summary>The stored templates: level, path, weight, sort order and whether archived.</summary>
    private static async Task<List<string>> ReadAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        var templates = await context.BucketTemplates.AsNoTracking().ToListAsync();
        return [.. templates.GroupBy(t => t.GradeLevel).OrderBy(g => g.Key ?? 0).SelectMany(layout =>
            BucketTree.Flatten(BucketTree.Build(layout, t => t.Id, t => t.ParentId, t => t.SortOrder, t => t.Name))
                .Select(n => $"{layout.Key?.ToString(CultureInfo.InvariantCulture) ?? "-"} {n.Path} {n.Item.Weight:0} {n.Item.SortOrder}{(n.Item.ArchivedOn is null ? string.Empty : " archived")}"))];
    }

    private static async Task<SubjectDetails> DetailsAsync(SqliteTestDatabase db, int subjectId) =>
        (await Service(db).GetSubjectForEditAsync(subjectId, DefaultName))!;

    /// <summary>The drafts a form would send back, each changed by <paramref name="change"/>.</summary>
    private static BucketTemplateDraft[] Drafts(
        IReadOnlyList<BucketTemplateDetails> templates, Func<BucketTemplateDetails, BucketTemplateDraft, BucketTemplateDraft>? change = null) =>
        [.. templates.Select(t =>
        {
            var draft = new BucketTemplateDraft(t.Id, t.Name, t.Weight, t.IsArchived, Drafts(t.Children ?? [], change));
            return change is null ? draft : change(t, draft);
        })];

    private static BucketTemplateDraft[] Archived(IReadOnlyList<BucketTemplateDetails> templates) =>
        Drafts(templates, (_, draft) => draft with { IsArchived = true });

    private static Task SaveAsync(
        SqliteTestDatabase db, int subjectId, SubjectDetails details, DateTime now, params LevelLayoutDraft[] levels) =>
        Service(db, now).UpdateSubjectAsync(subjectId, "Subject A", "SA", Drafts(details.Templates), levels);

    private static IEnumerable<BucketTemplateDetails> All(IEnumerable<BucketTemplateDetails> templates) =>
        templates.SelectMany(t => All(t.Children ?? []).Prepend(t));

    [Fact]
    public async Task CreateSubjectAsync_StoresEachLayoutApart_WithItsOwnOrder()
    {
        using var db = new SqliteTestDatabase();

        var subjectId = await CreateAsync(db);

        Assert.Equal(Stored, await ReadAsync(db));
        var details = await DetailsAsync(db, subjectId);
        Assert.Equal(["Main"], details.Templates.Select(t => t.Name));
        var level = Assert.Single(details.LevelLayouts);
        Assert.Equal(2, level.GradeLevel);
        Assert.Equal(["Oral", "Written"], level.Templates.Select(t => t.Name));
        Assert.Equal(["Poem", "Talk"], level.Templates[0].Children!.Select(t => t.Name));
        Assert.All(All(level.Templates), t => Assert.False(t.ArchivedWithLayout));
    }

    [Theory]
    [InlineData("levelTooLow")]
    [InlineData("levelTooHigh")]
    [InlineData("levelTwice")]
    [InlineData("total")]
    [InlineData("blankName")]
    [InlineData("id")]
    [InlineData("archived")]
    public async Task CreateSubjectAsync_ThrowsAndSavesNothing_ForARejectedLevelLayout(string kind)
    {
        using var db = new SqliteTestDatabase();
        LevelLayoutDraft[] levels = kind switch
        {
            "levelTooLow" => [new(0, [T("A", 100m)])],
            "levelTooHigh" => [new(14, [T("A", 100m)])],
            "levelTwice" => [new(3, [T("A", 100m)]), new(3, [T("B", 100m)])],
            "total" => [new(3, [T("A", 90m)])],
            "blankName" => [new(3, [T(" ", 100m)])],
            "id" => [new(3, [T("A", 100m) with { Id = 7 }])],
            _ => [new(3, [T("A", 100m) with { IsArchived = true }])],
        };

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => Service(db).CreateSubjectAsync("Subject A", "SA", [T("Main", 100m)], levels));

        await using var context = db.CreateContext();
        Assert.Equal(0, await context.Subjects.CountAsync());
        Assert.Equal(0, await context.BucketTemplates.CountAsync());
    }

    [Fact]
    public async Task UpdateSubjectAsync_LeavesLevelTemplatesUnchanged_WithoutLevelLayouts()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var main = (await DetailsAsync(db, subjectId)).Templates[0];

        await Service(db).UpdateSubjectAsync(
            subjectId, "Subject A", "SA", [new BucketTemplateDraft(main.Id, "Renamed", 40m, false), T("New", 60m)]);

        Assert.Equal(["- Renamed 40 1", "- New 60 2", .. Stored[1..]], await ReadAsync(db));
    }

    [Fact]
    public async Task UpdateSubjectAsync_ChangesAndAddsLevelLayouts()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);
        var level = details.LevelLayouts[0];

        // "Written" comes first and "Talk" moves to the top; level 13 is new.
        var oral = Drafts(level.Templates)[0];
        await SaveAsync(db, subjectId, details, Start,
            new LevelLayoutDraft(13, [T("Exam", 100m)]),
            new LevelLayoutDraft(2,
            [
                Drafts(level.Templates)[1] with { Weight = 20m },
                oral with { Weight = 30m, Children = [oral.Children![0] with { Weight = 100m }] },
                oral.Children![1] with { Weight = 50m },
            ]));

        Assert.Equal(
            ["- Main 100 1", "2 Written 20 1", "2 Oral 30 2", "2 Oral > Poem 100 3", "2 Talk 50 4", "13 Exam 100 1"],
            await ReadAsync(db));
        Assert.Equal([2, 13], (await DetailsAsync(db, subjectId)).LevelLayouts.Select(l => l.GradeLevel));
    }

    [Theory]
    [InlineData("levelMissing")]
    [InlineData("templateMissing")]
    [InlineData("toDefault")]
    [InlineData("toOtherLevel")]
    [InlineData("fromDefault")]
    [InlineData("foreign")]
    [InlineData("duplicate")]
    [InlineData("levelTwice")]
    [InlineData("newArchived")]
    [InlineData("total")]
    [InlineData("levelOutOfRange")]
    public async Task UpdateSubjectAsync_ThrowsAndChangesNothing_ForARejectedLevelLayout(string kind)
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var other = (await Service(db).CreateSubjectAsync("Subject B", "SB", [T("Foreign", 100m)])).BucketTemplates.Single();
        var details = await DetailsAsync(db, subjectId);
        var main = Drafts(details.Templates)[0];
        var level = Drafts(details.LevelLayouts[0].Templates);
        var archivedWritten = level[1] with { IsArchived = true };
        var onlyOral = level[0] with { Weight = 100m };
        var before = await ReadAsync(db);

        (BucketTemplateDraft[] Main, LevelLayoutDraft[] Levels) save = kind switch
        {
            "levelMissing" => ([main], []),
            "templateMissing" => ([main], [new(2, [onlyOral])]),
            "toDefault" => ([main, archivedWritten], [new(2, [onlyOral])]),
            "toOtherLevel" => ([main], [new(2, [onlyOral]), new(3, [level[1] with { Weight = 100m }])]),
            "fromDefault" => ([T("New", 100m)], [new(2, [.. level, main with { IsArchived = true }])]),
            "foreign" => ([main], [new(2, [.. level, new BucketTemplateDraft(other.Id, "Foreign", 100m, true)])]),
            "duplicate" => ([main], [new(2, [.. level, archivedWritten])]),
            "levelTwice" => ([main], [new(2, level), new(2, level)]),
            "newArchived" => ([main], [new(2, [.. level, T("New", 10m) with { IsArchived = true }])]),
            "total" => ([main], [new(2, [level[0], level[1] with { Weight = 40m }])]),
            _ => ([main], [new(2, level), new(14, [T("New", 100m)])]),
        };

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => Service(db).UpdateSubjectAsync(subjectId, "Renamed", "RN", save.Main, save.Levels));

        Assert.Equal(before, await ReadAsync(db));
        Assert.Equal("Subject A", (await DetailsAsync(db, subjectId)).Name);
    }

    [Fact]
    public async Task UpdateSubjectAsync_Throws_WhenALevelTemplateIsSentAsDefault_WithoutLevelLayouts()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);
        var written = Drafts(details.LevelLayouts[0].Templates)[1] with { IsArchived = true };

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => Service(db).UpdateSubjectAsync(subjectId, "Subject A", "SA", [.. Drafts(details.Templates), written]));

        Assert.Equal(Stored, await ReadAsync(db));
    }

    [Fact]
    public async Task UpdateSubjectAsync_NamesTheGradeLevelAndNoTemplate_WhenALevelLayoutIsInvalid()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);
        var level = Drafts(details.LevelLayouts[0].Templates, (t, draft) => draft with { Name = "Secret", Weight = 30m });

        var exception = await Assert.ThrowsAsync<InvariantViolationException>(
            () => SaveAsync(db, subjectId, details, Start, new LevelLayoutDraft(2, level)));

        Assert.Contains($"grade level 2 of subject {subjectId}", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateSubjectAsync_RemovesAndRestoresALevelLayout_AsItWasStored()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);

        // Every other change to the removed level is ignored, even one that could not be saved: names, weights, order
        // and parents.
        var oral = Archived(details.LevelLayouts[0].Templates)[0];
        var written = Archived(details.LevelLayouts[0].Templates)[1];
        await SaveAsync(db, subjectId, details, Start.AddDays(1), new LevelLayoutDraft(2,
            [oral.Children![0] with { Name = "  ", Weight = 0.5m }, written with { Weight = 300m, Children = [oral with { Children = [oral.Children[1]] }] }]));

        Assert.Equal([Stored[0], .. Stored[1..].Select(row => row + " archived")], await ReadAsync(db));
        var removed = await DetailsAsync(db, subjectId);
        var templates = Assert.Single(removed.LevelLayouts).Templates;
        Assert.All(All(templates), t => Assert.True(t.ArchivedWithLayout));
        Assert.All(templates[0].Children!, t => Assert.True(t.ArchivedWithParent));

        await SaveAsync(db, subjectId, removed, Start.AddDays(2), new LevelLayoutDraft(2,
            Drafts(templates, (t, draft) => draft with { IsArchived = !t.ArchivedWithLayout })));

        Assert.Equal(Stored, await ReadAsync(db));
        Assert.All(All((await DetailsAsync(db, subjectId)).LevelLayouts[0].Templates), t => Assert.False(t.ArchivedWithLayout));
    }

    // "Written" is archived by hand and "Oral" raised to 100 in the save that removes the level: both keep 50.
    [Fact]
    public async Task UpdateSubjectAsync_KeepsTheWeightsOfARemovedLayout_WhenItWasEditedInTheSameSave()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);

        await SaveAsync(db, subjectId, details, Start.AddDays(1), new LevelLayoutDraft(2,
            Drafts(details.LevelLayouts[0].Templates, (t, draft) =>
                draft with { IsArchived = true, Weight = t.Name == "Oral" ? 100m : t.Weight })));

        var removed = await DetailsAsync(db, subjectId);
        var templates = removed.LevelLayouts[0].Templates;
        Assert.Equal([50m, 50m], templates.Select(t => t.Weight));
        Assert.All(templates, t => Assert.True(t.ArchivedWithLayout));

        await SaveAsync(db, subjectId, removed, Start.AddDays(2), new LevelLayoutDraft(2,
            Drafts(templates, (t, draft) => draft with { IsArchived = !t.ArchivedWithLayout })));
        Assert.Equal(Stored, await ReadAsync(db));
    }

    // The removal is a minute later, at the same moment, or earlier, because the clock was set back.
    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-60)]
    public async Task UpdateSubjectAsync_KeepsAnEarlierArchivedTemplateApart_WhenTheLayoutIsRemoved(int minutesLater)
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);
        await SaveAsync(db, subjectId, details, Start, new LevelLayoutDraft(2,
            Drafts(details.LevelLayouts[0].Templates, (t, draft) => t.Name switch
            {
                "Written" => draft with { IsArchived = true },
                "Oral" => draft with { Weight = 100m },
                _ => draft,
            })));

        details = await DetailsAsync(db, subjectId);
        Assert.All(All(details.LevelLayouts[0].Templates), t => Assert.False(t.ArchivedWithLayout));
        await SaveAsync(db, subjectId, details, Start.AddMinutes(minutesLater),
            new LevelLayoutDraft(2, Archived(details.LevelLayouts[0].Templates)));

        var templates = (await DetailsAsync(db, subjectId)).LevelLayouts[0].Templates;
        Assert.Equal(["Oral", "Poem", "Talk"], All(templates).Where(t => t.ArchivedWithLayout).Select(t => t.Name));
        Assert.Equal(100m, templates.Single(t => t.Name == "Oral").Weight);
    }

    [Fact]
    public async Task UpdateSubjectAsync_ChangesNothing_ForALevelThatIsAlreadyRemoved_OrWasNeverStored()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);
        await SaveAsync(db, subjectId, details, Start.AddDays(1), new LevelLayoutDraft(2, Archived(details.LevelLayouts[0].Templates)));
        details = await DetailsAsync(db, subjectId);

        await SaveAsync(db, subjectId, details, Start.AddDays(2),
            new LevelLayoutDraft(2, Archived(details.LevelLayouts[0].Templates)), new LevelLayoutDraft(3, []));

        await using var context = db.CreateContext();
        Assert.Equal([Start.AddDays(1)], await context.BucketTemplates.Where(t => t.GradeLevel != null).Select(t => t.ArchivedOn!.Value).Distinct().ToListAsync());
        Assert.Equal(5, await context.BucketTemplates.CountAsync());
    }

    [Fact]
    public async Task UpdateSubjectAsync_RefusesAnEmptyDefaultLayout_EvenWithALevelLayout()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        var details = await DetailsAsync(db, subjectId);

        await Assert.ThrowsAsync<InvariantViolationException>(() => Service(db).UpdateSubjectAsync(
            subjectId, "Subject A", "SA", Archived(details.Templates), [new LevelLayoutDraft(2, Drafts(details.LevelLayouts[0].Templates))]));

        Assert.Equal(Stored, await ReadAsync(db));
    }

    [Fact]
    public async Task GetSubjectForEditAsync_ReturnsTheUnsavedDefault_ForASubjectWithOnlyALevelLayout()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await CreateAsync(db);
        await using (var context = db.CreateContext())
        {
            await context.BucketTemplates.Where(t => t.GradeLevel == null).ExecuteDeleteAsync();
        }

        var details = await DetailsAsync(db, subjectId);

        var template = Assert.Single(details.Templates);
        Assert.Equal((null, DefaultName, 100m), (template.Id, template.Name, template.Weight));
        Assert.Single(details.LevelLayouts);
    }
}
