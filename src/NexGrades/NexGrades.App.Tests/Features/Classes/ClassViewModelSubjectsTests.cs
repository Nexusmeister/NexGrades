using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.SelectItems;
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

namespace NexGrades.App.Tests.Features.Classes;

/// <summary>Tests assigning and unassigning subjects on the class page: availability, the dialog and the reloaded list.</summary>
[Collection(NavigationParametersState.Name)]
public class ClassViewModelSubjectsTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class FakeSelectItemsDialog(IReadOnlyList<int>? answer) : ISelectItemsDialogService
    {
        public List<SelectItemsRequest> Requests { get; } = [];

        public Task<IReadOnlyList<int>?> AskAsync(SelectItemsRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(answer);
        }
    }

    /// <summary>
    /// Wraps the shared factory for the subject service only: it can let the next creations succeed and then throw, or
    /// hold the next creation until released.
    /// </summary>
    private sealed class ControlledFactory(IDbContextFactory<AppDbContext> inner) : IDbContextFactory<AppDbContext>
    {
        private int _remainingSuccesses = int.MaxValue;
        private TaskCompletionSource? _release;
        private TaskCompletionSource? _entered;

        public void FailAfter(int successes) => _remainingSuccesses = successes;

        public Task HoldNextCreationAsync(out Action release)
        {
            var releaseSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var enteredSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = releaseSource;
            _entered = enteredSource;
            release = () => releaseSource.TrySetResult();
            return enteredSource.Task;
        }

        public AppDbContext CreateDbContext() => inner.CreateDbContext();

        public async Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Decrement(ref _remainingSuccesses) < 0)
            {
                throw new InvalidOperationException("Simulated read failure.");
            }

            var release = Interlocked.Exchange(ref _release, null);
            var entered = Interlocked.Exchange(ref _entered, null);
            if (release is not null && entered is not null)
            {
                entered.TrySetResult();
                await release.Task;
            }

            return await inner.CreateDbContextAsync(cancellationToken);
        }
    }

    private sealed class OpenableClassViewModel(
        LockTestEnvironment env,
        ISelectItemsDialogService dialog,
        IDbContextFactory<AppDbContext>? subjectFactory = null,
        ILogger<ClassViewModel>? logger = null)
        : ClassViewModel(
            FormLeaveGuardTests.CountingNavigation.Create(out _), env.Snackbar, env.Factory, new ClassService(env.Factory), null!, null!, null!,
            FakeContentDialogService.Create(Wpf.Ui.Controls.ContentDialogResult.None).Service,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            new SubjectAssignmentService(subjectFactory ?? env.Factory, env.Clock), dialog, new EnrollmentService(subjectFactory ?? env.Factory), logger ?? NullLogger<ClassViewModel>.Instance)
    {
        public Task OpenAsync(int classInstanceId) => OnNavigatedToAsync((object?)classInstanceId);
    }

    private sealed record Seeded(int YearId, int ClassId);

    private static async Task<Seeded> SeedClassAsync(LockTestEnvironment env, SchoolYearStatus status = SchoolYearStatus.Active)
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
        context.AddRange(year, group, instance);
        await context.SaveChangesAsync();
        return new Seeded(year.Id, instance.Id);
    }

    private static async Task<int> AddSubjectAsync(LockTestEnvironment env, string name)
    {
        await using var context = new AppDbContext(env.Options);
        var subject = new Subject { Name = name, ShortCode = name[..2].ToUpperInvariant() };
        subject.BucketTemplates.Add(new BucketTemplate { Name = "Written", Weight = 100m, SortOrder = 1 });
        context.Add(subject);
        await context.SaveChangesAsync();
        return subject.Id;
    }

    private static async Task<int> AssignAsync(LockTestEnvironment env, int classId, int subjectId)
    {
        await using var context = new AppDbContext(env.Options);
        var subjectInstance = new SubjectInstance { ClassInstanceId = classId, SubjectId = subjectId };
        subjectInstance.GradeBuckets.Add(new GradeBucket { Name = "Written", Weight = 100m, SortOrder = 1 });
        context.Add(subjectInstance);
        await context.SaveChangesAsync();
        return subjectInstance.Id;
    }

    private static async Task AddGradeAsync(LockTestEnvironment env, int subjectInstanceId)
    {
        await using var context = new AppDbContext(env.Options);
        var student = new Student { FirstName = "Test", LastName = "Alpha" };
        var bucket = await context.GradeBuckets.FirstAsync(b => b.SubjectInstanceId == subjectInstanceId);
        context.Add(new Grade { GradeBucketId = bucket.Id, Student = student, Value = 2.0m, RecordedOn = new DateOnly(2025, 9, 15) });
        await context.SaveChangesAsync();
    }

    private static async Task<List<SubjectInstance>> LoadInstancesAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.SubjectInstances.AsNoTracking().ToListAsync();
    }

    [Theory]
    [InlineData(SchoolYearStatus.Planned)]
    [InlineData(SchoolYearStatus.Closed)]
    public async Task AssignSubjectsCommand_CannotExecute_ForClassInAPlannedOrClosedYear(SchoolYearStatus status)
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env, status);
        await AddSubjectAsync(env, "Subject A");
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog([]));

        await viewModel.OpenAsync(seeded.ClassId);

        Assert.False(viewModel.CanChangeSubjects);
        Assert.False(viewModel.AssignSubjectsCommand.CanExecute(null));
        Assert.True(viewModel.ShowSubjectsReadOnlyHint);
    }

    [Fact]
    public async Task AssignSubjectsCommand_CanExecute_ForClassInTheActiveYear()
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog([]));

        await viewModel.OpenAsync(seeded.ClassId);

        Assert.True(viewModel.CanChangeSubjects);
        Assert.True(viewModel.AssignSubjectsCommand.CanExecute(null));
    }

    [Fact]
    public Task AssignSubjectsCommand_AddsTheChosenSubjects_AndKeepsTheTypedClassName() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var subjectA = await AddSubjectAsync(env, "Subject A");
        await AddSubjectAsync(env, "Subject B");
        var dialog = new FakeSelectItemsDialog([subjectA]);
        var viewModel = new OpenableClassViewModel(env, dialog);
        await viewModel.OpenAsync(seeded.ClassId);
        viewModel.Name = "6A";

        await viewModel.AssignSubjectsCommand.ExecuteAsync(null);

        Assert.Equal("6A", viewModel.Name);
        var row = Assert.Single(viewModel.Subjects);
        Assert.Equal("Subject A", row.SubjectName);
        Assert.Equal(2, Assert.Single(dialog.Requests).Items.Count);
        Assert.Equal(subjectA, Assert.Single(await LoadInstancesAsync(env)).SubjectId);
    });

    [Fact]
    public async Task AssignSubjectsCommand_WritesNothing_WhenTheDialogIsCancelled()
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        await AddSubjectAsync(env, "Subject A");
        var dialog = new FakeSelectItemsDialog(null);
        var viewModel = new OpenableClassViewModel(env, dialog);
        await viewModel.OpenAsync(seeded.ClassId);

        await viewModel.AssignSubjectsCommand.ExecuteAsync(null);

        Assert.Single(dialog.Requests);
        Assert.Empty(viewModel.Subjects);
        Assert.Empty(await LoadInstancesAsync(env));
        Assert.Empty(env.FakeSnackbar.Titles);
    }

    [Fact]
    public Task AssignSubjectsCommand_ShowsInfoWithoutAsking_WhenTheCatalogueIsEmpty() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var dialog = new FakeSelectItemsDialog([1]);
        var viewModel = new OpenableClassViewModel(env, dialog);
        await viewModel.OpenAsync(seeded.ClassId);

        await viewModel.AssignSubjectsCommand.ExecuteAsync(null);

        Assert.Empty(dialog.Requests);
        Assert.Equal(TextResources.Text("Common_Info"), Assert.Single(env.FakeSnackbar.Titles));
        Assert.Equal(TextResources.Text("Classes_ClassPage_Assign_NoSubjects"), Assert.Single(env.FakeSnackbar.Messages));
        Assert.Empty(await LoadInstancesAsync(env));
    });

    [Fact]
    public Task AssignSubjectsCommand_ShowsInfoWithoutAsking_WhenEverySubjectIsAssigned() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var subjectA = await AddSubjectAsync(env, "Subject A");
        await AssignAsync(env, seeded.ClassId, subjectA);
        var dialog = new FakeSelectItemsDialog([subjectA]);
        var viewModel = new OpenableClassViewModel(env, dialog);
        await viewModel.OpenAsync(seeded.ClassId);

        await viewModel.AssignSubjectsCommand.ExecuteAsync(null);

        Assert.Empty(dialog.Requests);
        Assert.Equal(TextResources.Text("Common_Info"), Assert.Single(env.FakeSnackbar.Titles));
        Assert.Equal(TextResources.Text("Classes_ClassPage_Assign_NoneAvailable"), Assert.Single(env.FakeSnackbar.Messages));
        Assert.Single(await LoadInstancesAsync(env));
    });

    [Fact]
    public Task UnassignSubjectCommand_RemovesTheRow_WhenTheSubjectHasNoGrades() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var subjectA = await AddSubjectAsync(env, "Subject A");
        await AssignAsync(env, seeded.ClassId, subjectA);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));
        await viewModel.OpenAsync(seeded.ClassId);
        var row = Assert.Single(viewModel.Subjects);
        Assert.True(row.CanUnassign);
        Assert.True(viewModel.UnassignSubjectCommand.CanExecute(row));

        await viewModel.UnassignSubjectCommand.ExecuteAsync(row);

        Assert.Empty(viewModel.Subjects);
        Assert.NotNull(Assert.Single(await LoadInstancesAsync(env)).UnassignedOn);
        Assert.Equal(TextResources.Text("Common_Success"), Assert.Single(env.FakeSnackbar.Titles));
    });

    [Fact]
    public async Task UnassignSubjectCommand_CannotExecute_ForARowWithGrades()
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var subjectA = await AddSubjectAsync(env, "Subject A");
        var subjectInstanceId = await AssignAsync(env, seeded.ClassId, subjectA);
        await AddGradeAsync(env, subjectInstanceId);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null));

        await viewModel.OpenAsync(seeded.ClassId);

        var row = Assert.Single(viewModel.Subjects);
        Assert.False(row.CanUnassign);
        Assert.False(viewModel.UnassignSubjectCommand.CanExecute(row));
    }

    [Fact]
    public Task UnassignSubjectCommand_KeepsTheList_AndLogsOneWarning_WhenTheReloadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var subjectA = await AddSubjectAsync(env, "Secret Subject A");
        await AssignAsync(env, seeded.ClassId, subjectA);
        var factory = new ControlledFactory(env.Factory);
        var logger = new CapturingLogger<ClassViewModel>();
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null), factory, logger);
        await viewModel.OpenAsync(seeded.ClassId);
        var row = Assert.Single(viewModel.Subjects);
        var before = viewModel.Subjects;
        factory.FailAfter(1); // the write succeeds, the reload throws

        await viewModel.UnassignSubjectCommand.ExecuteAsync(row);

        Assert.NotNull(Assert.Single(await LoadInstancesAsync(env)).UnassignedOn);
        Assert.Same(before, viewModel.Subjects);
        Assert.Same(row, Assert.Single(viewModel.Subjects));
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain("Secret", entry.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    });

    [Fact]
    public Task AssignSubjectsCommand_KeepsTheList_AndLogsOneWarning_WhenTheReloadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var subjectA = await AddSubjectAsync(env, "Secret Subject A");
        var subjectB = await AddSubjectAsync(env, "Secret Subject B");
        await AssignAsync(env, seeded.ClassId, subjectA);
        var factory = new ControlledFactory(env.Factory);
        var logger = new CapturingLogger<ClassViewModel>();
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog([subjectB]), factory, logger);
        await viewModel.OpenAsync(seeded.ClassId);
        var before = viewModel.Subjects;
        factory.FailAfter(1); // the write succeeds, the reload throws

        await viewModel.AssignSubjectsCommand.ExecuteAsync(null);

        Assert.Equal(2, (await LoadInstancesAsync(env)).Count);
        Assert.Same(before, viewModel.Subjects);
        Assert.Single(viewModel.Subjects);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain("Secret", entry.Message, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData(SchoolYearStatus.Active, true)]
    [InlineData(SchoolYearStatus.Planned, false)]
    public async Task SubjectSectionFlags_AreFalseUntilLoaded_ThenFollowTheClass(SchoolYearStatus status, bool canChange)
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env, status);
        var factory = new ControlledFactory(env.Factory);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog(null), factory);
        var entered = factory.HoldNextCreationAsync(out var release);

        var opening = viewModel.OpenAsync(seeded.ClassId);
        await entered;

        Assert.True(viewModel.IsEditing);
        Assert.False(viewModel.SubjectsLoaded);
        Assert.False(viewModel.ShowSubjectActions);
        Assert.False(viewModel.ShowSubjectsReadOnlyHint);

        release();
        await opening;

        Assert.True(viewModel.SubjectsLoaded);
        Assert.Equal(canChange, viewModel.ShowSubjectActions);
        Assert.Equal(!canChange, viewModel.ShowSubjectsReadOnlyHint);
    }

    [Fact]
    public async Task SubjectCommands_CannotExecute_WhenTheYearLockIsNotWritable()
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedClassAsync(env);
        var subjectA = await AddSubjectAsync(env, "Subject A");
        var subjectB = await AddSubjectAsync(env, "Subject B");
        await AssignAsync(env, seeded.ClassId, subjectA);
        var viewModel = new OpenableClassViewModel(env, new FakeSelectItemsDialog([subjectB]));
        await viewModel.OpenAsync(seeded.ClassId);
        var row = Assert.Single(viewModel.Subjects);
        Assert.True(viewModel.AssignSubjectsCommand.CanExecute(null));
        Assert.True(viewModel.UnassignSubjectCommand.CanExecute(row));

        // The year is closed behind the page's back; the lock state follows after a refresh.
        await using (var context = new AppDbContext(env.Options))
        {
            var year = await context.SchoolYears.SingleAsync(sy => sy.Id == seeded.YearId);
            year.Status = SchoolYearStatus.Closed;
            year.ClosedOn = new DateTime(2026, 7, 31);
            await context.SaveChangesAsync();
        }

        await viewModel.YearLock.RefreshAsync();

        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.AssignSubjectsCommand.CanExecute(null));
        Assert.False(viewModel.UnassignSubjectCommand.CanExecute(row));
    }
}
