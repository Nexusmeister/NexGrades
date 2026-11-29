using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data.Entities;
using NexGrades.Domain.Services;

namespace NexGrades.App.Tests.Features.Subjects;

/// <summary>Tests that saving a new subject offers the classes dialog, and that nothing else does.</summary>
public class SubjectDetailViewModelAssignOfferTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class OpenableViewModel(
        LockTestEnvironment env,
        SubjectClassAssigner assigner,
        SubjectDetailViewModelFailureTests.GoBackRecordingNavigation navigation)
        : SubjectDetailViewModel(
            (Wpf.Ui.INavigationService)(object)navigation,
            env.Snackbar,
            new SubjectService(env.Factory, env.Clock),
            FakeContentDialogService.Create(Wpf.Ui.Controls.ContentDialogResult.None).Service,
            assigner,
            NullLogger<SubjectDetailViewModel>.Instance)
    {
        public Task OpenAsync(int? subjectId) => OnNavigatedToAsync(subjectId);
    }

    private static (OpenableViewModel ViewModel, FakeSelectItemsDialog Dialog, SubjectDetailViewModelFailureTests.GoBackRecordingNavigation Navigation) Create(
        LockTestEnvironment env, IReadOnlyList<int>? answer)
    {
        var dialog = new FakeSelectItemsDialog(answer);
        var (_, navigation) = SubjectDetailViewModelFailureTests.GoBackRecordingNavigation.Create();
        var assigner = new SubjectClassAssigner(new SubjectAssignmentService(env.Factory, env.Clock), dialog, env.Snackbar, NullLogger<SubjectClassAssigner>.Instance);
        return (new OpenableViewModel(env, assigner, navigation), dialog, navigation);
    }

    private static async Task<int> FindSubjectIdAsync(LockTestEnvironment env, string name)
    {
        await using var context = new NexGrades.Data.AppDbContext(env.Options);
        return context.Subjects.Single(s => s.Name == name).Id;
    }

    [Fact]
    public Task SaveCommand_OffersTheClassesDialogForTheNewSubject_AfterASuccessfulSave() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var (viewModel, dialog, _) = Create(env, null);
        await viewModel.OpenAsync(null);
        viewModel.Name = "Biology";
        viewModel.ShortCode = "Bi";

        await viewModel.SaveCommand.ExecuteAsync(null);

        var request = Assert.Single(dialog.Requests);
        Assert.Contains("Biology", request.Description, StringComparison.Ordinal);
    });

    [Fact]
    public Task SaveCommand_AssignsTheNewSubjectToTheTickedClasses_AndThenGoesBack() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A", "5B");
        var (viewModel, dialog, navigation) = Create(env, [classIds[1]]);
        var goBackCallsWhileAsking = -1;
        dialog.OnAsk = () =>
        {
            goBackCallsWhileAsking = navigation.GoBackCalls;
            return Task.CompletedTask;
        };
        await viewModel.OpenAsync(null);
        viewModel.Name = "Biology";
        viewModel.ShortCode = "Bi";

        await viewModel.SaveCommand.ExecuteAsync(null);

        var subjectId = await FindSubjectIdAsync(env, "Biology");
        Assert.Equal([classIds[1]], await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Equal(0, goBackCallsWhileAsking);
        Assert.Equal(1, navigation.GoBackCalls);
        Assert.Equal(["Success", "Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_SavesTheSubjectAndGoesBack_WhenTheDialogIsSkipped() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var (viewModel, dialog, navigation) = Create(env, null);
        await viewModel.OpenAsync(null);
        viewModel.Name = "Biology";
        viewModel.ShortCode = "Bi";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Single(dialog.Requests);
        var subjectId = await FindSubjectIdAsync(env, "Biology");
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Equal(1, navigation.GoBackCalls);
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_SavesTheSubjectAndGoesBack_WhenThereIsNoActiveYearToOffer() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (viewModel, dialog, navigation) = Create(env, [1]);
        await viewModel.OpenAsync(null);
        viewModel.Name = "Biology";
        viewModel.ShortCode = "Bi";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Empty(dialog.Requests);
        Assert.NotEqual(0, await FindSubjectIdAsync(env, "Biology"));
        Assert.Equal(1, navigation.GoBackCalls);
        Assert.Equal(["Success", "Info"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_OffersNoDialog_WhenAnExistingSubjectIsEdited() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env, "Maths");
        var (viewModel, dialog, navigation) = Create(env, classIds);
        await viewModel.OpenAsync(subjectId);
        viewModel.Name = "Mathematics";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Empty(dialog.Requests);
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Equal(1, navigation.GoBackCalls);
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_OffersNoDialogAndStaysOnThePage_WhenTheSaveIsRefused() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var (viewModel, dialog, navigation) = Create(env, classIds);
        await viewModel.OpenAsync(null);
        viewModel.Name = new string('a', SubjectService.MaxNameLength + 1);
        viewModel.ShortCode = "Bi";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Empty(dialog.Requests);
        Assert.Equal(0, navigation.GoBackCalls);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });
}
