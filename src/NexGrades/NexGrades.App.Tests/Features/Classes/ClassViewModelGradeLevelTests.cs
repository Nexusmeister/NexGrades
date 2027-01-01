using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Classes;

/// <summary>Tests the grade level on the class page: what it shows, saving it and what it means for assigning.</summary>
[Collection(NavigationParametersState.Name)]
public class ClassViewModelGradeLevelTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class OpenableClassViewModel(LockTestEnvironment env, FakeSelectItemsDialog dialog)
        : ClassViewModel(
            FormLeaveGuardTests.CountingNavigation.Create(out _), env.Snackbar, env.Factory, new ClassService(env.Factory), null!, null!, null!,
            FakeContentDialogService.Create(ContentDialogResult.None).Service,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            new SubjectAssignmentService(env.Factory, env.Clock), dialog, new EnrollmentService(env.Factory), NullLogger<ClassViewModel>.Instance)
    {
        public Task OpenAsync(int classInstanceId) => OnNavigatedToAsync((object?)classInstanceId);
    }

    private static async Task<int> SeedClassAsync(
        LockTestEnvironment env, string name, int? gradeLevel = null, SchoolYearStatus year = SchoolYearStatus.Active,
        ClassInstanceStatus status = ClassInstanceStatus.Active)
    {
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, year, name);
        await using var context = new AppDbContext(env.Options);
        var classInstance = await context.ClassInstances.SingleAsync(c => c.Id == classIds[0]);
        classInstance.GradeLevelOverride = gradeLevel;
        classInstance.Status = status;
        await context.SaveChangesAsync();
        return classInstance.Id;
    }

    private static async Task<int> SeedLevelSubjectAsync(LockTestEnvironment env) =>
        (await new SubjectService(env.Factory, env.Clock).CreateSubjectAsync(
            "Subject A", "SA", [new BucketTemplateDraft(null, "Main", 100m, IsArchived: false)],
            [new(5, [new BucketTemplateDraft(null, "Five", 100m, IsArchived: false)])])).Id;

    private static async Task<int?> ReadGradeLevelAsync(LockTestEnvironment env, int classId)
    {
        await using var context = new AppDbContext(env.Options);
        return (await context.ClassInstances.AsNoTracking().SingleAsync(c => c.Id == classId)).GradeLevelOverride;
    }

    private static void Choose(ClassViewModel viewModel, int? level) =>
        viewModel.SelectedGradeLevel = viewModel.GradeLevelChoices.Single(o => o.Level == level);

    [Theory]
    [InlineData("5A", null, "Automatic (5)")]
    [InlineData("Test class", null, "Automatic (none)")]
    [InlineData("Test class", 7, "7")]
    public async Task OpenAsync_ShowsTheStoredLevel_OrTheOneOfTheName(string name, int? gradeLevel, string shown)
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, name, gradeLevel);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));

        await viewModel.OpenAsync(classId);

        Assert.Equal(shown, viewModel.SelectedGradeLevel!.Label);
        Assert.Equal(14, viewModel.GradeLevelChoices.Count);
        Assert.True(viewModel.IsGradeLevelEditable);
        Assert.True(await viewModel.CanLeaveAsync());
    }

    [Fact]
    public async Task Name_ChangesTheAutomaticLevel_AndKeepsTheSelection()
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, "5A");
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));
        await viewModel.OpenAsync(classId);
        var automatic = viewModel.SelectedGradeLevel;

        viewModel.Name = "6A";

        Assert.Same(automatic, viewModel.SelectedGradeLevel);
        Assert.Equal("Automatic (6)", automatic!.Label);
    }

    [Theory]
    [InlineData(null, 4)]
    [InlineData(4, null)]
    public Task SaveClassCommand_StoresTheChosenLevel(int? before, int? after) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, "Test class", before);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));
        await viewModel.OpenAsync(classId);
        Choose(viewModel, after);

        await viewModel.SaveClassCommand.ExecuteAsync(null);

        Assert.Equal(after, await ReadGradeLevelAsync(env, classId));
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task CanLeaveAsync_Blocks_ForAnUnsavedLevel() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, "5A");
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));
        await viewModel.OpenAsync(classId);

        Choose(viewModel, 6);

        Assert.False(await viewModel.CanLeaveAsync());
    });

    [Fact]
    public async Task AssignSubjectsCommand_WaitsForTheSave_WhenTheNewLevelWouldChangeTheLayout()
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, "5A");
        await SeedLevelSubjectAsync(env);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));
        await viewModel.OpenAsync(classId);
        Assert.True(viewModel.AssignSubjectsCommand.CanExecute(null));

        Choose(viewModel, 6);

        Assert.False(viewModel.AssignSubjectsCommand.CanExecute(null));
        Assert.True(viewModel.ShowGradeLevelUnsavedHint);

        // The same level as the name says changes nothing.
        Choose(viewModel, 5);

        Assert.True(viewModel.AssignSubjectsCommand.CanExecute(null));
        Assert.False(viewModel.ShowGradeLevelUnsavedHint);
    }

    [Theory]
    [InlineData("Test class", true)]
    [InlineData("5A", false)]
    public Task AssignSubjectsCommand_SaysThatTheDefaultLayoutIsUsed_ForAClassWithoutALevel(string name, bool noticed) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, name);
        var subjectId = await SeedLevelSubjectAsync(env);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog([subjectId]));
        await viewModel.OpenAsync(classId);

        await viewModel.AssignSubjectsCommand.ExecuteAsync(null);

        var message = Assert.Single(env.FakeSnackbar.Messages);
        Assert.Equal(noticed, message.Contains("default layout is used for: Subject A.", StringComparison.Ordinal));
    });

    [Fact]
    public async Task IsGradeLevelEditable_IsFalse_ForAnArchivedClass()
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, "5A", status: ClassInstanceStatus.Archived);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));

        await viewModel.OpenAsync(classId);

        Assert.False(viewModel.IsGradeLevelEditable);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveClassCommand_CannotExecute_InALockedClosedYear()
    {
        using var env = new LockTestEnvironment(Now);
        var classId = await SeedClassAsync(env, "5A", year: SchoolYearStatus.Closed);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));
        await viewModel.OpenAsync(classId);

        Choose(viewModel, 6);

        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    }
}
