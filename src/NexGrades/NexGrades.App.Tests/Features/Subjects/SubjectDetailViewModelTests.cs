using Microsoft.EntityFrameworkCore;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Services;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Subjects;

public class SubjectDetailViewModelTests
{
    private static SubjectDetailViewModel Create(LockTestEnvironment env) =>
        new(FakeNavigationService.Create(), env.Snackbar, new SubjectService(env.Factory, env.Clock), null!);

    private static async Task<int> CountSubjectsAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.Subjects.CountAsync();
    }

    private sealed class OpenableSubjectViewModel(LockTestEnvironment env, IContentDialogService dialogs)
        : SubjectDetailViewModel(FakeNavigationService.Create(), env.Snackbar, new SubjectService(env.Factory, env.Clock), dialogs)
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
}
