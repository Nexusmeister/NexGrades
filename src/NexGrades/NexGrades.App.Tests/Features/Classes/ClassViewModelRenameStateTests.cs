using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Localization;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui;

namespace NexGrades.App.Tests.Features.Classes;

/// <summary>Tests how the class form follows the status of the class: when the name is editable, the hint and Save.</summary>
[Collection(NavigationParametersState.Name)]
public class ClassViewModelRenameStateTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class OpenableClassViewModel(
        LockTestEnvironment env, IDbContextFactory<AppDbContext> dbFactory, ClassService classService, INavigationService navigation)
        : ClassViewModel(navigation, env.Snackbar, dbFactory, classService, null!, null!, null!, FakeContentDialogService.Create(Wpf.Ui.Controls.ContentDialogResult.None).Service,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            new SubjectAssignmentService(dbFactory, env.Clock), null!, new EnrollmentService(dbFactory), NullLogger<ClassViewModel>.Instance)
    {
        public Task OpenAsync(int? classInstanceId) => OnNavigatedToAsync(classInstanceId);
    }

    private static OpenableClassViewModel Create(LockTestEnvironment env) =>
        new(env, env.Factory, new ClassService(env.Factory), FormLeaveGuardTests.CountingNavigation.Create(out _));

    private static async Task<(int ClassId, int GroupId)> SeedClassAsync(
        LockTestEnvironment env,
        ClassInstanceStatus classStatus,
        SchoolYearStatus yearStatus = SchoolYearStatus.Active,
        string className = "5A")
    {
        await using var context = new AppDbContext(env.Options);
        var start = new DateTime(yearStatus == SchoolYearStatus.Active ? 2025 : 2024, 8, 1);
        var year = new SchoolYear
        {
            Label = $"{start.Year}/{start.Year + 1}",
            StartDate = start,
            EndDate = start.AddYears(1).AddDays(-1),
            Status = yearStatus,
            ClosedOn = yearStatus == SchoolYearStatus.Closed ? start.AddYears(1) : null,
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = className, Status = classStatus };
        context.AddRange(year, group, instance);
        await context.SaveChangesAsync();
        return (instance.Id, group.Id);
    }

    private static async Task SeedSuccessorAsync(LockTestEnvironment env, int groupId, string name)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2026/27",
            StartDate = new DateTime(2026, 8, 1),
            EndDate = new DateTime(2027, 7, 31),
            Status = SchoolYearStatus.Planned,
        };
        context.AddRange(year, new ClassInstance { ClassGroupId = groupId, SchoolYear = year, Name = name });
        await context.SaveChangesAsync();
    }

    private static async Task SetStatusAsync(LockTestEnvironment env, int classId, ClassInstanceStatus status)
    {
        await using var context = new AppDbContext(env.Options);
        var instance = await context.ClassInstances.SingleAsync(ci => ci.Id == classId);
        instance.Status = status;
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task OpenAsync_AllowsRenaming_ForActiveClass()
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, _) = await SeedClassAsync(env, ClassInstanceStatus.Active);
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);
        viewModel.Name = "5B";

        Assert.True(viewModel.IsEditing);
        Assert.Equal(ClassInstanceStatus.Active, viewModel.InstanceStatus);
        Assert.True(viewModel.IsNameEditable);
        Assert.False(viewModel.IsNameReadOnly);
        Assert.Null(viewModel.NameReadOnlyHint);
        Assert.False(viewModel.HasNameReadOnlyHint);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenAsync_ShowsSuccessorHintAndDisablesSave_ForRolledForwardClassWithSuccessor()
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, groupId) = await SeedClassAsync(env, ClassInstanceStatus.RolledForward);
        await SeedSuccessorAsync(env, groupId, "6A");
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);
        viewModel.Name = "5B";

        Assert.True(viewModel.YearLock.IsWritable);
        Assert.Equal(ClassInstanceStatus.RolledForward, viewModel.InstanceStatus);
        Assert.Equal("6A", viewModel.SuccessorName);
        Assert.False(viewModel.IsNameEditable);
        Assert.True(viewModel.IsNameReadOnly);
        Assert.True(viewModel.HasNameReadOnlyHint);
        Assert.Contains("6A", viewModel.NameReadOnlyHint, StringComparison.Ordinal);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenAsync_ShowsHintWithoutName_ForRolledForwardClassWithoutSuccessor()
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, _) = await SeedClassAsync(env, ClassInstanceStatus.RolledForward);
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);

        Assert.Null(viewModel.SuccessorName);
        Assert.True(viewModel.IsNameReadOnly);
        Assert.Equal(TextResources.Text("Classes_ClassPage_Name_ReadOnly_RolledForwardNoSuccessor"), viewModel.NameReadOnlyHint);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenAsync_ShowsArchivedHintAndDisablesSave_ForArchivedClass()
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, _) = await SeedClassAsync(env, ClassInstanceStatus.Archived);
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);

        Assert.Equal(ClassInstanceStatus.Archived, viewModel.InstanceStatus);
        Assert.True(viewModel.IsNameReadOnly);
        Assert.Equal(TextResources.Text("Classes_ClassPage_Name_ReadOnly_Archived"), viewModel.NameReadOnlyHint);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenAsync_AllowsNaming_InAddMode()
    {
        using var env = new LockTestEnvironment(Now);
        await using (var context = new AppDbContext(env.Options))
        {
            context.Add(new SchoolYear
            {
                Label = "2025/26",
                StartDate = new DateTime(2025, 8, 1),
                EndDate = new DateTime(2026, 7, 31),
                Status = SchoolYearStatus.Active,
            });
            await context.SaveChangesAsync();
        }

        var viewModel = Create(env);

        await viewModel.OpenAsync(null);
        viewModel.Name = "5A";

        Assert.False(viewModel.IsEditing);
        Assert.True(viewModel.IsNameEditable);
        Assert.False(viewModel.HasNameReadOnlyHint);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenAsync_ResetsReadOnlyState_WhenNavigatingFromRolledForwardToActiveClass()
    {
        using var env = new LockTestEnvironment(Now);
        var (rolledId, groupId) = await SeedClassAsync(env, ClassInstanceStatus.RolledForward, className: "5A");
        await SeedSuccessorAsync(env, groupId, "6A");
        var (activeId, _) = await SeedClassAsync(env, ClassInstanceStatus.Active, className: "7C");
        var viewModel = Create(env);
        await viewModel.OpenAsync(rolledId);
        Assert.True(viewModel.IsNameReadOnly);

        await viewModel.OpenAsync(activeId);

        Assert.Equal(ClassInstanceStatus.Active, viewModel.InstanceStatus);
        Assert.Null(viewModel.SuccessorName);
        Assert.True(viewModel.IsNameEditable);
        Assert.Null(viewModel.NameReadOnlyHint);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenAsync_ResetsReadOnlyState_WhenNavigatingFromRolledForwardClassToAddState()
    {
        using var env = new LockTestEnvironment(Now);
        var (rolledId, groupId) = await SeedClassAsync(env, ClassInstanceStatus.RolledForward);
        await SeedSuccessorAsync(env, groupId, "6A");
        var viewModel = Create(env);
        await viewModel.OpenAsync(rolledId);
        Assert.True(viewModel.IsNameReadOnly);

        await viewModel.OpenAsync(null);

        Assert.False(viewModel.IsEditing);
        Assert.Equal(ClassInstanceStatus.Active, viewModel.InstanceStatus);
        Assert.Null(viewModel.SuccessorName);
        Assert.True(viewModel.IsNameEditable);
        Assert.False(viewModel.HasNameReadOnlyHint);
    }

    [Fact]
    public async Task SaveCommand_IsNotExecutable_ForActiveClassInLockedClosedYear_WhileNameStaysEditable()
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, _) = await SeedClassAsync(env, ClassInstanceStatus.Active, SchoolYearStatus.Closed);
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);
        viewModel.Name = "5B";

        Assert.True(viewModel.IsNameEditable);
        Assert.False(viewModel.HasNameReadOnlyHint);
        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task ReadOnlyCommands_StayExecutable_ForRolledForwardClass()
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, _) = await SeedClassAsync(env, ClassInstanceStatus.RolledForward);
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);

        Assert.True(viewModel.OpenGradesCommand.CanExecute(null));
        Assert.True(viewModel.ExportSubjectOverviewCommand.CanExecute(null));
        Assert.True(viewModel.CancelCommand.CanExecute(null));
    }

    [Fact]
    public Task SaveCommand_ShowsRolledForwardTextAndSwitchesToReadOnly_WhenTheClassWasRolledForwardAfterLoad() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, groupId) = await SeedClassAsync(env, ClassInstanceStatus.Active);
        var viewModel = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.Name = "5B";
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));

        await SetStatusAsync(env, classId, ClassInstanceStatus.RolledForward);
        await SeedSuccessorAsync(env, groupId, "6A");
        await viewModel.SaveClassCommand.ExecuteAsync(null);

        Assert.Equal(TextResources.Text("Common_Error"), Assert.Single(env.FakeSnackbar.Titles));
        Assert.Equal(TextResources.Text("Classes_ClassPage_Rename_RolledForward"), Assert.Single(env.FakeSnackbar.Messages));
        Assert.Equal(ClassInstanceStatus.RolledForward, viewModel.InstanceStatus);
        Assert.True(viewModel.IsNameReadOnly);
        Assert.Equal("6A", viewModel.SuccessorName);
        Assert.Contains("6A", viewModel.NameReadOnlyHint, StringComparison.Ordinal);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
        Assert.Equal("5B", viewModel.Name);
        await using var context = new AppDbContext(env.Options);
        Assert.Equal("5A", (await context.ClassInstances.AsNoTracking().SingleAsync(ci => ci.Id == classId)).Name);
    });

    [Fact]
    public Task SaveCommand_ShowsArchivedTextAndSwitchesToReadOnly_WhenTheClassWasArchivedAfterLoad() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (classId, _) = await SeedClassAsync(env, ClassInstanceStatus.Active);
        var viewModel = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.Name = "5B";

        await SetStatusAsync(env, classId, ClassInstanceStatus.Archived);
        await viewModel.SaveClassCommand.ExecuteAsync(null);

        Assert.Equal(TextResources.Text("Classes_ClassPage_Rename_Archived"), Assert.Single(env.FakeSnackbar.Messages));
        Assert.Equal(ClassInstanceStatus.Archived, viewModel.InstanceStatus);
        Assert.Null(viewModel.SuccessorName);
        Assert.Equal(TextResources.Text("Classes_ClassPage_Name_ReadOnly_Archived"), viewModel.NameReadOnlyHint);
        Assert.Equal("5B", viewModel.Name);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    });
}
