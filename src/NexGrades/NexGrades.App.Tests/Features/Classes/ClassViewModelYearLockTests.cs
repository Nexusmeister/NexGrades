using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui;

namespace NexGrades.App.Tests.Features.Classes;

/// <summary>Tests how the class form follows the year lock: Save availability, kept input and a write refused by a lock.</summary>
[Collection(NavigationParametersState.Name)]
public class ClassViewModelYearLockTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class OpenableClassViewModel(
        LockTestEnvironment env, IDbContextFactory<AppDbContext> dbFactory, ClassService classService, INavigationService navigation, IContentDialogService? dialogs = null)
        : ClassViewModel(navigation, env.Snackbar, dbFactory, classService, null!, null!, null!, dialogs ?? FakeContentDialogService.Create(Wpf.Ui.Controls.ContentDialogResult.None).Service,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            new SubjectAssignmentService(dbFactory, env.Clock), null!, new EnrollmentService(dbFactory), NullLogger<ClassViewModel>.Instance)
    {
        public Task OpenAsync(int? classInstanceId) => OnNavigatedToAsync(classInstanceId);
    }

    private static OpenableClassViewModel Create(LockTestEnvironment env, IDbContextFactory<AppDbContext>? dbFactory = null, ClassService? classService = null) =>
        new(env, dbFactory ?? env.Factory, classService ?? new ClassService(env.Factory), FormLeaveGuardTests.CountingNavigation.Create(out _));

    private static async Task<(int YearId, int ClassId)> SeedClassAsync(
        LockTestEnvironment env, SchoolYearStatus status, string label, string className, DateTime? unlockedUntil = null)
    {
        await using var context = new AppDbContext(env.Options);
        var start = new DateTime(status == SchoolYearStatus.Active ? 2025 : 2024, 8, 1);
        var year = new SchoolYear
        {
            Label = label,
            StartDate = start,
            EndDate = start.AddYears(1).AddDays(-1),
            Status = status,
            ClosedOn = status == SchoolYearStatus.Closed ? start.AddYears(1) : null,
            UnlockedUntil = unlockedUntil,
            UnlockReason = unlockedUntil is null ? null : "Test unlock",
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = className };
        context.AddRange(year, group, instance);
        await context.SaveChangesAsync();
        return (year.Id, instance.Id);
    }

    private static async Task<int> SeedActiveYearAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        };
        context.Add(year);
        await context.SaveChangesAsync();
        return year.Id;
    }

    [Fact]
    public async Task SaveCommand_IsExecutable_ForClassInActiveYear()
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedClassAsync(env, SchoolYearStatus.Active, "2025/26", "5A");
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);

        Assert.Equal(yearId, viewModel.YearLock.SchoolYearId);
        Assert.True(viewModel.YearLock.IsWritable);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveCommand_IsNotExecutable_ForClassInLockedClosedYear_ButReadOnlyCommandsAre()
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedClassAsync(env, SchoolYearStatus.Closed, "2024/25", "5A");
        var viewModel = Create(env);

        await viewModel.OpenAsync(classId);
        viewModel.Name = "6A";

        Assert.Null(viewModel.ClassValidationMessage);
        Assert.Equal(yearId, viewModel.YearLock.SchoolYearId);
        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
        Assert.True(viewModel.OpenGradesCommand.CanExecute(null));
        Assert.True(viewModel.ExportSubjectOverviewCommand.CanExecute(null));
        Assert.True(viewModel.CancelCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveCommand_FollowsTheLock_WhenTheYearIsUnlockedAndLockedAgain()
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedClassAsync(env, SchoolYearStatus.Closed, "2024/25", "5A");
        var viewModel = Create(env);
        await viewModel.OpenAsync(classId);
        var changes = 0;
        viewModel.SaveClassCommand.CanExecuteChanged += (_, _) => changes++;

        await env.Monitor.UnlockAsync(yearId, Now.AddHours(1), "Test unlock");

        Assert.True(viewModel.YearLock.IsWritable);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));
        Assert.True(changes >= 1);

        var afterUnlock = changes;
        await env.Monitor.RelockAsync(yearId);

        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
        Assert.True(changes > afterUnlock);
    }

    [Fact]
    public Task Name_IsKept_WhenWritabilityChanges() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedClassAsync(env, SchoolYearStatus.Closed, "2024/25", "5A");
        var (dialogs, fake) = FakeContentDialogService.Create(Wpf.Ui.Controls.ContentDialogResult.None);
        var viewModel = new OpenableClassViewModel(env, env.Factory, new ClassService(env.Factory), FormLeaveGuardTests.CountingNavigation.Create(out _), dialogs);
        await viewModel.OpenAsync(classId);
        viewModel.Name = "6A";

        await env.Monitor.UnlockAsync(yearId, Now.AddHours(1), "Test unlock");
        Assert.Equal("6A", viewModel.Name);

        await env.Monitor.RelockAsync(yearId);
        Assert.Equal("6A", viewModel.Name);

        // The typed name still counts as an unsaved change, so leaving asks.
        Assert.False(await viewModel.CanLeaveAsync());
        Assert.Equal(1, fake.Shown);

        Assert.True(viewModel.IsEditing);
    });

    [Fact]
    public async Task OpenAsync_UsesActiveYear_AndSaveIsExecutable_InAddMode()
    {
        using var env = new LockTestEnvironment(Now);
        var activeId = await SeedActiveYearAsync(env);
        var viewModel = Create(env);

        await viewModel.OpenAsync(null);
        viewModel.Name = "5A";

        Assert.False(viewModel.IsEditing);
        Assert.Equal(activeId, viewModel.YearLock.SchoolYearId);
        Assert.True(viewModel.YearLock.IsWritable);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveCommand_IsNotExecutable_InAddModeWithoutActiveYear()
    {
        using var env = new LockTestEnvironment(Now);
        var viewModel = Create(env);

        await viewModel.OpenAsync(null);
        viewModel.Name = "5A";

        Assert.Null(viewModel.ClassValidationMessage);
        Assert.Null(viewModel.YearLock.SchoolYearId);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public Task SaveCommand_RefreshesTheLockAndKeepsTheForm_WhenTheYearWasLockedBehindTheBack() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedClassAsync(env, SchoolYearStatus.Closed, "2024/25", "5A", unlockedUntil: Now.AddHours(1));
        var enforcing = new QueryGatedContextFactory(
            new DbContextOptionsBuilder<AppDbContext>(env.Options).AddInterceptors(new ClosedYearAuditInterceptor(env.Clock)).Options);
        var navigation = FormLeaveGuardTests.CountingNavigation.Create(out var counter);
        var viewModel = new OpenableClassViewModel(env, env.Factory, new ClassService(enforcing), navigation);
        await viewModel.OpenAsync(classId);
        viewModel.Name = "6A";
        Assert.True(viewModel.YearLock.IsWritable);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));

        await env.SetUnlockedUntilAsync(yearId, null);
        await viewModel.SaveClassCommand.ExecuteAsync(null);

        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));
        Assert.Equal("6A", viewModel.Name);
        Assert.Single(env.FakeSnackbar.Titles);
        Assert.Equal(0, counter.BackCalls);
        await using var context = new AppDbContext(env.Options);
        Assert.Equal("5A", (await context.ClassInstances.AsNoTracking().SingleAsync(ci => ci.Id == classId)).Name);
    });

    [Fact]
    public async Task OpenAsync_IgnoresASupersededLoad_WhenAnotherClassIsOpenedMeanwhile()
    {
        using var env = new LockTestEnvironment(Now);
        var (_, closedClassId) = await SeedClassAsync(env, SchoolYearStatus.Closed, "2024/25", "Old class");
        var (activeYearId, activeClassId) = await SeedClassAsync(env, SchoolYearStatus.Active, "2025/26", "New class");
        var gated = new QueryGatedContextFactory(env.Options);
        var viewModel = Create(env, gated);

        var held = gated.HoldNextQueryAsync(out var release);
        var first = viewModel.OpenAsync(closedClassId);
        await held;
        await viewModel.OpenAsync(activeClassId);
        release();
        await first;

        Assert.Equal(activeYearId, viewModel.YearLock.SchoolYearId);
        Assert.True(viewModel.YearLock.IsWritable);
        Assert.Equal("New class", viewModel.Name);
        Assert.True(viewModel.SaveClassCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenAsync_SubscribesToWritabilityOnce_WhenOpenedRepeatedly()
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedClassAsync(env, SchoolYearStatus.Closed, "2024/25", "5A");
        var viewModel = Create(env);
        await viewModel.OpenAsync(classId);
        await viewModel.OpenAsync(classId);
        await viewModel.OpenAsync(classId);
        var changes = 0;
        viewModel.SaveClassCommand.CanExecuteChanged += (_, _) => changes++;

        await env.Monitor.UnlockAsync(yearId, Now.AddHours(1), "Test unlock");

        Assert.Equal(1, changes);
    }
}
