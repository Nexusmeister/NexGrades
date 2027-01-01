using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.SchoolYears;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.SchoolYears;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.SchoolYears;

[Collection(NavigationParametersState.Name)]
public class SchoolYearViewModelTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 12, 0, 0);
    private static readonly DateTime NextStart = new(2026, 8, 1);
    private static readonly DateTime NextEnd = new(2027, 7, 31);

    private sealed record Harness(
        SchoolYearViewModel ViewModel, FakeContentDialogService Dialog, LockTestEnvironment Env);

    private static Harness Create(
        LockTestEnvironment env,
        ContentDialogResult answer = ContentDialogResult.None,
        IDbContextFactory<AppDbContext>? database = null,
        ILogger<SchoolYearViewModel>? logger = null)
    {
        database ??= env.Factory;
        var factory = new YearLockViewModelFactory(
            env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance);
        var closedYears = new ClosedYearsViewModel(
            env.Monitor, factory, env.Snackbar, NullLogger<ClosedYearsViewModel>.Instance);
        var (dialogService, dialog) = FakeContentDialogService.Create(answer);
        var navigator = new PageNavigator(FakeNavigationService.Create(), NullLogger<PageNavigator>.Instance, _ => { });
        var viewModel = new SchoolYearViewModel(
            navigator,
            FakeNavigationService.Create(),
            env.Snackbar,
            dialogService,
            env.Clock,
            new SchoolYearService(database, env.Clock, NullLogger<SchoolYearService>.Instance),
            new RolloverService(database, env.Clock),
            new YearCloseService(database, env.Clock, NullLogger<YearCloseService>.Instance),
            closedYears,
            logger ?? NullLogger<SchoolYearViewModel>.Instance);
        return new Harness(viewModel, dialog, env);
    }

    private static async Task SeedActiveAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        context.SchoolYears.Add(new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        });
        await context.SaveChangesAsync();
    }

    private static async Task<int> SeedActiveAndPlannedAsync(LockTestEnvironment env)
    {
        await SeedActiveAsync(env);
        await using var context = new AppDbContext(env.Options);
        var planned = new SchoolYear { Label = "2026/27", StartDate = NextStart, EndDate = NextEnd, Status = SchoolYearStatus.Planned };
        context.SchoolYears.Add(planned);
        await context.SaveChangesAsync();
        return planned.Id;
    }

    private static async Task<SchoolYear> LoadAsync(LockTestEnvironment env, int id)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.SchoolYears.AsNoTracking().SingleAsync(sy => sy.Id == id);
    }

    [Fact]
    public Task OnNavigatedToAsync_LoadsThePlannedYearIntoTheFields_WhenOneExists() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.IsNextYearCreated);
        Assert.Equal("2026/27", viewModel.NextYearLabel);
        Assert.Equal(NextStart, viewModel.NextYearStart);
        Assert.Equal(NextEnd, viewModel.NextYearEnd);
        Assert.False(viewModel.CreateNextYearCommand.CanExecute(null));
    });

    [Fact]
    public Task OnNavigatedToAsync_LogsAWarningAndShowsAnError_WhenTheLoadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var logger = new CapturingLogger<SchoolYearViewModel>();
        var viewModel = Create(env, database: new FlakyContextFactory(env.Factory, 0), logger: logger).ViewModel;

        await viewModel.OnNavigatedToAsync();

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Loading the school year page failed.", entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.False(viewModel.IsBusy);
    });

    [Fact]
    public Task ApplyClassChoicesCommand_LogsAWarningAndShowsAnError_WhenTheClassReloadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        await using (var context = new AppDbContext(env.Options))
        {
            var activeId = await context.SchoolYears.Where(sy => sy.Status == SchoolYearStatus.Active).Select(sy => sy.Id).SingleAsync();
            context.ClassInstances.Add(new ClassInstance
            {
                Name = "Test class",
                SchoolYearId = activeId,
                ClassGroup = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYearId = activeId },
                Status = ClassInstanceStatus.Active,
            });
            await context.SaveChangesAsync();
        }

        var database = new FlakyContextFactory(env.Factory, int.MaxValue);
        var logger = new CapturingLogger<SchoolYearViewModel>();
        var viewModel = Create(env, ContentDialogResult.Primary, database, logger).ViewModel;
        await viewModel.OnNavigatedToAsync();
        Assert.Single(viewModel.Classes).Choice = ClassYearEndChoice.Archive;

        // One context is enough to archive the class; reading the class states afterwards then fails.
        database.Allow(1);
        await viewModel.ApplyClassChoicesCommand.ExecuteAsync(null);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Reloading the class states of the end-of-year flow failed.", entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Equal("Error", env.FakeSnackbar.Titles[0]);
    });

    [Fact]
    public Task EditNextYearCommand_CannotExecute_WithoutAPlannedYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var viewModel = Create(env).ViewModel;

        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.EditNextYearCommand.CanExecute(null));
        Assert.False(viewModel.ContinueToClassesCommand.CanExecute(null));
    });

    [Fact]
    public Task EditNextYearCommand_OpensTheNextYearStep_WithAPlannedYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.EditNextYearCommand.CanExecute(null));
        viewModel.EditNextYearCommand.Execute(null);

        Assert.Equal(EndYearStep.NextYear, viewModel.CurrentStep);
        Assert.True(viewModel.IsNextYearStep);
    });

    [Fact]
    public Task SaveNextYearCommand_CannotExecute_WhenNothingChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;

        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.SaveNextYearCommand.CanExecute(null));
    });

    [Fact]
    public Task SaveNextYearCommand_CanExecute_AfterTheLabelChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();

        viewModel.NextYearLabel = "Edited";

        Assert.True(viewModel.SaveNextYearCommand.CanExecute(null));
    });

    [Fact]
    public Task SaveNextYearCommand_CanExecute_AfterADateChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();

        viewModel.NextYearStart = NextStart.AddDays(10);

        Assert.True(viewModel.SaveNextYearCommand.CanExecute(null));
    });

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public Task SaveNextYearCommand_CannotExecute_ForEmptyLabel(string label) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();

        viewModel.NextYearLabel = label;

        Assert.False(viewModel.SaveNextYearCommand.CanExecute(null));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SaveNextYearCommand_CannotExecute_WhenStartIsNotBeforeEnd(bool equal) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();

        viewModel.NextYearStart = equal ? NextEnd : NextEnd.AddDays(1);

        Assert.False(viewModel.SaveNextYearCommand.CanExecute(null));
    });

    [Fact]
    public Task SaveNextYearCommand_SavesAndShowsSuccess_ForValidChanges() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var plannedId = await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();
        viewModel.NextYearLabel = "  Edited  ";
        viewModel.NextYearStart = new DateTime(2026, 9, 1);

        await viewModel.SaveNextYearCommand.ExecuteAsync(null);

        var stored = await LoadAsync(env, plannedId);
        Assert.Equal("Edited", stored.Label);
        Assert.Equal(new DateTime(2026, 9, 1), stored.StartDate);
        Assert.Equal(NextEnd, stored.EndDate);
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
        Assert.Equal("Edited", viewModel.NextYearLabel);
        Assert.False(viewModel.SaveNextYearCommand.CanExecute(null));
        Assert.Equal(EndYearStep.Overview, viewModel.CurrentStep);
    });

    [Theory]
    [InlineData(1, "SchoolYears_NextYear_Saved_Moved_One_Format")]
    [InlineData(2, "SchoolYears_NextYear_Saved_Moved_Many_Format")]
    public Task SaveNextYearCommand_SaysHowManyJoinedDatesMoved_WhenTheStartChanges(int students, string key) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var plannedId = await SeedActiveAndPlannedAsync(env);
        await using (var context = new AppDbContext(env.Options))
        {
            var group = new ClassGroup { CohortLabel = "Cohort A", FoundedInSchoolYearId = plannedId };
            var instance = new ClassInstance { ClassGroup = group, SchoolYearId = plannedId, Name = "6A" };
            context.AddRange(group, instance);
            for (var i = 0; i < students; i++)
            {
                context.Enrollments.Add(new Enrollment
                {
                    Student = new Student { FirstName = "Student", LastName = "Test" },
                    ClassInstance = instance,
                    JoinedOn = NextStart,
                });
            }

            await context.SaveChangesAsync();
        }

        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();
        viewModel.NextYearStart = new DateTime(2026, 9, 1);

        await viewModel.SaveNextYearCommand.ExecuteAsync(null);

        Assert.Equal([TextResources.Format(key, students)], env.FakeSnackbar.Messages);
    });

    [Fact]
    public Task SaveNextYearCommand_ShowsErrorAndKeepsTypedValues_WhenTheDomainRejects() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var plannedId = await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();
        viewModel.NextYearLabel = "2025/26";
        viewModel.NextYearStart = new DateTime(2026, 9, 1);

        await viewModel.SaveNextYearCommand.ExecuteAsync(null);

        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.Equal("2025/26", viewModel.NextYearLabel);
        Assert.Equal(new DateTime(2026, 9, 1), viewModel.NextYearStart);
        var stored = await LoadAsync(env, plannedId);
        Assert.Equal("2026/27", stored.Label);
        Assert.Equal(NextStart, stored.StartDate);
        Assert.True(viewModel.SaveNextYearCommand.CanExecute(null));
    });

    [Fact]
    public Task CreateNextYearCommand_CannotExecute_OnceTheNextYearExists() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();
        await viewModel.StartCommand.ExecuteAsync(null);
        Assert.True(viewModel.CreateNextYearCommand.CanExecute(null));

        await viewModel.CreateNextYearCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsNextYearCreated);
        Assert.False(viewModel.CreateNextYearCommand.CanExecute(null));
        Assert.Equal(EndYearStep.Classes, viewModel.CurrentStep);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutPrompt_WhenNothingChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env);
        await viewModel.OnNavigatedToAsync();

        var canLeave = await viewModel.CanLeaveAsync();

        Assert.True(canLeave);
        Assert.Equal(0, dialog.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutPrompt_ForAnUnsavedDraftBeforeTheYearIsCreated() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var (viewModel, dialog, _) = Create(env);
        await viewModel.OnNavigatedToAsync();
        await viewModel.StartCommand.ExecuteAsync(null);
        viewModel.NextYearLabel = "Typed but not created";

        var canLeave = await viewModel.CanLeaveAsync();

        Assert.True(canLeave);
        Assert.Equal(0, dialog.Shown);
        Assert.Equal("Typed but not created", viewModel.NextYearLabel);
    });

    [Fact]
    public Task CanLeaveAsync_PromptsAndStaysWithInput_WhenTheUserKeepsEditing() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env, ContentDialogResult.None);
        await viewModel.OnNavigatedToAsync();
        viewModel.NextYearLabel = "Edited";

        var canLeave = await viewModel.CanLeaveAsync();

        Assert.False(canLeave);
        Assert.Equal(1, dialog.Shown);
        Assert.Equal("Edited", viewModel.NextYearLabel);
    });

    [Fact]
    public Task CanLeaveAsync_PromptsAndRestoresSavedValues_WhenTheUserDiscards() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env, ContentDialogResult.Primary);
        await viewModel.OnNavigatedToAsync();
        viewModel.NextYearLabel = "Edited";
        viewModel.NextYearStart = new DateTime(2026, 9, 1);
        viewModel.NextYearEnd = new DateTime(2027, 6, 30);

        var canLeave = await viewModel.CanLeaveAsync();

        Assert.True(canLeave);
        Assert.Equal(1, dialog.Shown);
        Assert.Equal("2026/27", viewModel.NextYearLabel);
        Assert.Equal(NextStart, viewModel.NextYearStart);
        Assert.Equal(NextEnd, viewModel.NextYearEnd);
        Assert.False(viewModel.SaveNextYearCommand.CanExecute(null));
    });

    [Fact]
    public Task BackCommand_PromptsAndStays_WhenEditsAreUnsavedAndTheUserKeepsEditing() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env, ContentDialogResult.None);
        await viewModel.OnNavigatedToAsync();
        viewModel.EditNextYearCommand.Execute(null);
        viewModel.NextYearLabel = "Edited";

        await viewModel.BackCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.Shown);
        Assert.Equal(EndYearStep.NextYear, viewModel.CurrentStep);
        Assert.Equal("Edited", viewModel.NextYearLabel);
    });

    [Fact]
    public Task BackCommand_PromptsAndGoesBackRestoringValues_WhenTheUserDiscards() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env, ContentDialogResult.Primary);
        await viewModel.OnNavigatedToAsync();
        viewModel.EditNextYearCommand.Execute(null);
        viewModel.NextYearLabel = "Edited";

        await viewModel.BackCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.Shown);
        Assert.Equal(EndYearStep.Overview, viewModel.CurrentStep);
        Assert.Equal("2026/27", viewModel.NextYearLabel);
    });

    [Fact]
    public Task BackCommand_GoesBackWithoutPrompt_WhenNothingChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env);
        await viewModel.OnNavigatedToAsync();
        viewModel.EditNextYearCommand.Execute(null);

        await viewModel.BackCommand.ExecuteAsync(null);

        Assert.Equal(0, dialog.Shown);
        Assert.Equal(EndYearStep.Overview, viewModel.CurrentStep);
    });

    [Fact]
    public Task ContinueToClassesCommand_PromptsAndStays_WhenEditsAreUnsavedAndTheUserKeepsEditing() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env, ContentDialogResult.None);
        await viewModel.OnNavigatedToAsync();
        viewModel.EditNextYearCommand.Execute(null);
        viewModel.NextYearLabel = "Edited";

        await viewModel.ContinueToClassesCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.Shown);
        Assert.Equal(EndYearStep.NextYear, viewModel.CurrentStep);
        Assert.Equal("Edited", viewModel.NextYearLabel);
    });

    [Fact]
    public Task ContinueToClassesCommand_ContinuesAndRestoresValues_WhenTheUserDiscards() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env, ContentDialogResult.Primary);
        await viewModel.OnNavigatedToAsync();
        viewModel.EditNextYearCommand.Execute(null);
        viewModel.NextYearLabel = "Edited";

        await viewModel.ContinueToClassesCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.Shown);
        Assert.Equal(EndYearStep.Classes, viewModel.CurrentStep);
        Assert.Equal("2026/27", viewModel.NextYearLabel);
    });

    [Fact]
    public Task ContinueToClassesCommand_ContinuesWithoutPrompt_WhenNothingChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var (viewModel, dialog, _) = Create(env);
        await viewModel.OnNavigatedToAsync();
        viewModel.EditNextYearCommand.Execute(null);

        await viewModel.ContinueToClassesCommand.ExecuteAsync(null);

        Assert.Equal(0, dialog.Shown);
        Assert.Equal(EndYearStep.Classes, viewModel.CurrentStep);
    });

    [Fact]
    public Task NextYearValidationMessage_AsksForALabel_WhenTheLabelIsEmpty() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var viewModel = Create(env).ViewModel;
        await Task.CompletedTask;

        viewModel.NextYearLabel = "  ";
        viewModel.NextYearStart = NextStart;
        viewModel.NextYearEnd = NextEnd;

        Assert.Equal(TextResources.Text("SchoolYears_NextYear_Validation_LabelRequired"), viewModel.NextYearValidationMessage);
        Assert.True(viewModel.HasNextYearValidationMessage);
    });

    [Fact]
    public Task NextYearValidationMessage_AsksForDates_WhenADateIsMissing() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var viewModel = Create(env).ViewModel;
        await Task.CompletedTask;

        viewModel.NextYearLabel = "2026/27";
        viewModel.NextYearStart = NextStart;
        viewModel.NextYearEnd = null;

        Assert.Equal(TextResources.Text("SchoolYears_NextYear_Validation_DatesRequired"), viewModel.NextYearValidationMessage);
        Assert.True(viewModel.HasNextYearValidationMessage);
    });

    [Fact]
    public Task NextYearValidationMessage_ExplainsTheOrder_WhenStartIsNotBeforeEnd() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var viewModel = Create(env).ViewModel;
        await Task.CompletedTask;

        viewModel.NextYearLabel = "2026/27";
        viewModel.NextYearStart = NextEnd;
        viewModel.NextYearEnd = NextEnd;

        Assert.Equal(TextResources.Text("SchoolYears_NextYear_Validation_DateOrder"), viewModel.NextYearValidationMessage);
        Assert.True(viewModel.HasNextYearValidationMessage);
    });

    [Fact]
    public Task NextYearValidationMessage_IsNull_ForAValidLabelAndRange() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var viewModel = Create(env).ViewModel;
        await Task.CompletedTask;

        viewModel.NextYearLabel = "2026/27";
        viewModel.NextYearStart = NextStart;
        viewModel.NextYearEnd = NextEnd;

        Assert.Null(viewModel.NextYearValidationMessage);
        Assert.False(viewModel.HasNextYearValidationMessage);
    });

    [Fact]
    public Task OnNavigatedToAsync_StartsTheFlowAtTheNextYearStep_ForTheStartRequestWithoutAPlannedYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var viewModel = Create(env).ViewModel;
        NavigationParameters.Set(typeof(SchoolYearViewModel), SchoolYearPageRequest.StartEndOfYearFlow);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(EndYearStep.NextYear, viewModel.CurrentStep);
    });

    [Fact]
    public Task OnNavigatedToAsync_StaysOnTheOverview_WithoutAParameter() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var viewModel = Create(env).ViewModel;
        NavigationParameters.Discard(typeof(SchoolYearViewModel));

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(EndYearStep.Overview, viewModel.CurrentStep);
    });

    [Fact]
    public Task OnNavigatedToAsync_StaysOnTheOverview_ForTheStartRequestWithoutAnActiveYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var viewModel = Create(env).ViewModel;
        NavigationParameters.Set(typeof(SchoolYearViewModel), SchoolYearPageRequest.StartEndOfYearFlow);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(EndYearStep.Overview, viewModel.CurrentStep);
    });

    [Fact]
    public Task OnNavigatedToAsync_DoesNotMoveTheFlow_ForTheStartRequestWhenAlreadyMidFlow() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var viewModel = Create(env).ViewModel;
        await viewModel.OnNavigatedToAsync();
        viewModel.EditNextYearCommand.Execute(null);
        Assert.Equal(EndYearStep.NextYear, viewModel.CurrentStep);
        NavigationParameters.Set(typeof(SchoolYearViewModel), SchoolYearPageRequest.StartEndOfYearFlow);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(EndYearStep.NextYear, viewModel.CurrentStep);
    });

    private static async Task AddClassAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        var activeId = await context.SchoolYears.Where(sy => sy.Status == SchoolYearStatus.Active).Select(sy => sy.Id).SingleAsync();
        context.ClassInstances.Add(new ClassInstance
        {
            Name = "Test 5A",
            SchoolYearId = activeId,
            ClassGroup = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYearId = activeId },
            Status = ClassInstanceStatus.Active,
        });
        await context.SaveChangesAsync();
    }

    private static void AssertLogged(
        CapturingLogger<SchoolYearViewModel> logger, LogLevel level, string outcome, string action)
    {
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(level, entry.Level);
        Assert.Equal($"A school year action {outcome}: {action}.", entry.Message);
        Assert.NotNull(entry.Exception);
    }

    [Fact]
    public Task StartCommand_SaysSoAndLeavesTheFieldsEmpty_WhenTheProposalFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var database = new FlakyContextFactory(env.Factory, int.MaxValue);
        var logger = new CapturingLogger<SchoolYearViewModel>();
        var viewModel = Create(env, database: database, logger: logger).ViewModel;
        await viewModel.OnNavigatedToAsync();

        // The active year, its successor and the class states are read first; proposing the next year then fails.
        database.Allow(3);
        await viewModel.StartCommand.ExecuteAsync(null);

        AssertLogged(logger, LogLevel.Warning, "failed", "ProposeNextYear");
        Assert.Equal([TextResources.Text("SchoolYears_NextYear_ProposeFailed")], env.FakeSnackbar.Messages);
        Assert.Equal(EndYearStep.NextYear, viewModel.CurrentStep);
        Assert.Equal(string.Empty, viewModel.NextYearLabel);
        Assert.False(viewModel.IsBusy);
    });

    [Fact]
    public Task StartCommand_DoesNotReportAllClear_WhenTheReadinessReadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var database = new FlakyContextFactory(env.Factory, int.MaxValue);
        var logger = new CapturingLogger<SchoolYearViewModel>();
        var viewModel = Create(env, database: database, logger: logger).ViewModel;
        await viewModel.OnNavigatedToAsync();

        // The active year, its successor and the class states are read first; the readiness check then fails.
        database.Allow(3);
        await viewModel.StartCommand.ExecuteAsync(null);

        AssertLogged(logger, LogLevel.Warning, "failed", "ReadCloseReadiness");
        Assert.Equal([TextResources.Text("SchoolYears_Readiness_LoadFailed")], env.FakeSnackbar.Messages);
        Assert.Equal(EndYearStep.Readiness, viewModel.CurrentStep);
        Assert.True(viewModel.ReadinessLoadFailed);
        Assert.False(viewModel.ContinueToConfirmCommand.CanExecute(null));

        database.Allow(int.MaxValue);
        await viewModel.BackCommand.ExecuteAsync(null);
        await viewModel.ContinueToReadinessCommand.ExecuteAsync(null);

        Assert.False(viewModel.ReadinessLoadFailed);
        Assert.True(viewModel.ContinueToConfirmCommand.CanExecute(null));
    });

    [Theory]
    [InlineData(true, "failed")]
    [InlineData(false, "was rejected")]
    public Task CreateNextYearCommand_LogsTheOutcome_WhenNothingIsCreated(bool databaseFails, string outcome) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAsync(env);
        var database = new FlakyContextFactory(env.Factory, int.MaxValue);
        var logger = new CapturingLogger<SchoolYearViewModel>();
        var viewModel = Create(env, database: database, logger: logger).ViewModel;
        await viewModel.OnNavigatedToAsync();
        await viewModel.StartCommand.ExecuteAsync(null);

        if (databaseFails)
        {
            database.Allow(0);
        }
        else
        {
            // The label of the active year is already in use.
            viewModel.NextYearLabel = "2025/26";
        }

        await viewModel.CreateNextYearCommand.ExecuteAsync(null);

        AssertLogged(logger, databaseFails ? LogLevel.Warning : LogLevel.Information, outcome, "CreateNextYear");
        Assert.Equal([TextResources.Text("SchoolYears_NextYear_CreateFailed")], env.FakeSnackbar.Messages);
    });

    [Fact]
    public Task SaveNextYearCommand_LogsOnlyInformation_WhenTheSaveIsRejected() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var logger = new CapturingLogger<SchoolYearViewModel>();
        var viewModel = Create(env, logger: logger).ViewModel;
        await viewModel.OnNavigatedToAsync();
        viewModel.NextYearLabel = "2025/26";

        await viewModel.SaveNextYearCommand.ExecuteAsync(null);

        AssertLogged(logger, LogLevel.Information, "was rejected", "SaveNextYear");
        Assert.Equal([TextResources.Text("SchoolYears_NextYear_SaveFailed")], env.FakeSnackbar.Messages);
    });

    [Theory]
    [InlineData(ClassYearEndChoice.Archive, "ArchiveClass")]
    [InlineData(ClassYearEndChoice.RollForward, "RollForwardClass")]
    public Task ApplyClassChoicesCommand_LogsOnlyInformation_WhenAClassIsRejected(ClassYearEndChoice choice, string action) =>
        StaTestRunner.RunAsync(async () =>
        {
            using var env = new LockTestEnvironment(Now);
            await SeedActiveAndPlannedAsync(env);
            await AddClassAsync(env);
            var logger = new CapturingLogger<SchoolYearViewModel>();
            var viewModel = Create(env, ContentDialogResult.Primary, logger: logger).ViewModel;
            await viewModel.OnNavigatedToAsync();
            Assert.Single(viewModel.Classes).Choice = choice;

            // Somebody else archived the class meanwhile, so the Domain rejects the choice.
            await using (var context = new AppDbContext(env.Options))
            {
                var instance = await context.ClassInstances.SingleAsync();
                instance.Status = ClassInstanceStatus.Archived;
                await context.SaveChangesAsync();
            }

            await viewModel.ApplyClassChoicesCommand.ExecuteAsync(null);

            AssertLogged(logger, LogLevel.Information, "was rejected", action);
            Assert.Equal(TextResources.Text("SchoolYears_Classes_SomeFailed"), env.FakeSnackbar.Messages[0]);
        });

    [Fact]
    public Task RunCloseCommand_LogsOnlyInformation_WhenTheCloseIsRejected() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var logger = new CapturingLogger<SchoolYearViewModel>();
        var viewModel = Create(env, ContentDialogResult.Primary, logger: logger).ViewModel;
        await viewModel.OnNavigatedToAsync();
        await viewModel.StartCommand.ExecuteAsync(null);
        viewModel.ContinueToConfirmCommand.Execute(null);

        // A class that appeared after the check blocks the close.
        await AddClassAsync(env);
        await viewModel.RunCloseCommand.ExecuteAsync(null);

        AssertLogged(logger, LogLevel.Information, "was rejected", "CloseYear");
        Assert.Equal([TextResources.Text("SchoolYears_Close_Failed")], env.FakeSnackbar.Messages);
    });

    [Fact]
    public Task OnNavigatedToAsync_DoesNotSayThereIsNoActiveYear_WhenTheLoadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var database = new FlakyContextFactory(env.Factory, 0);
        var viewModel = Create(env, database: database).ViewModel;

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.LoadFailed);
        Assert.False(viewModel.ShowNoActiveYear);

        database.Allow(int.MaxValue);
        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.LoadFailed);
        Assert.True(viewModel.ShowNoActiveYear);
    });

    [Fact]
    public Task OnNavigatedToAsync_DropsTheAllClear_WhenARevisitAtReadinessFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var database = new FlakyContextFactory(env.Factory, int.MaxValue);
        var viewModel = Create(env, database: database).ViewModel;
        await viewModel.OnNavigatedToAsync();
        await viewModel.StartCommand.ExecuteAsync(null);
        Assert.True(viewModel.ContinueToConfirmCommand.CanExecute(null));

        // The first read of the revisit fails, before the readiness check is reached.
        database.Allow(0);
        await viewModel.OnNavigatedToAsync();

        Assert.Equal(EndYearStep.Readiness, viewModel.CurrentStep);
        Assert.True(viewModel.ReadinessLoadFailed);
        Assert.False(viewModel.ContinueToConfirmCommand.CanExecute(null));
    });

    [Fact]
    public Task StartCommand_StaysOnTheOverview_WhenTheLoadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedActiveAndPlannedAsync(env);
        var database = new FlakyContextFactory(env.Factory, int.MaxValue);
        var viewModel = Create(env, database: database).ViewModel;
        await viewModel.OnNavigatedToAsync();

        database.Allow(0);
        await viewModel.StartCommand.ExecuteAsync(null);

        Assert.Equal(EndYearStep.Overview, viewModel.CurrentStep);
        Assert.True(viewModel.LoadFailed);
    });
}
