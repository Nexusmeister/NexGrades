using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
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

/// <summary>Tests editing a student's joined date on the class page: edit state, unsaved-change tracking, save outcomes and the year lock.</summary>
[Collection(NavigationParametersState.Name)]
public class ClassViewModelJoinedOnTests
{
    private static readonly DateTime Now = new(2025, 10, 1);
    private static readonly DateTime OriginalJoinedOn = new(2025, 9, 1);

    private sealed class OpenableClassViewModel(
        LockTestEnvironment env, EnrollmentService enrollmentService, IContentDialogService dialogs, ILogger<ClassViewModel> logger)
        : ClassViewModel(
            FormLeaveGuardTests.CountingNavigation.Create(out _), env.Snackbar, env.Factory, new ClassService(env.Factory), null!, null!, null!, dialogs,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            new SubjectAssignmentService(env.Factory, env.Clock), null!, enrollmentService, logger)
    {
        public Task OpenAsync(int classInstanceId) => OnNavigatedToAsync((object?)classInstanceId);
    }

    private static async Task<(int YearId, int ClassId)> SeedAsync(LockTestEnvironment env, SchoolYearStatus status = SchoolYearStatus.Active)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = status,
            ClosedOn = status == SchoolYearStatus.Closed ? new DateTime(2026, 7, 31) : null,
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var student = new Student { FirstName = "Anna", LastName = "Schmidt" };
        context.AddRange(year, group, instance, student, new Enrollment { Student = student, ClassInstance = instance, JoinedOn = OriginalJoinedOn });
        await context.SaveChangesAsync();
        return (year.Id, instance.Id);
    }

    private static (OpenableClassViewModel ViewModel, FakeContentDialogService Dialog) Create(
        LockTestEnvironment env, EnrollmentService? service = null, ILogger<ClassViewModel>? logger = null)
    {
        var (dialogs, fake) = FakeContentDialogService.Create(Wpf.Ui.Controls.ContentDialogResult.None);
        return (new OpenableClassViewModel(
            env, service ?? new EnrollmentService(env.Factory), dialogs, logger ?? NullLogger<ClassViewModel>.Instance), fake);
    }

    private static async Task<DateTime> StoredJoinedOnAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        return (await context.Enrollments.AsNoTracking().SingleAsync()).JoinedOn;
    }

    [Fact]
    public Task BeginEditJoinedOnCommand_SetsEditState_ForARow() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classId) = await SeedAsync(env);
        var (viewModel, _) = Create(env);
        await viewModel.OpenAsync(classId);
        var row = Assert.Single(viewModel.ActiveStudents);

        viewModel.BeginEditJoinedOnCommand.Execute(row);

        Assert.True(viewModel.IsEditingJoinedOn);
        Assert.Same(row, viewModel.EditingJoinedStudent);
        Assert.Equal(OriginalJoinedOn, viewModel.JoinedOnInput);
        Assert.Equal(new DateTime(2025, 8, 1), viewModel.EarliestJoinedOn);
        Assert.Equal(new DateTime(2026, 7, 31), row.LatestJoinedOn);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsLeaving_WhenJoinedOnEditIsOpenedUnchanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classId) = await SeedAsync(env);
        var (viewModel, dialog) = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);

        Assert.True(await viewModel.CanLeaveAsync());
        Assert.Equal(0, dialog.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsLeaving_WhenStoredJoinedOnHasATimeOfDay() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classId) = await SeedAsync(env);
        await using (var context = new AppDbContext(env.Options))
        {
            var enrollment = await context.Enrollments.SingleAsync();
            enrollment.JoinedOn = OriginalJoinedOn.AddHours(13).AddMinutes(45);
            await context.SaveChangesAsync();
        }

        var (viewModel, dialog) = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);
        // A DatePicker hands back the date only.
        viewModel.JoinedOnInput = OriginalJoinedOn;

        Assert.True(await viewModel.CanLeaveAsync());
        Assert.Equal(0, dialog.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_AsksFirst_WhenJoinedOnInputWasChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classId) = await SeedAsync(env);
        var (viewModel, dialog) = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 9, 20);

        Assert.False(await viewModel.CanLeaveAsync());
        Assert.Equal(1, dialog.Shown);
    });

    [Fact]
    public Task CancelEditJoinedOnCommand_ClearsEditState_AndNoLongerCountsAsUnsaved() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classId) = await SeedAsync(env);
        var (viewModel, dialog) = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 9, 20);

        viewModel.CancelEditJoinedOnCommand.Execute(null);

        Assert.False(viewModel.IsEditingJoinedOn);
        Assert.Null(viewModel.EditingJoinedStudent);
        Assert.Null(viewModel.JoinedOnInput);
        Assert.True(await viewModel.CanLeaveAsync());
        Assert.Equal(0, dialog.Shown);
        Assert.Equal(OriginalJoinedOn, await StoredJoinedOnAsync(env));
    });

    [Fact]
    public Task SaveJoinedOnCommand_UpdatesRowAndClearsEditState_ForDateInsideYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classId) = await SeedAsync(env);
        var (viewModel, _) = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 9, 20);

        await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsEditingJoinedOn);
        Assert.Null(viewModel.JoinedOnInput);
        Assert.Equal(new DateTime(2025, 9, 20), Assert.Single(viewModel.ActiveStudents).JoinedOn);
        Assert.Equal(new DateTime(2025, 9, 20), await StoredJoinedOnAsync(env));
        Assert.Single(env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveJoinedOnCommand_KeepsEditOpenAndShowsFailure_ForDateOutsideYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classId) = await SeedAsync(env);
        var (viewModel, _) = Create(env);
        await viewModel.OpenAsync(classId);
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 7, 31);

        await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsEditingJoinedOn);
        Assert.Equal(new DateTime(2025, 7, 31), viewModel.JoinedOnInput);
        Assert.Equal(OriginalJoinedOn, Assert.Single(viewModel.ActiveStudents).JoinedOn);
        Assert.Equal(OriginalJoinedOn, await StoredJoinedOnAsync(env));
        Assert.Single(env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task BeginEditJoinedOnCommand_IsNotExecutable_ForLockedClosedYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedAsync(env, SchoolYearStatus.Closed);
        var (viewModel, _) = Create(env);
        await viewModel.OpenAsync(classId);
        var row = Assert.Single(viewModel.ActiveStudents);

        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.BeginEditJoinedOnCommand.CanExecute(row));

        await env.Monitor.UnlockAsync(yearId, Now.AddHours(1), "Test unlock");

        Assert.True(viewModel.BeginEditJoinedOnCommand.CanExecute(row));
    });

    [Fact]
    public Task SaveJoinedOnCommand_RefreshesTheLockAndKeepsTheInput_WhenTheYearWasLockedBehindTheBack() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classId) = await SeedAsync(env, SchoolYearStatus.Closed);
        await env.SetUnlockedUntilAsync(yearId, Now.AddHours(1));
        var enforcing = new QueryGatedContextFactory(
            new DbContextOptionsBuilder<AppDbContext>(env.Options).AddInterceptors(new ClosedYearAuditInterceptor(env.Clock)).Options);
        var (viewModel, _) = Create(env, new EnrollmentService(enforcing));
        await viewModel.OpenAsync(classId);
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 9, 20);
        Assert.True(viewModel.YearLock.IsWritable);

        await env.SetUnlockedUntilAsync(yearId, null);
        await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.SaveJoinedOnCommand.CanExecute(null));
        Assert.True(viewModel.IsEditingJoinedOn);
        Assert.Equal(new DateTime(2025, 9, 20), viewModel.JoinedOnInput);
        Assert.Single(env.FakeSnackbar.Titles);
        Assert.Equal(OriginalJoinedOn, await StoredJoinedOnAsync(env));
    });

    [Theory]
    [InlineData(false, LogLevel.Information, "A change of a joined date was rejected.")]
    [InlineData(true, LogLevel.Warning, "Saving a joined date failed.")]
    public Task SaveJoinedOnCommand_LogsTheOutcome_WhenNothingIsSaved(bool databaseFails, LogLevel level, string message) =>
        StaTestRunner.RunAsync(async () =>
        {
            using var env = new LockTestEnvironment(Now);
            var (_, classId) = await SeedAsync(env);
            var logger = new CapturingLogger<ClassViewModel>();
            var service = databaseFails
                ? new EnrollmentService(new FlakyContextFactory(env.Factory, 0))
                : new EnrollmentService(env.Factory);
            var (viewModel, _) = Create(env, service, logger);
            await viewModel.OpenAsync(classId);
            viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);

            // A date before the school year is rejected by the Domain.
            viewModel.JoinedOnInput = databaseFails ? new DateTime(2025, 9, 20) : new DateTime(2025, 7, 31);

            await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

            var entry = Assert.Single(logger.Entries);
            Assert.Equal(level, entry.Level);
            Assert.Equal(message, entry.Message);
            Assert.NotNull(entry.Exception);
        });
}
