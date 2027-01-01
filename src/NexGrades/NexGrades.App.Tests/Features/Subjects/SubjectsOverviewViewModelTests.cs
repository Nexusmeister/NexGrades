using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Subjects;
using Wpf.Ui;

namespace NexGrades.App.Tests.Features.Subjects;

public class SubjectsOverviewViewModelTests
{
    private static SubjectsOverviewViewModel Create(
        IDbContextFactory<AppDbContext> factory, ISnackbarService? snackbarService = null, ILogger<SubjectsOverviewViewModel>? logger = null)
    {
        var navigator = new PageNavigator(FakeNavigationService.Create(), NullLogger<PageNavigator>.Instance, _ => { });
        var clock = new TestClock(new DateTime(2026, 3, 1));
        var snackbar = snackbarService ?? FakeSnackbar.Create().Service;
        var assigner = new SubjectClassAssigner(new SubjectAssignmentService(factory, clock), new FakeSelectItemsDialog(null), snackbar, NullLogger<SubjectClassAssigner>.Instance);
        return new SubjectsOverviewViewModel(navigator, factory, assigner, snackbar, logger ?? NullLogger<SubjectsOverviewViewModel>.Instance);
    }

    [Fact]
    public void HasLoaded_IsFalse_BeforeAnyLoad()
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));

        var vm = Create(env.Factory);

        Assert.False(vm.HasLoaded);
    }

    [Fact]
    public Task HasLoaded_IsTrue_AfterLoadingNoSubjects() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        var vm = Create(env.Factory);

        await vm.LoadSubjectsCommand.ExecuteAsync(null);

        Assert.True(vm.HasLoaded);
        Assert.Empty(vm.Subjects);
    });

    [Fact]
    public Task HasLoaded_IsTrue_AfterLoadingSubjects() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        await using (var context = new AppDbContext(env.Options))
        {
            context.Subjects.Add(new Subject { Name = "Test subject", ShortCode = "Ts" });
            await context.SaveChangesAsync();
        }

        var vm = Create(env.Factory);

        await vm.LoadSubjectsCommand.ExecuteAsync(null);

        Assert.True(vm.HasLoaded);
        Assert.Single(vm.Subjects);
    });

    [Fact]
    public Task LoadSubjectsCommand_LogsAWarningAndSaysSo_WhenTheLoadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        var logger = new CapturingLogger<SubjectsOverviewViewModel>();
        var database = new FlakyContextFactory(env.Factory, 0);
        var vm = Create(database, env.Snackbar, logger);

        await vm.LoadSubjectsCommand.ExecuteAsync(null);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Loading the subject list failed.", entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Equal([TextResources.Text("Subjects_Overview_LoadFailed")], env.FakeSnackbar.Messages);
        Assert.True(vm.LoadFailed);
        Assert.False(vm.HasLoaded);

        database.Allow(int.MaxValue);
        await vm.LoadSubjectsCommand.ExecuteAsync(null);

        Assert.False(vm.LoadFailed);
        Assert.True(vm.HasLoaded);
    });

    private static (SubjectsOverviewViewModel ViewModel, FakeSelectItemsDialog Dialog) CreateForAssigning(
        LockTestEnvironment env, IReadOnlyList<int>? answer)
    {
        var dialog = new FakeSelectItemsDialog(answer);
        var navigator = new PageNavigator(FakeNavigationService.Create(), NullLogger<PageNavigator>.Instance, _ => { });
        var assigner = new SubjectClassAssigner(new SubjectAssignmentService(env.Factory, env.Clock), dialog, env.Snackbar, NullLogger<SubjectClassAssigner>.Instance);

        return (new SubjectsOverviewViewModel(navigator, env.Factory, assigner, env.Snackbar, NullLogger<SubjectsOverviewViewModel>.Instance), dialog);
    }

    [Fact]
    public Task AssignToClassesCommand_ShowsInfoAndOffersNothing_WhenNoSubjectIsGiven() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var (vm, dialog) = CreateForAssigning(env, [1]);

        await vm.AssignToClassesCommand.ExecuteAsync(null);

        Assert.Empty(dialog.Requests);
        Assert.Equal(["Info"], env.FakeSnackbar.Titles);
        Assert.Contains("Select a subject", env.FakeSnackbar.Messages[0], StringComparison.Ordinal);
    });

    [Fact]
    public Task AssignToClassesCommand_AssignsTheSubjectToTheTickedClasses_ForASubjectRow() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A", "5B");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var (vm, dialog) = CreateForAssigning(env, [classIds[1]]);

        await vm.AssignToClassesCommand.ExecuteAsync(new SubjectRow(subjectId, "Maths", "Ma"));

        Assert.Single(dialog.Requests);
        Assert.Equal([classIds[1]], await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task AssignToClassesCommand_AssignsNothing_WhenTheDialogIsSkipped() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var (vm, dialog) = CreateForAssigning(env, null);

        await vm.AssignToClassesCommand.ExecuteAsync(new SubjectRow(subjectId, "Maths", "Ma"));

        Assert.Single(dialog.Requests);
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
    });
}
