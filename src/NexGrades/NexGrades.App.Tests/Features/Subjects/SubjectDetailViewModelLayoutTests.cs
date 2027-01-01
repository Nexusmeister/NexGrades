using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Subjects;

/// <summary>Tests the layouts per grade level on the subject form: adding, removing, adding again and saving.</summary>
public class SubjectDetailViewModelLayoutTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class OpenableSubjectViewModel(LockTestEnvironment env, IContentDialogService dialogs)
        : SubjectDetailViewModel(FakeNavigationService.Create(), env.Snackbar, new SubjectService(env.Factory, env.Clock), dialogs,
            new SubjectClassAssigner(new SubjectAssignmentService(env.Factory, env.Clock), new FakeSelectItemsDialog(null), env.Snackbar, NullLogger<SubjectClassAssigner>.Instance),
            NullLogger<SubjectDetailViewModel>.Instance)
    {
        public Task OpenAsync(int? subjectId) => OnNavigatedToAsync(subjectId);
    }

    private static BucketTemplateDraft T(string name, decimal weight) => new(null, name, weight, IsArchived: false);

    /// <summary>A subject with a default layout of one category and a layout of level 5 with two.</summary>
    private static async Task<int> SeedAsync(LockTestEnvironment env) =>
        (await new SubjectService(env.Factory, env.Clock).CreateSubjectAsync(
            "Subject A", "SA", [T("Main", 100m)], [new(5, [T("Oral", 40m), T("Written", 60m)])])).Id;

    private static async Task<(OpenableSubjectViewModel ViewModel, FakeContentDialogService Dialogs)> OpenAsync(
        LockTestEnvironment env, int? subjectId, ContentDialogResult answer = ContentDialogResult.Primary)
    {
        var (dialogs, fake) = FakeContentDialogService.Create(answer);
        var viewModel = new OpenableSubjectViewModel(env, dialogs);
        await viewModel.OpenAsync(subjectId);
        return (viewModel, fake);
    }

    private static void Add(SubjectDetailViewModel viewModel, int level)
    {
        viewModel.NewLevel = viewModel.NewLevels.Single(o => o.Level == level);
        viewModel.AddLayoutCommand.Execute(null);
    }

    private static void Show(SubjectDetailViewModel viewModel, int? level) =>
        viewModel.SelectedLayout = viewModel.Layouts.Single(l => l.GradeLevel == level);

    private static string[] Rows(SubjectDetailViewModel viewModel) =>
        [.. viewModel.Templates.Select(r => $"{r.Name} {r.WeightText}")];

    private static async Task<List<BucketTemplate>> ReadLevelAsync(LockTestEnvironment env, int level)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.BucketTemplates.AsNoTracking()
            .Where(t => t.GradeLevel == level).OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();
    }

    [Fact]
    public Task OpenAsync_ListsTheDefaultLayoutAndTheLevelsInUse() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (viewModel, _) = await OpenAsync(env, await SeedAsync(env));

        Assert.Equal(["Default layout", "Grade level 5"], viewModel.Layouts.Select(l => l.Label));
        Assert.False(viewModel.IsLevelLayout);
        Assert.DoesNotContain(viewModel.NewLevels, o => o.Level == 5);
        Assert.Equal(12, viewModel.NewLevels.Count);
        Assert.True(await viewModel.CanLeaveAsync());
    });

    [Fact]
    public Task AddLayoutCommand_CopiesTheDefaultLayout_AndSaveStoresItForTheLevel() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var id = await SeedAsync(env);
        var (viewModel, _) = await OpenAsync(env, id);

        Add(viewModel, 7);

        Assert.Equal(7, viewModel.SelectedLayout.GradeLevel);
        Assert.Equal(["Main 100"], Rows(viewModel));
        Assert.Null(viewModel.Templates[0].Id);
        Assert.Equal(8, viewModel.NewLevel!.Level);
        viewModel.Templates[0].Name = "Seven";
        Show(viewModel, null);
        Assert.Equal(["Main 100"], Rows(viewModel));

        await viewModel.SaveCommand.ExecuteAsync(null);

        var stored = Assert.Single(await ReadLevelAsync(env, 7));
        Assert.Equal("Seven", stored.Name);
        Assert.Null(stored.ArchivedOn);
        Assert.Equal(2, (await ReadLevelAsync(env, 5)).Count);
    });

    [Fact]
    public Task SaveCommand_StoresTheLevelLayout_OfANewSubject() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (viewModel, _) = await OpenAsync(env, null);
        viewModel.Name = "Subject B";
        viewModel.ShortCode = "SB";
        Add(viewModel, 3);
        viewModel.Templates[0].Name = "Three";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Three", Assert.Single(await ReadLevelAsync(env, 3)).Name);
    });

    [Fact]
    public Task RemoveLayoutCommand_DoesNotAsk_ForAnUnchangedLayout_AndSaveArchivesIt() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var id = await SeedAsync(env);
        var (viewModel, dialogs) = await OpenAsync(env, id);
        Show(viewModel, 5);

        await viewModel.RemoveLayoutCommand.ExecuteAsync(null);

        Assert.Equal(0, dialogs.Shown);
        Assert.Equal([null], viewModel.Layouts.Select(l => l.GradeLevel));
        Assert.Null(viewModel.SelectedLayout.GradeLevel);
        Assert.Contains(viewModel.NewLevels, o => o.Level == 5);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.All(await ReadLevelAsync(env, 5), t => Assert.NotNull(t.ArchivedOn));
    });

    [Theory]
    [InlineData(ContentDialogResult.Primary, 1)]
    [InlineData(ContentDialogResult.None, 2)]
    public Task RemoveLayoutCommand_SaysThatUnsavedChangesAreDiscarded(ContentDialogResult answer, int layouts) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (viewModel, dialogs) = await OpenAsync(env, await SeedAsync(env), answer);
        Show(viewModel, 5);
        viewModel.Templates[0].Name = "Changed";

        await viewModel.RemoveLayoutCommand.ExecuteAsync(null);

        var dialog = Assert.Single(dialogs.Dialogs);
        Assert.Contains("discarded", (string)dialog.Content, StringComparison.Ordinal);
        Assert.Equal(layouts, viewModel.Layouts.Count);
    });

    // A blank name and a wrong total in a layout that is removed are neither checked nor stored.
    [Fact]
    public Task SaveCommand_IgnoresWhatWasTypedInARemovedLayout() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var id = await SeedAsync(env);
        var (viewModel, _) = await OpenAsync(env, id);
        Show(viewModel, 5);
        viewModel.Editor.ArchiveCommand.Execute(viewModel.Templates[0]);
        viewModel.Templates[0].WeightText = "100";
        viewModel.Templates[0].Name = string.Empty;
        viewModel.AddTemplateCommand.Execute(null);

        await viewModel.RemoveLayoutCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasTemplateIssue);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
        var stored = await ReadLevelAsync(env, 5);
        Assert.Equal([("Oral", 40m), ("Written", 60m)], stored.Select(t => (t.Name, t.Weight)));
        Assert.Single(stored.Select(t => t.ArchivedOn).Distinct());
        Assert.NotNull(stored[0].ArchivedOn);
    });

    [Fact]
    public Task AddLayoutCommand_BringsBackTheRowsOfTheForm_AfterAnUnsavedRemoval() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (viewModel, _) = await OpenAsync(env, await SeedAsync(env));
        Show(viewModel, 5);
        viewModel.Templates[0].Name = "Changed";
        await viewModel.RemoveLayoutCommand.ExecuteAsync(null);

        Add(viewModel, 5);

        Assert.Equal(["Changed 40", "Written 60"], Rows(viewModel));
        Assert.False(viewModel.IsRestoredLayout);
    });

    [Fact]
    public Task AddLayoutCommand_BringsBackTheStoredLayout_AfterASavedRemoval() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var id = await SeedAsync(env);
        var (first, _) = await OpenAsync(env, id);
        Show(first, 5);
        await first.RemoveLayoutCommand.ExecuteAsync(null);
        await first.SaveCommand.ExecuteAsync(null);

        var (viewModel, _) = await OpenAsync(env, id);
        Assert.Equal([null], viewModel.Layouts.Select(l => l.GradeLevel));
        Assert.True(await viewModel.CanLeaveAsync());

        Add(viewModel, 5);

        Assert.True(viewModel.IsRestoredLayout);
        Assert.Equal(["Oral 40", "Written 60"], Rows(viewModel));
        Assert.Empty(viewModel.ArchivedTemplates);
        await viewModel.SaveCommand.ExecuteAsync(null);

        var stored = await ReadLevelAsync(env, 5);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, t => Assert.Null(t.ArchivedOn));
    });

    // A category that was archived before the layout was removed must stay archived: restoring everything that is
    // archived would bring it back, and the weights would add up to 130.
    [Fact]
    public Task AddLayoutCommand_LeavesAnEarlierArchivedCategoryArchived_AfterASavedRemoval() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var id = (await new SubjectService(env.Factory, env.Clock).CreateSubjectAsync(
            "Subject A", "SA", [T("Main", 100m)], [new(5, [T("Old", 30m), T("Oral", 30m), T("Written", 40m)])])).Id;
        var (archiving, _) = await OpenAsync(env, id);
        Show(archiving, 5);
        archiving.Editor.ArchiveCommand.Execute(archiving.Templates[0]);
        archiving.Templates[0].WeightText = "40";
        archiving.Templates[1].WeightText = "60";
        await archiving.SaveCommand.ExecuteAsync(null);
        var (removing, _) = await OpenAsync(env, id);
        Show(removing, 5);
        await removing.RemoveLayoutCommand.ExecuteAsync(null);
        await removing.SaveCommand.ExecuteAsync(null);
        var archivedFirst = (await ReadLevelAsync(env, 5)).Single(t => t.Name == "Old").ArchivedOn;

        var (viewModel, _) = await OpenAsync(env, id);
        Add(viewModel, 5);

        Assert.Equal(["Oral 40", "Written 60"], Rows(viewModel));
        Assert.Equal(["Old"], viewModel.ArchivedTemplates.Select(r => r.Name));
        Assert.False(viewModel.HasTemplateIssue);
        await viewModel.SaveCommand.ExecuteAsync(null);

        var stored = await ReadLevelAsync(env, 5);
        Assert.Equal(["Oral", "Written"], stored.Where(t => t.ArchivedOn is null).Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(archivedFirst, stored.Single(t => t.Name == "Old").ArchivedOn);
    });

    [Fact]
    public Task TemplateIssueText_NamesTheLayout_AndSaveIsRefused() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var id = await SeedAsync(env);
        var (viewModel, _) = await OpenAsync(env, id);
        Show(viewModel, 5);
        viewModel.Templates[0].Name = string.Empty;
        Show(viewModel, null);

        Assert.StartsWith("Grade level 5: ", viewModel.TemplateIssueText, StringComparison.Ordinal);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.Equal("Oral", (await ReadLevelAsync(env, 5))[0].Name);
    });

    [Fact]
    public Task CanLeaveAsync_Asks_WhenALayoutWasAddedOrRemoved() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var id = await SeedAsync(env);
        var (added, addedDialogs) = await OpenAsync(env, id, ContentDialogResult.None);
        Add(added, 2);
        Assert.False(await added.CanLeaveAsync());
        Assert.Equal(1, addedDialogs.Shown);

        var (removed, removedDialogs) = await OpenAsync(env, id, ContentDialogResult.None);
        Show(removed, 5);
        await removed.RemoveLayoutCommand.ExecuteAsync(null);
        Assert.False(await removed.CanLeaveAsync());
        Assert.Equal(1, removedDialogs.Shown);
    });
}
