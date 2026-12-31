using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

public class SubjectServiceTests
{
    private static readonly FixedClock Clock = new(new DateTime(2026, 8, 15, 10, 0, 0));

    private static IReadOnlyList<BucketTemplateDraft> DefaultLayout => BucketTemplateLayout.CreateDefault("Noten");

    private static async Task<int> SubjectCountAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        return await context.Subjects.CountAsync();
    }

    [Fact]
    public async Task CreateSubjectAsync_CreatesActiveSubject_WithTrimmedValuesAndDefaultTemplate()
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        var created = await service.CreateSubjectAsync("  Test Subject ", " TS ", DefaultLayout);

        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().Include(s => s.BucketTemplates).SingleAsync();
        Assert.Equal(created.Id, subject.Id);
        Assert.Equal("Test Subject", subject.Name);
        Assert.Equal("TS", subject.ShortCode);
        Assert.True(subject.IsActive);
        var template = Assert.Single(subject.BucketTemplates);
        Assert.Equal("Noten", template.Name);
        Assert.Equal(100m, template.Weight);
        Assert.Equal(1, template.SortOrder);
        Assert.Null(template.ArchivedOn);
    }

    [Theory]
    [InlineData("", "TS")]
    [InlineData("   ", "TS")]
    [InlineData("Test Subject", "")]
    [InlineData("Test Subject", "  ")]
    public async Task CreateSubjectAsync_Throws_ForEmptyNameOrShortCode(string name, string shortCode)
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(() => service.CreateSubjectAsync(name, shortCode, DefaultLayout));

        Assert.Equal(0, await SubjectCountAsync(db));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateSubjectAsync_Throws_ForTooLongNameOrShortCode(bool tooLongName)
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);
        var name = tooLongName ? new string('a', SubjectService.MaxNameLength + 1) : "Test Subject";
        var shortCode = tooLongName ? "TS" : new string('a', SubjectService.MaxShortCodeLength + 1);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.CreateSubjectAsync(name, shortCode, DefaultLayout));

        Assert.Equal(0, await SubjectCountAsync(db));
    }

    [Fact]
    public async Task CreateSubjectAsync_Succeeds_AtMaxLengths()
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);
        var name = new string('a', SubjectService.MaxNameLength);
        var shortCode = new string('b', SubjectService.MaxShortCodeLength);

        await service.CreateSubjectAsync(name, shortCode, DefaultLayout);

        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().SingleAsync();
        Assert.Equal(name, subject.Name);
        Assert.Equal(shortCode, subject.ShortCode);
    }

    private static async Task<int> SeedSubjectAsync(SqliteTestDatabase db, string name = "Testfach", string shortCode = "TF")
    {
        await using var context = db.CreateContext();
        var subject = new Subject { Name = name, ShortCode = shortCode };
        context.Subjects.Add(subject);
        await context.SaveChangesAsync();
        return subject.Id;
    }

    [Fact]
    public async Task UpdateSubjectAsync_PersistsTrimmedNameAndShortCode_ForExistingSubject()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(id, "  Neues Fach ", " NF ", DefaultLayout);

        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().SingleAsync();
        Assert.Equal(id, subject.Id);
        Assert.Equal("Neues Fach", subject.Name);
        Assert.Equal("NF", subject.ShortCode);
    }

    [Fact]
    public async Task UpdateSubjectAsync_LeavesBucketTemplatesUnchanged_ForSubjectWithTemplates()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var written = new BucketTemplate { SubjectId = id, Name = "Written", Weight = 100m, SortOrder = 1 };
        await using (var seed = db.CreateContext())
        {
            seed.BucketTemplates.Add(written);
            await seed.SaveChangesAsync();
        }

        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(id, "Neues Fach", "NF", [new BucketTemplateDraft(written.Id, "Written", 100m, IsArchived: false)]);

        await using var verify = db.CreateContext();
        var template = await verify.BucketTemplates.AsNoTracking().SingleAsync();
        Assert.Equal(id, template.SubjectId);
        Assert.Equal("Written", template.Name);
        Assert.Equal(100m, template.Weight);
        Assert.Equal(1, template.SortOrder);
    }

    [Fact]
    public async Task UpdateSubjectAsync_Succeeds_ForSubjectUsedInClosedYearWithoutAuditEntries()
    {
        var clock = new FixedClock(new DateTime(2026, 8, 15, 10, 0, 0));
        using var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(clock));
        var seed = await GradeSheetSeed.CreateAsync(db);
        await seed.SetYearStatusAsync(SchoolYearStatus.Closed);
        int subjectId;
        await using (var read = db.CreateContext())
        {
            subjectId = await read.Subjects.Select(s => s.Id).SingleAsync();
        }

        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(subjectId, "Neues Fach", "NF", DefaultLayout);

        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().SingleAsync();
        Assert.Equal("Neues Fach", subject.Name);
        Assert.Equal("NF", subject.ShortCode);
        Assert.Empty(await verify.AuditEntries.ToListAsync());
    }

    [Fact]
    public async Task UpdateSubjectAsync_Throws_ForUnknownSubject()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(() => service.UpdateSubjectAsync(id + 1, "Neues Fach", "NF", DefaultLayout));

        Assert.Equal(1, await SubjectCountAsync(db));
        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().SingleAsync();
        Assert.Equal("Testfach", subject.Name);
    }

    [Theory]
    [InlineData("", "NF")]
    [InlineData("   ", "NF")]
    [InlineData("Neues Fach", "")]
    [InlineData("Neues Fach", "  ")]
    public async Task UpdateSubjectAsync_Throws_ForEmptyNameOrShortCode(string name, string shortCode)
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(() => service.UpdateSubjectAsync(id, name, shortCode, DefaultLayout));

        await AssertUnchangedAsync(db);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateSubjectAsync_Throws_ForTooLongNameOrShortCode(bool tooLongName)
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);
        var name = tooLongName ? new string('a', SubjectService.MaxNameLength + 1) : "Neues Fach";
        var shortCode = tooLongName ? "NF" : new string('b', SubjectService.MaxShortCodeLength + 1);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.UpdateSubjectAsync(id, name, shortCode, DefaultLayout));

        await AssertUnchangedAsync(db);
    }

    [Fact]
    public async Task UpdateSubjectAsync_Succeeds_AtMaxLengths()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);
        var name = new string('a', SubjectService.MaxNameLength);
        var shortCode = new string('b', SubjectService.MaxShortCodeLength);

        await service.UpdateSubjectAsync(id, name, shortCode, DefaultLayout);

        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().SingleAsync();
        Assert.Equal(name, subject.Name);
        Assert.Equal(shortCode, subject.ShortCode);
    }

    [Fact]
    public async Task GetSubjectForEditAsync_ReturnsSubject_ForExistingId()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db, "Testfach", "TF");
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        var subject = await service.GetSubjectForEditAsync(id, "Noten");

        Assert.NotNull(subject);
        Assert.Equal(id, subject.Id);
        Assert.Equal("Testfach", subject.Name);
        Assert.Equal("TF", subject.ShortCode);
    }

    [Fact]
    public async Task GetSubjectForEditAsync_ReturnsNull_ForUnknownId()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        Assert.Null(await service.GetSubjectForEditAsync(id + 1, "Noten"));
    }

    private static BucketTemplateDraft Active(string name, decimal weight, int? id = null) => new(id, name, weight, IsArchived: false);

    private static async Task<List<BucketTemplate>> SeedTemplatesAsync(
        SqliteTestDatabase db, int subjectId, params (string Name, decimal Weight, DateTime? ArchivedOn)[] templates)
    {
        await using var context = db.CreateContext();
        var rows = templates
            .Select((t, i) => new BucketTemplate { SubjectId = subjectId, Name = t.Name, Weight = t.Weight, SortOrder = i + 1, ArchivedOn = t.ArchivedOn })
            .ToList();
        context.BucketTemplates.AddRange(rows);
        await context.SaveChangesAsync();
        return rows;
    }

    private static async Task<List<BucketTemplate>> ReadTemplatesAsync(SqliteTestDatabase db)
    {
        await using var verify = db.CreateContext();
        return await verify.BucketTemplates.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();
    }

    private static async Task AssertTemplatesUnchangedAsync(SqliteTestDatabase db, List<BucketTemplate> seeded)
    {
        var stored = await ReadTemplatesAsync(db);
        Assert.Equal(
            seeded.OrderBy(t => t.Id).Select(t => (t.Id, t.Name, t.Weight, t.SortOrder, t.ArchivedOn)),
            stored.OrderBy(t => t.Id).Select(t => (t.Id, t.Name, t.Weight, t.SortOrder, t.ArchivedOn)));
    }

    [Fact]
    public async Task CreateSubjectAsync_PersistsSplitTemplates_InListOrder()
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.CreateSubjectAsync("Mathe", "MA", [Active("Schriftlich", 60m), Active(" Muendlich ", 40m)]);

        var templates = await ReadTemplatesAsync(db);
        Assert.Equal(["Schriftlich", "Muendlich"], templates.Select(t => t.Name));
        Assert.Equal([60m, 40m], templates.Select(t => t.Weight));
        Assert.Equal([1, 2], templates.Select(t => t.SortOrder));
        Assert.All(templates, t => Assert.Null(t.ArchivedOn));
    }

    [Fact]
    public async Task UpdateSubjectAsync_Throws_ForALayoutWithSubcategories()
    {
        using var db = new SqliteTestDatabase();
        var subjectId = await SeedSubjectAsync(db);
        var seeded = await SeedTemplatesAsync(db, subjectId, ("Oral", 100m, null));
        await using (var context = db.CreateContext())
        {
            context.Add(new BucketTemplate { SubjectId = subjectId, ParentId = seeded[0].Id, Name = "Poem", Weight = 100m, SortOrder = 2 });
            await context.SaveChangesAsync();
        }

        var before = await ReadTemplatesAsync(db);

        var error = await Assert.ThrowsAsync<InvariantViolationException>(() => new SubjectService(db.CreateContextFactory(), Clock)
            .UpdateSubjectAsync(subjectId, "Renamed", "RN", [Active("Oral", 100m, before[0].Id), Active("Poem", 100m, before[1].Id) with { IsArchived = true }]));

        Assert.Contains("this version cannot edit", error.Message, StringComparison.Ordinal);
        await AssertTemplatesUnchangedAsync(db, before);
        await using var verify = db.CreateContext();
        Assert.NotEqual("Renamed", (await verify.Subjects.SingleAsync()).Name);
    }

    private static IReadOnlyList<BucketTemplateDraft> InvalidLayout(string kind) => kind switch
    {
        "empty" => [],
        "sum90" => [Active("A", 90m)],
        "zero" => [Active("A", 100m), Active("B", 0m)],
        "fraction" => [Active("A", 40.5m), Active("B", 59.5m)],
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory]
    [InlineData("empty")]
    [InlineData("sum90")]
    [InlineData("zero")]
    [InlineData("fraction")]
    public async Task CreateSubjectAsync_ThrowsAndSavesNothing_ForInvalidLayout(string kind)
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(() => service.CreateSubjectAsync("Mathe", "MA", InvalidLayout(kind)));

        Assert.Equal(0, await SubjectCountAsync(db));
        Assert.Empty(await ReadTemplatesAsync(db));
    }

    [Fact]
    public async Task CreateSubjectAsync_ThrowsAndSavesNothing_ForDraftWithId()
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.CreateSubjectAsync("Mathe", "MA", [Active("A", 100m, id: 5)]));

        Assert.Equal(0, await SubjectCountAsync(db));
        Assert.Empty(await ReadTemplatesAsync(db));
    }

    [Fact]
    public async Task CreateSubjectAsync_ThrowsAndSavesNothing_ForArchivedNewDraft()
    {
        using var db = new SqliteTestDatabase();
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.CreateSubjectAsync("Mathe", "MA", [Active("A", 100m), new BucketTemplateDraft(null, "B", 0m, IsArchived: true)]));

        Assert.Equal(0, await SubjectCountAsync(db));
        Assert.Empty(await ReadTemplatesAsync(db));
    }

    [Fact]
    public async Task GetSubjectForEditAsync_ReturnsUnsavedDefault_ForSubjectWithoutTemplates()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        var subject = await service.GetSubjectForEditAsync(id, "Noten");

        var draft = Assert.Single(subject!.Templates);
        Assert.Null(draft.Id);
        Assert.Equal("Noten", draft.Name);
        Assert.Equal(100m, draft.Weight);
        Assert.False(draft.IsArchived);
        Assert.Empty(await ReadTemplatesAsync(db));
    }

    [Fact]
    public async Task GetSubjectForEditAsync_ReturnsTemplatesInSortOrder_ArchivedIncluded()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        await using (var seed = db.CreateContext())
        {
            seed.BucketTemplates.AddRange(
                new BucketTemplate { SubjectId = id, Name = "Third", Weight = 20m, SortOrder = 3 },
                new BucketTemplate { SubjectId = id, Name = "First", Weight = 80m, SortOrder = 1 },
                new BucketTemplate { SubjectId = id, Name = "Second", Weight = 50m, SortOrder = 2, ArchivedOn = Clock.Now });
            await seed.SaveChangesAsync();
        }

        var service = new SubjectService(db.CreateContextFactory(), Clock);

        var subject = await service.GetSubjectForEditAsync(id, "Noten");

        Assert.Equal(["First", "Second", "Third"], subject!.Templates.Select(t => t.Name));
        Assert.Equal([false, true, false], subject.Templates.Select(t => t.IsArchived));
        Assert.All(subject.Templates, t => Assert.NotNull(t.Id));
    }

    [Fact]
    public async Task UpdateSubjectAsync_AddsDefaultTemplate_ForSubjectWithoutTemplatesOnFirstSave()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(id, "Testfach", "TF", DefaultLayout);

        var template = Assert.Single(await ReadTemplatesAsync(db));
        Assert.Equal(id, template.SubjectId);
        Assert.Equal("Noten", template.Name);
        Assert.Equal(100m, template.Weight);
        Assert.Equal(1, template.SortOrder);
        Assert.Null(template.ArchivedOn);
    }

    [Fact]
    public async Task UpdateSubjectAsync_RenamesReweightsAndReordersTemplates_KeepingIds()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var seeded = await SeedTemplatesAsync(db, id, ("Written", 60m, null), ("Oral", 40m, null));
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(id, "Testfach", "TF", [Active(" Mündlich ", 30m, seeded[1].Id), Active("Klausur", 70m, seeded[0].Id)]);

        var stored = await ReadTemplatesAsync(db);
        Assert.Equal([seeded[1].Id, seeded[0].Id], stored.Select(t => t.Id));
        Assert.Equal(["Mündlich", "Klausur"], stored.Select(t => t.Name));
        Assert.Equal([30m, 70m], stored.Select(t => t.Weight));
        Assert.Equal([1, 2], stored.Select(t => t.SortOrder));
    }

    [Fact]
    public async Task UpdateSubjectAsync_AddsNewTemplate_WhenSplittingWeight()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var seeded = await SeedTemplatesAsync(db, id, ("Noten", 100m, null));
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(id, "Testfach", "TF", [Active("Noten", 70m, seeded[0].Id), Active("Mitarbeit", 30m)]);

        var stored = await ReadTemplatesAsync(db);
        Assert.Equal(2, stored.Count);
        Assert.Equal(seeded[0].Id, stored[0].Id);
        Assert.Equal(70m, stored[0].Weight);
        Assert.Equal("Mitarbeit", stored[1].Name);
        Assert.Equal(30m, stored[1].Weight);
        Assert.Equal(2, stored[1].SortOrder);
        Assert.Null(stored[1].ArchivedOn);
    }

    [Fact]
    public async Task UpdateSubjectAsync_ArchivesTemplateWithClockTime_KeepingTheRow()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var seeded = await SeedTemplatesAsync(db, id, ("Written", 100m, null), ("Oral", 0m, null));
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(id, "Testfach", "TF", [Active("Written", 100m, seeded[0].Id), new BucketTemplateDraft(seeded[1].Id, "Oral", 0m, IsArchived: true)]);

        var stored = await ReadTemplatesAsync(db);
        Assert.Equal(2, stored.Count);
        Assert.Null(stored[0].ArchivedOn);
        Assert.Equal(Clock.Now, stored[1].ArchivedOn);
    }

    [Fact]
    public async Task UpdateSubjectAsync_KeepsOriginalArchivedOn_WhenTemplateStaysArchived()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var seeded = await SeedTemplatesAsync(db, id, ("Written", 100m, null), ("Oral", 0m, null));
        var clock = new FixedClock(new DateTime(2026, 8, 15, 10, 0, 0));
        var service = new SubjectService(db.CreateContextFactory(), clock);
        var layout = new[] { Active("Written", 100m, seeded[0].Id), new BucketTemplateDraft(seeded[1].Id, "Oral", 0m, IsArchived: true) };
        await service.UpdateSubjectAsync(id, "Testfach", "TF", layout);
        var archivedOn = clock.Now;

        clock.Now = archivedOn.AddDays(30);
        await service.UpdateSubjectAsync(id, "Testfach", "TF", layout);

        var stored = await ReadTemplatesAsync(db);
        Assert.Equal(archivedOn, stored[1].ArchivedOn);
    }

    [Fact]
    public async Task UpdateSubjectAsync_RestoresArchivedTemplate_ClearingArchivedOn()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var seeded = await SeedTemplatesAsync(db, id, ("Written", 60m, null), ("Oral", 40m, Clock.Now));
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(id, "Testfach", "TF", [Active("Written", 60m, seeded[0].Id), Active("Oral", 40m, seeded[1].Id)]);

        var stored = await ReadTemplatesAsync(db);
        Assert.All(stored, t => Assert.Null(t.ArchivedOn));
    }

    [Fact]
    public async Task UpdateSubjectAsync_KeepsNonWholeWeight_ForArchivedTemplate()
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var seeded = await SeedTemplatesAsync(db, id, ("Written", 66.5m, null), ("Oral", 33.5m, Clock.Now));
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(
            () => service.UpdateSubjectAsync(id, "Testfach", "TF", [Active("Written", 66.5m, seeded[0].Id), new BucketTemplateDraft(seeded[1].Id, "Oral", 33.5m, IsArchived: true)]));
        await service.UpdateSubjectAsync(id, "Testfach", "TF", [Active("Written", 100m, seeded[0].Id), new BucketTemplateDraft(seeded[1].Id, "Oral", 33.5m, IsArchived: true)]);

        var stored = await ReadTemplatesAsync(db);
        Assert.Equal(100m, stored[0].Weight);
        Assert.Equal(33.5m, stored[1].Weight);
        Assert.NotNull(stored[1].ArchivedOn);
    }

    [Theory]
    [InlineData("lastArchived")]
    [InlineData("sum90")]
    [InlineData("zero")]
    [InlineData("fraction")]
    [InlineData("otherSubject")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("newArchived")]
    public async Task UpdateSubjectAsync_Throws_AndLeavesSubjectAndTemplatesUnchanged_ForRejectedLayout(string kind)
    {
        using var db = new SqliteTestDatabase();
        var id = await SeedSubjectAsync(db);
        var otherId = await SeedSubjectAsync(db, "Anderes", "AN");
        var seeded = await SeedTemplatesAsync(db, id, ("Written", 60m, null), ("Oral", 40m, null));
        var foreign = (await SeedTemplatesAsync(db, otherId, ("Foreign", 100m, null)))[0];
        seeded.Add(foreign);
        var (a, b) = (seeded[0], seeded[1]);
        IReadOnlyList<BucketTemplateDraft> layout = kind switch
        {
            "lastArchived" => [new(a.Id, "Written", 60m, true), new(b.Id, "Oral", 40m, true)],
            "sum90" => [Active("Written", 50m, a.Id), Active("Oral", 40m, b.Id)],
            "zero" => [Active("Written", 100m, a.Id), Active("Oral", 0m, b.Id)],
            "fraction" => [Active("Written", 60.5m, a.Id), Active("Oral", 39.5m, b.Id)],
            "otherSubject" => [Active("Written", 60m, a.Id), Active("Oral", 40m, b.Id), new(foreign.Id, "Foreign", 100m, true)],
            "missing" => [Active("Written", 100m, a.Id)],
            "duplicate" => [Active("Written", 60m, a.Id), Active("Oral", 40m, b.Id), new(a.Id, "Written", 0m, true)],
            "newArchived" => [Active("Written", 60m, a.Id), Active("Oral", 40m, b.Id), new(null, "New", 0m, true)],
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await Assert.ThrowsAsync<InvariantViolationException>(() => service.UpdateSubjectAsync(id, "Neuer Name", "NN", layout));

        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().SingleAsync(s => s.Id == id);
        Assert.Equal("Testfach", subject.Name);
        Assert.Equal("TF", subject.ShortCode);
        await AssertTemplatesUnchangedAsync(db, seeded);
    }

    [Fact]
    public async Task UpdateSubjectAsync_LeavesExistingGradeBucketsUnchanged_WhenTemplatesChange()
    {
        using var db = new SqliteTestDatabase();
        var seed = await GradeSheetSeed.CreateAsync(db);
        int subjectId;
        await using (var read = db.CreateContext())
        {
            subjectId = await read.Subjects.Select(s => s.Id).SingleAsync();
        }

        var seeded = await SeedTemplatesAsync(db, subjectId, ("Written", 100m, null));
        var service = new SubjectService(db.CreateContextFactory(), Clock);

        await service.UpdateSubjectAsync(subjectId, "Testkunde", "TK", [Active("Klausur", 70m, seeded[0].Id), Active("Mitarbeit", 30m)]);

        await using var verify = db.CreateContext();
        var bucket = await verify.GradeBuckets.AsNoTracking().SingleAsync();
        Assert.Equal(seed.BucketId, bucket.Id);
        Assert.Equal("Written", bucket.Name);
        Assert.Equal(100m, bucket.Weight);
        Assert.Equal(1, bucket.SortOrder);
    }

    [Fact]
    public async Task UpdateSubjectAsync_ChangesTemplatesOfSubjectUsedInClosedYear_WithoutClosedYearExceptionOrAudit()
    {
        var clock = new FixedClock(new DateTime(2026, 8, 15, 10, 0, 0));
        using var db = new SqliteTestDatabase(new ClosedYearAuditInterceptor(clock));
        var seed = await GradeSheetSeed.CreateAsync(db);
        int subjectId;
        await using (var read = db.CreateContext())
        {
            subjectId = await read.Subjects.Select(s => s.Id).SingleAsync();
        }

        var seeded = await SeedTemplatesAsync(db, subjectId, ("Written", 100m, null));
        await seed.SetYearStatusAsync(SchoolYearStatus.Closed);
        var service = new SubjectService(db.CreateContextFactory(), clock);

        await service.UpdateSubjectAsync(subjectId, "Testkunde", "TK", [Active("Klausur", 70m, seeded[0].Id), Active("Mitarbeit", 30m)]);

        var stored = await ReadTemplatesAsync(db);
        Assert.Equal(["Klausur", "Mitarbeit"], stored.Select(t => t.Name));
        await using var verify = db.CreateContext();
        Assert.Empty(await verify.AuditEntries.ToListAsync());
        var bucket = await verify.GradeBuckets.AsNoTracking().SingleAsync();
        Assert.Equal("Written", bucket.Name);
        Assert.Equal(100m, bucket.Weight);
    }

    private static async Task AssertUnchangedAsync(SqliteTestDatabase db)
    {
        await using var verify = db.CreateContext();
        var subject = await verify.Subjects.AsNoTracking().SingleAsync();
        Assert.Equal("Testfach", subject.Name);
        Assert.Equal("TF", subject.ShortCode);
    }
}
