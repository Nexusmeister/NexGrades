using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Subjects;

public class SubjectDetailViewModelTests
{
    private static SubjectDetailViewModel Create(LockTestEnvironment env) =>
        new(FakeNavigationService.Create(), env.Snackbar, new SubjectService(env.Factory, env.Clock), null!,
            new SubjectClassAssigner(new SubjectAssignmentService(env.Factory, env.Clock), new FakeSelectItemsDialog(null), env.Snackbar, NullLogger<SubjectClassAssigner>.Instance),
            NullLogger<SubjectDetailViewModel>.Instance);

    private static async Task<int> CountSubjectsAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.Subjects.CountAsync();
    }

    private sealed class OpenableSubjectViewModel(LockTestEnvironment env, IContentDialogService dialogs)
        : SubjectDetailViewModel(FakeNavigationService.Create(), env.Snackbar, new SubjectService(env.Factory, env.Clock), dialogs,
            new SubjectClassAssigner(new SubjectAssignmentService(env.Factory, env.Clock), new FakeSelectItemsDialog(null), env.Snackbar, NullLogger<SubjectClassAssigner>.Instance),
            NullLogger<SubjectDetailViewModel>.Instance)
    {
        public Task OpenAsync(int? subjectId) => OnNavigatedToAsync(subjectId);

        public Task OpenWithoutParameterAsync() => OnNavigatedToAsync((object?)null);
    }

    private static async Task<int> SeedSubjectAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        var subject = new Subject { Name = "Mathematik", ShortCode = "Ma" };
        context.Subjects.Add(subject);
        await context.SaveChangesAsync();
        return subject.Id;
    }

    [Fact]
    public Task OnNavigatedToAsync_SetsAddState_WhenParameterIsNullAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);

        await viewModel.OpenWithoutParameterAsync();

        Assert.Equal("Add subject", viewModel.Title);
        Assert.False(viewModel.IsEditing);
        Assert.Equal(string.Empty, viewModel.Name);
        Assert.Equal(string.Empty, viewModel.ShortCode);
    });

    [Fact]
    public Task OnNavigatedToAsync_LoadsSubjectAndSetsEditState_ForExistingIdAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);

        await viewModel.OpenAsync(id);

        Assert.Equal("Edit subject", viewModel.Title);
        Assert.True(viewModel.IsEditing);
        Assert.Equal("Mathematik", viewModel.Name);
        Assert.Equal("Ma", viewModel.ShortCode);
    });

    [Fact]
    public Task OnNavigatedToAsync_ResetsToAddState_WhenOpenedAgainWithoutParameterAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);

        await viewModel.OpenWithoutParameterAsync();

        Assert.Equal("Add subject", viewModel.Title);
        Assert.False(viewModel.IsEditing);
        Assert.Equal(string.Empty, viewModel.Name);
        Assert.Equal(string.Empty, viewModel.ShortCode);
    });

    [Fact]
    public Task OnNavigatedToAsync_ShowsErrorAndStaysInAddState_ForUnknownIdAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);

        await viewModel.OpenAsync(999);

        Assert.False(viewModel.IsEditing);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_UpdatesTheSubjectInsteadOfAdding_WhenEditingAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.Name = "Mathe";
        viewModel.ShortCode = "M";

        await viewModel.SaveCommand.ExecuteAsync(null);

        await using var context = new AppDbContext(env.Options);
        var subject = await context.Subjects.AsNoTracking().SingleAsync();
        Assert.Equal(id, subject.Id);
        Assert.Equal("Mathe", subject.Name);
        Assert.Equal("M", subject.ShortCode);
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutPrompt_WhenEditedSubjectIsUnchangedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);

        Assert.True(await viewModel.CanLeaveAsync());
        Assert.Equal(0, fake.Shown);
    });

    [Theory]
    [InlineData("Mathe", "Ma")]
    [InlineData("Mathematik", "M")]
    public Task CanLeaveAsync_PromptsAndBlocks_WhenEditedSubjectIsChangedAsync(string name, string shortCode) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.Name = name;
        viewModel.ShortCode = shortCode;

        Assert.False(await viewModel.CanLeaveAsync());
        Assert.Equal(1, fake.Shown);
    });

    [Fact]
    public void MaxLengths_MatchTheService()
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);

        Assert.Equal(SubjectService.MaxNameLength, viewModel.MaxNameLength);
        Assert.Equal(SubjectService.MaxShortCodeLength, viewModel.MaxShortCodeLength);
    }

    [Fact]
    public Task SaveCommand_SavesTheSubject_ForNameAndShortCodeAtTheLimitAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var viewModel = Create(env);
        viewModel.Name = new string('a', SubjectService.MaxNameLength);
        viewModel.ShortCode = new string('b', SubjectService.MaxShortCodeLength);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, await CountSubjectsAsync(env));
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_ShowsErrorAndSavesNothing_WhenNameIsTooLongAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);
        viewModel.Name = new string('a', SubjectService.MaxNameLength + 1);
        viewModel.ShortCode = "TS";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(0, await CountSubjectsAsync(env));
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    private static async Task<(int SubjectId, List<BucketTemplate> Templates)> SeedSubjectWithTemplatesAsync(
        LockTestEnvironment env, params (string Name, decimal Weight, bool Archived)[] templates)
    {
        var subjectId = await SeedSubjectAsync(env);
        await using var context = new AppDbContext(env.Options);
        var rows = templates
            .Select((t, i) => new BucketTemplate
            {
                SubjectId = subjectId,
                Name = t.Name,
                Weight = t.Weight,
                SortOrder = i + 1,
                ArchivedOn = t.Archived ? new DateTime(2025, 9, 1) : null,
            })
            .ToList();
        context.BucketTemplates.AddRange(rows);
        await context.SaveChangesAsync();
        return (subjectId, rows);
    }

    private static async Task<List<BucketTemplate>> ReadTemplatesAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.BucketTemplates.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();
    }

    [Fact]
    public void Constructor_StartsInAddState_WithDefaultRow()
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));

        var viewModel = Create(env);

        Assert.False(viewModel.IsEditing);
        var row = Assert.Single(viewModel.Templates);
        Assert.Equal("Grades", row.Name);
        Assert.Equal("100", row.WeightText);
        Assert.Null(row.Id);
        Assert.Empty(viewModel.ArchivedTemplates);
        Assert.False(viewModel.HasTemplateIssue);
        Assert.Null(viewModel.TemplateIssueText);
    }

    [Fact]
    public Task OnNavigatedToAsync_ShowsDefaultRow_ForSubjectWithoutTemplatesAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);

        await viewModel.OpenAsync(id);

        var row = Assert.Single(viewModel.Templates);
        Assert.Equal("Grades", row.Name);
        Assert.Equal("100", row.WeightText);
        Assert.Empty(await ReadTemplatesAsync(env));
    });

    [Fact]
    public Task OnNavigatedToAsync_LoadsActiveAndArchivedTemplatesApartInOrderAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Written", 60m, false), ("Old", 10m, true), ("Oral", 40m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);

        await viewModel.OpenAsync(id);

        Assert.Equal(["Written", "Oral"], viewModel.Templates.Select(t => t.Name));
        Assert.Equal(["60", "40"], viewModel.Templates.Select(t => t.WeightText));
        Assert.Equal(["Old"], viewModel.ArchivedTemplates.Select(t => t.Name));
        Assert.True(viewModel.HasArchivedTemplates);
        Assert.False(viewModel.HasTemplateIssue);
    });

    [Fact]
    public Task SaveCommand_CreatesSubjectWithDefaultTemplate_WhenAddingAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var viewModel = Create(env);
        viewModel.Name = "Testfach";
        viewModel.ShortCode = "TF";

        await viewModel.SaveCommand.ExecuteAsync(null);

        var template = Assert.Single(await ReadTemplatesAsync(env));
        Assert.Equal("Grades", template.Name);
        Assert.Equal(100m, template.Weight);
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_PersistsEditedTemplates_AddRenameReorderArchiveAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, seeded) = await SeedSubjectWithTemplatesAsync(env, ("Written", 50m, false), ("Oral", 30m, false), ("Extra", 20m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.Templates[0].Name = "Exam";
        viewModel.ArchiveTemplateCommand.Execute(viewModel.Templates[2]);
        viewModel.AddTemplateCommand.Execute(null);
        viewModel.Templates[2].Name = "Project";
        viewModel.MoveTemplateUpCommand.Execute(viewModel.Templates[1]);
        viewModel.Templates[0].WeightText = "40";
        viewModel.Templates[1].WeightText = "59";
        viewModel.Templates[2].WeightText = "1";

        await viewModel.SaveCommand.ExecuteAsync(null);

        var stored = await ReadTemplatesAsync(env);
        Assert.Equal(["Oral", "Exam", "Project", "Extra"], stored.Select(t => t.Name));
        Assert.Equal([40m, 59m, 1m, 20m], stored.Select(t => t.Weight));
        Assert.Equal(seeded[1].Id, stored[0].Id);
        Assert.Equal(seeded[0].Id, stored[1].Id);
        Assert.Null(stored[0].ArchivedOn);
        Assert.NotNull(stored[3].ArchivedOn);
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    // The form does not show the layouts of grade levels yet, so it must leave them alone (decision record 0005).
    [Fact]
    public Task SaveCommand_KeepsTheLayoutOfAGradeLevelAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var subject = await new SubjectService(env.Factory, env.Clock).CreateSubjectAsync(
            "Test subject", "TS", [new(null, "Default", 100m, false)], [new(5, [new(null, "Level 5", 100m, false)])]);
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(subject.Id);
        Assert.Equal("Default", Assert.Single(viewModel.Templates).Name);

        viewModel.Templates[0].Name = "Renamed";
        await viewModel.SaveCommand.ExecuteAsync(null);

        var stored = await ReadTemplatesAsync(env);
        Assert.Equal(
            [("Level 5", 5, null), ("Renamed", null, null)],
            stored.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => (t.Name, t.GradeLevel, t.ArchivedOn)));
    });

    [Theory]
    [InlineData("50")]
    [InlineData("abc")]
    [InlineData("40.5")]
    public Task SaveCommand_ShowsErrorAndSavesNothing_WhenWeightsAreInvalidAsync(string weight) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, seeded) = await SeedSubjectWithTemplatesAsync(env, ("Written", 60m, false), ("Oral", 40m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.Name = "Neu";
        viewModel.Templates[0].WeightText = weight;

        Assert.True(viewModel.HasTemplateIssue);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        var stored = await ReadTemplatesAsync(env);
        Assert.Equal(seeded.Select(t => t.Weight), stored.Select(t => t.Weight));
        await using var context = new AppDbContext(env.Options);
        Assert.Equal("Mathematik", (await context.Subjects.AsNoTracking().SingleAsync()).Name);
    });

    [Fact]
    public Task SaveCommand_ShowsTotalIssueText_WhenTotalIsNotHundredAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);
        viewModel.Name = "Testfach";
        viewModel.ShortCode = "TF";
        viewModel.Templates[0].WeightText = "90";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Contains("90", viewModel.TemplateIssueText);
        Assert.Equal(0, await CountSubjectsAsync(env));
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public void MoveTemplateUpCommand_CannotExecute_ForFirstRow_AndMoveDownReorders()
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);
        viewModel.AddTemplateCommand.Execute(null);
        var first = viewModel.Templates[0];
        var second = viewModel.Templates[1];

        Assert.False(viewModel.MoveTemplateUpCommand.CanExecute(first));
        Assert.True(viewModel.MoveTemplateUpCommand.CanExecute(second));
        Assert.False(viewModel.MoveTemplateDownCommand.CanExecute(second));
        viewModel.MoveTemplateDownCommand.Execute(first);

        Assert.Equal([second, first], viewModel.Templates);
    }

    [Fact]
    public Task ArchiveTemplateCommand_MovesSavedRowToArchived_AndRemovesUnsavedRowAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Written", 60m, false), ("Oral", 40m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.AddTemplateCommand.Execute(null);
        var unsaved = viewModel.Templates[2];
        var saved = viewModel.Templates[1];

        viewModel.ArchiveTemplateCommand.Execute(unsaved);
        viewModel.ArchiveTemplateCommand.Execute(saved);

        Assert.Equal(["Written"], viewModel.Templates.Select(t => t.Name));
        Assert.Equal([saved], viewModel.ArchivedTemplates);
        Assert.True(saved.IsArchived);
        Assert.DoesNotContain(unsaved, viewModel.ArchivedTemplates);
        Assert.True(viewModel.HasArchivedTemplates);
    });

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    public Task ArchiveTemplateCommand_RestoresLoadedWeightText_ForSavedRowWithUnreadableWeightAsync(string typed) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Written", 100m, false), ("Oral", 40m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        var saved = viewModel.Templates[1];
        saved.WeightText = typed;

        viewModel.ArchiveTemplateCommand.Execute(saved);

        Assert.Equal([saved], viewModel.ArchivedTemplates);
        Assert.Equal("40", saved.WeightText);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
        var stored = await ReadTemplatesAsync(env);
        Assert.Equal([100m, 40m], stored.Select(t => t.Weight));
        Assert.NotNull(stored[1].ArchivedOn);
    });

    [Fact]
    public Task ArchiveTemplateCommand_KeepsTypedWeightText_WhenItIsReadableAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Written", 100m, false), ("Oral", 40m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        var saved = viewModel.Templates[1];
        saved.WeightText = "25";

        viewModel.ArchiveTemplateCommand.Execute(saved);

        Assert.Equal([saved], viewModel.ArchivedTemplates);
        Assert.Equal("25", saved.WeightText);
    });

    [Fact]
    public void ArchiveTemplateCommand_CannotExecute_ForLastActiveRow()
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);
        var only = viewModel.Templates[0];

        Assert.False(viewModel.ArchiveTemplateCommand.CanExecute(only));
        viewModel.ArchiveTemplateCommand.Execute(only);

        Assert.Equal([only], viewModel.Templates);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("012345678901234567890123456789012345678901234567890")]
    public Task ArchiveTemplateCommand_CannotExecute_ForSavedRowWithInvalidNameUntilFixedAsync(string badName) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Written", 60m, false), ("Oral", 40m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        var (first, saved) = (viewModel.Templates[0], viewModel.Templates[1]);
        var canExecuteChanged = 0;
        viewModel.ArchiveTemplateCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;

        saved.Name = badName;

        Assert.True(canExecuteChanged > 0);
        Assert.False(viewModel.ArchiveTemplateCommand.CanExecute(saved));
        viewModel.ArchiveTemplateCommand.Execute(saved);
        Assert.Equal([first, saved], viewModel.Templates);
        Assert.Empty(viewModel.ArchivedTemplates);

        saved.Name = "Oral";
        Assert.True(viewModel.ArchiveTemplateCommand.CanExecute(saved));
        viewModel.ArchiveTemplateCommand.Execute(saved);
        Assert.Equal([saved], viewModel.ArchivedTemplates);
    });

    [Fact]
    public Task ArchiveTemplateCommand_CanExecute_ForSavedRowWithNameAtTheLimitAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Written", 60m, false), ("Oral", 40m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        var saved = viewModel.Templates[1];

        saved.Name = new string('x', BucketTemplateLayout.MaxNameLength);

        Assert.True(viewModel.ArchiveTemplateCommand.CanExecute(saved));
    });

    [Fact]
    public void ArchiveTemplateCommand_CanExecute_ForUnsavedRowWithBlankName()
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);
        viewModel.AddTemplateCommand.Execute(null);
        var unsaved = viewModel.Templates[1];

        Assert.True(viewModel.ArchiveTemplateCommand.CanExecute(unsaved));
        viewModel.ArchiveTemplateCommand.Execute(unsaved);

        Assert.Single(viewModel.Templates);
        Assert.Empty(viewModel.ArchivedTemplates);
    }

    [Fact]
    public Task Number_IsRenumbered_AfterAddMoveArchiveAndRestoreAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("A", 40m, false), ("B", 30m, false), ("C", 30m, false), ("Old", 0m, true));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        var (a, b, c) = (viewModel.Templates[0], viewModel.Templates[1], viewModel.Templates[2]);
        var old = viewModel.ArchivedTemplates[0];

        Assert.Equal([1, 2, 3], viewModel.Templates.Select(t => t.Number));

        viewModel.MoveTemplateDownCommand.Execute(a);
        Assert.Equal([b, a, c], viewModel.Templates);
        Assert.Equal([1, 2, 3], viewModel.Templates.Select(t => t.Number));
        Assert.Equal(2, a.Number);

        viewModel.MoveTemplateUpCommand.Execute(c);
        Assert.Equal([b, c, a], viewModel.Templates);
        Assert.Equal([1, 2, 3], viewModel.Templates.Select(t => t.Number));

        viewModel.ArchiveTemplateCommand.Execute(b);
        Assert.Equal([c, a], viewModel.Templates);
        Assert.Equal([1, 2], viewModel.Templates.Select(t => t.Number));

        viewModel.RestoreTemplateCommand.Execute(old);
        Assert.Equal([c, a, old], viewModel.Templates);
        Assert.Equal([1, 2, 3], viewModel.Templates.Select(t => t.Number));

        viewModel.AddTemplateCommand.Execute(null);
        Assert.Equal([1, 2, 3, 4], viewModel.Templates.Select(t => t.Number));
        Assert.Equal("Name of grade category 4", viewModel.Templates[3].NameAutomationName);
    });

    [Fact]
    public Task OnNavigatedToAsync_NumbersTheRowsFromOne_ForLoadedSubjectAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("A", 50m, false), ("B", 50m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);

        await viewModel.OpenAsync(id);

        Assert.Equal([1, 2], viewModel.Templates.Select(t => t.Number));
        Assert.Equal("Weight of grade category 2", viewModel.Templates[1].WeightAutomationName);
    });

    private sealed class GatedSubjectViewModel(LockTestEnvironment env, QueryGatedContextFactory gate)
        : SubjectDetailViewModel(FakeNavigationService.Create(), env.Snackbar, new SubjectService(gate, env.Clock), null!,
            new SubjectClassAssigner(new SubjectAssignmentService(gate, env.Clock), new FakeSelectItemsDialog(null), env.Snackbar, NullLogger<SubjectClassAssigner>.Instance),
            NullLogger<SubjectDetailViewModel>.Instance)
    {
        public Task OpenAsync(int subjectId) => OnNavigatedToAsync(subjectId);
    }

    [Fact]
    public Task OnNavigatedToAsync_KeepsTheNewerSubject_WhenAnOlderLoadFinishesLastAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (older, _) = await SeedSubjectWithTemplatesAsync(env, ("Old1", 100m, false));
        int newer;
        await using (var context = new AppDbContext(env.Options))
        {
            var subject = new Subject { Name = "Deutsch", ShortCode = "De" };
            context.Subjects.Add(subject);
            await context.SaveChangesAsync();
            newer = subject.Id;
        }

        var gate = new QueryGatedContextFactory(env.Options);
        var viewModel = new GatedSubjectViewModel(env, gate);

        var held = gate.HoldNextQueryAsync(out var release);
        Task olderLoad;
        try
        {
            olderLoad = viewModel.OpenAsync(older);
            await held.WaitAsync(TimeSpan.FromSeconds(10));
            await viewModel.OpenAsync(newer);
        }
        finally
        {
            release();
        }

        await olderLoad;

        Assert.Equal("Deutsch", viewModel.Name);
        Assert.Equal("De", viewModel.ShortCode);
        Assert.Equal(["Grades"], viewModel.Templates.Select(t => t.Name));
        Assert.Empty(env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task RestoreTemplateCommand_AppendsRowToActiveListAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Old", 0m, true), ("Written", 100m, false));
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        var archived = Assert.Single(viewModel.ArchivedTemplates);

        Assert.True(viewModel.RestoreTemplateCommand.CanExecute(archived));
        viewModel.RestoreTemplateCommand.Execute(archived);

        Assert.Equal(["Written", "Old"], viewModel.Templates.Select(t => t.Name));
        Assert.False(archived.IsArchived);
        Assert.Empty(viewModel.ArchivedTemplates);
        Assert.False(viewModel.HasArchivedTemplates);
    });

    [Fact]
    public void IssueText_UpdatesLive_WhenWeightIsEdited()
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);

        viewModel.Templates[0].WeightText = "90";
        Assert.True(viewModel.HasTemplateIssue);
        Assert.Contains("90", viewModel.WeightTotalText);

        viewModel.Templates[0].WeightText = "100";
        Assert.False(viewModel.HasTemplateIssue);
        Assert.Contains("100", viewModel.WeightTotalText);
    }

    [Fact]
    public Task CanLeaveAsync_PromptsAndBlocks_AfterTemplateChangeAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (id, _) = await SeedSubjectWithTemplatesAsync(env, ("Written", 100m, false));
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.Templates[0].Name = "Renamed";

        Assert.False(await viewModel.CanLeaveAsync());
        Assert.Equal(1, fake.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutPrompt_ForUntouchedSubjectWithoutTemplatesAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);

        Assert.True(await viewModel.CanLeaveAsync());
        Assert.Equal(0, fake.Shown);
    });

    [Fact]
    public Task SaveCommand_ShowsErrorAndSavesNothing_WhenShortCodeIsTooLongAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = Create(env);
        viewModel.Name = "Testfach";
        viewModel.ShortCode = new string('b', SubjectService.MaxShortCodeLength + 1);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(0, await CountSubjectsAsync(env));
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    /// <summary>"Written" (60) and "Oral" (40) with "Poem" (100), saved through the form.</summary>
    private static async Task<int> SaveNestedSubjectAsync(LockTestEnvironment env)
    {
        var viewModel = Create(env);
        viewModel.Name = "Testfach";
        viewModel.ShortCode = "TF";
        viewModel.Templates[0].Name = "Written";
        viewModel.Templates[0].WeightText = "60";
        viewModel.AddTemplateCommand.Execute(null);
        var oral = viewModel.Templates[1];
        oral.Name = "Oral";
        oral.WeightText = "40";
        viewModel.Editor.AddSubcategoryCommand.Execute(oral);
        viewModel.Templates[2].Name = "Poem";
        viewModel.Templates[2].WeightText = "100";
        Assert.False(viewModel.HasTemplateIssue);

        await viewModel.SaveCommand.ExecuteAsync(null);

        await using var context = new AppDbContext(env.Options);
        return (await context.Subjects.AsNoTracking().SingleAsync()).Id;
    }

    [Fact]
    public Task SaveCommand_StoresSubcategories_AndTheFormShowsThemAgainAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SaveNestedSubjectAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);

        await viewModel.OpenAsync(id);

        Assert.Equal(["Written", "Oral", "Oral > Poem"], viewModel.Templates.Select(t => t.Path));
        Assert.True(viewModel.Editor.IsNested);
        Assert.True(await viewModel.CanLeaveAsync());
        Assert.Equal(0, fake.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_Prompts_WhenOnlyASubcategoryChangedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SaveNestedSubjectAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.Templates[2].Name = "Talk";

        Assert.False(await viewModel.CanLeaveAsync());
        Assert.Equal(1, fake.Shown);
    });

    [Fact]
    public Task SaveCommand_ShowsTheGroupTotalAndSavesNothing_WhenASubcategoryTotalIsWrongAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SaveNestedSubjectAsync(env);
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.Templates[2].WeightText = "90";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Error", env.FakeSnackbar.Titles[^1]);
        Assert.Equal(
            "The weights of the subcategories of grade category 2 add up to 90%. They must add up to exactly 100%.",
            viewModel.TemplateIssueText);
        Assert.Equal(100m, (await ReadTemplatesAsync(env))[^1].Weight);
    });

    [Fact]
    public Task SaveCommand_ArchivesAndRestoresAGroupWithItsSubcategoriesAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SaveNestedSubjectAsync(env);
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(id);
        viewModel.ArchiveTemplateCommand.Execute(viewModel.Templates[1]);
        viewModel.Templates[0].WeightText = "100";

        await viewModel.SaveCommand.ExecuteAsync(null);

        var archived = (await ReadTemplatesAsync(env)).Where(t => t.ArchivedOn is not null).ToList();
        Assert.Equal(["Oral", "Poem"], archived.Select(t => t.Name));
        Assert.Single(archived.Select(t => t.ArchivedOn).Distinct());

        await viewModel.OpenAsync(id);
        viewModel.RestoreTemplateCommand.Execute(viewModel.ArchivedTemplates[0]);
        viewModel.Templates[0].WeightText = "60";
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.All(await ReadTemplatesAsync(env), t => Assert.Null(t.ArchivedOn));
    });

    [Fact]
    public Task SavedSubcategories_ReachAClass_AndWeighItsAverageAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var id = await SaveNestedSubjectAsync(env);
        await new SubjectAssignmentService(env.Factory, env.Clock).AssignSubjectsAsync(classIds[0], [id], "Grades");

        int studentId;
        int instanceId;
        Dictionary<string, int> buckets;
        await using (var context = new AppDbContext(env.Options))
        {
            var student = new Student { FirstName = "Testvorname", LastName = "Testnachname" };
            context.Add(new Enrollment { Student = student, ClassInstanceId = classIds[0], JoinedOn = new DateTime(2025, 8, 1) });
            await context.SaveChangesAsync();
            studentId = student.Id;
            instanceId = (await context.SubjectInstances.SingleAsync()).Id;
            buckets = await context.GradeBuckets.ToDictionaryAsync(b => b.Name, b => b.Id);
        }

        var grades = new GradeService(env.Factory, env.Clock);
        await grades.RecordGradeAsync(buckets["Written"], studentId, 2m, new DateOnly(2025, 9, 10));
        await grades.RecordGradeAsync(buckets["Poem"], studentId, 4m, new DateOnly(2025, 9, 10));

        // Oral is Poem alone, so 4; the subject is 2 * 60 % + 4 * 40 % = 2.80.
        var sheet = await new GradeSheetService(env.Factory, env.Clock).GetGradeSheetAsync(instanceId);
        Assert.Equal(2.8m, Assert.Single(sheet.Students).SubjectAverage);
    });
}
