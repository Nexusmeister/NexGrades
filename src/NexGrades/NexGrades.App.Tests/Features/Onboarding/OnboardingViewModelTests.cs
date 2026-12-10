using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Grades;
using NexGrades.App.Features.Onboarding;
using NexGrades.App.Localization;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Onboarding;
using NexGrades.Domain.SchoolYears;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Onboarding;

[Collection(NavigationParametersState.Name)]
public sealed class OnboardingViewModelTests
{
    /// <summary>Fails with a type the view model does not list as an expected failure.</summary>
    private sealed class ThrowingContextFactory : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => throw new NotSupportedException();

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Harness : IDisposable
    {
        private readonly FlakyContextFactory _assignFactory;

        public Harness(ContentDialogResult dialogAnswer = ContentDialogResult.None, IDbContextFactory<AppDbContext>? yearReadFactory = null)
        {
            Env = new LockTestEnvironment(new DateTime(2025, 10, 1));
            Store = new FakeUserSettingsStore();
            (var recording, Recording) = RecordingNavigationService.Create();
            Navigator = new PageNavigator(recording, NullLogger<PageNavigator>.Instance, _ => { });
            Navigation = FormLeaveGuardTests.CountingNavigation.Create(out var counter);
            Counter = counter;
            (var dialogs, Dialogs) = FakeContentDialogService.Create(dialogAnswer);
            _assignFactory = new FlakyContextFactory(Env.Factory, int.MaxValue);
            var coordinator = new OnboardingCoordinator(
                Store, new OnboardingService(Env.Factory), Navigator, NullLogger<OnboardingCoordinator>.Instance);
            ViewModel = new OnboardingViewModel(
                new SchoolYearService(yearReadFactory ?? Env.Factory, Env.Clock, NullLogger<SchoolYearService>.Instance),
                new ClassService(Env.Factory),
                new SubjectService(Env.Factory, Env.Clock),
                new SubjectAssignmentService(_assignFactory, Env.Clock),
                new StudentService(Env.Factory, Env.Clock),
                coordinator,
                Navigator,
                Navigation,
                dialogs,
                Env.Snackbar,
                NullLogger<OnboardingViewModel>.Instance);
        }

        public LockTestEnvironment Env { get; }

        public FakeUserSettingsStore Store { get; }

        public RecordingNavigationService Recording { get; }

        public PageNavigator Navigator { get; }

        public Wpf.Ui.INavigationService Navigation { get; }

        public FormLeaveGuardTests.CountingNavigation Counter { get; }

        public FakeContentDialogService Dialogs { get; }

        public OnboardingViewModel ViewModel { get; }

        /// <summary>Makes the next assignment fail, as a database error would.</summary>
        public void BreakAssignment() => _assignFactory.Allow(0);

        public void FixAssignment() => _assignFactory.Allow(int.MaxValue);

        public async Task OpenAtClassStepAsync()
        {
            await using (var context = new AppDbContext(Env.Options))
            {
                if (!await context.SchoolYears.AnyAsync())
                {
                    await new SchoolYearService(Env.Factory, Env.Clock, NullLogger<SchoolYearService>.Instance).EnsureActiveYearAsync();
                }
            }

            await ViewModel.OnNavigatedToAsync();
            ViewModel.StartCommand.Execute(null);
            ViewModel.ContinueCommand.Execute(null);
        }

        public async Task OpenAtSubjectStepAsync()
        {
            await OpenAtClassStepAsync();
            ViewModel.ClassName = "Class A";
            await ViewModel.CreateClassCommand.ExecuteAsync(null);
        }

        public async Task OpenAtStudentStepAsync()
        {
            await OpenAtSubjectStepAsync();
            ViewModel.SubjectName = "Subject A";
            ViewModel.SubjectShortCode = "SA";
            await ViewModel.CreateSubjectCommand.ExecuteAsync(null);
        }

        public void Dispose() => Env.Dispose();
    }

    [Fact]
    public Task CreateClassCommand_CreatesTheClassAndAdvancesToTheSubjectStepAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();
        h.ViewModel.ClassName = " Class A ";

        await h.ViewModel.CreateClassCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Subject, h.ViewModel.CurrentStep);
        Assert.Equal("Class A", h.ViewModel.CreatedClassName);
        Assert.True(h.ViewModel.HasClass);
        Assert.Equal(string.Empty, h.ViewModel.ClassName);
        await using var context = new AppDbContext(h.Env.Options);
        Assert.Equal("Class A", (await context.ClassInstances.SingleAsync()).Name);
    });

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("123456789012345678901")]
    public Task CreateClassCommand_CannotExecute_ForBlankOrTooLongNameAsync(string name) => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();

        h.ViewModel.ClassName = name;

        Assert.False(h.ViewModel.CreateClassCommand.CanExecute(null));
    });

    [Fact]
    public Task CreateClassCommand_CanExecute_ForANameOfExactlyTheMaximumLengthAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();

        h.ViewModel.ClassName = new string('x', ClassService.MaxNameLength);

        Assert.True(h.ViewModel.CreateClassCommand.CanExecute(null));
    });

    [Fact]
    public Task CreateClassCommand_StaysOnTheStepWithItsInput_WhenTheServiceRefusesAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();
        await using (var context = new AppDbContext(h.Env.Options))
        {
            _ = await context.SchoolYears.ExecuteUpdateAsync(s => s.SetProperty(y => y.Status, SchoolYearStatus.Planned));
        }

        h.ViewModel.ClassName = "Class A";
        await h.ViewModel.CreateClassCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Class, h.ViewModel.CurrentStep);
        Assert.Equal("Class A", h.ViewModel.ClassName);
        Assert.False(h.ViewModel.HasClass);
        Assert.Single(h.Env.FakeSnackbar.Titles);
        Assert.False(h.ViewModel.IsBusy);
        await using var verify = new AppDbContext(h.Env.Options);
        Assert.Empty(await verify.ClassInstances.ToListAsync());
    });

    [Fact]
    public Task SkipStepCommand_AdvancesWithoutWriting_FromTheClassStepAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();
        h.ViewModel.ClassName = "Class A";

        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Subject, h.ViewModel.CurrentStep);
        Assert.False(h.ViewModel.HasClass);
        await using var context = new AppDbContext(h.Env.Options);
        Assert.Empty(await context.ClassInstances.ToListAsync());
        Assert.Equal(0, h.Store.UpdateCalls);
    });

    [Fact]
    public Task CreateSubjectCommand_CreatesTheSubjectWithTheDefaultTemplateAndAssignsItToTheClassAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtSubjectStepAsync();
        h.ViewModel.SubjectName = "Subject A";
        h.ViewModel.SubjectShortCode = "SA";

        await h.ViewModel.CreateSubjectCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Student, h.ViewModel.CurrentStep);
        Assert.True(h.ViewModel.CanOpenGradeSheet);
        Assert.Equal("Subject A", h.ViewModel.CreatedSubjectName);
        await using var context = new AppDbContext(h.Env.Options);
        var template = await context.BucketTemplates.SingleAsync();
        Assert.Equal(100m, template.Weight);
        var bucket = await context.GradeBuckets.SingleAsync();
        Assert.Equal(100m, bucket.Weight);
        Assert.Single(await context.SubjectInstances.ToListAsync());
    });

    [Fact]
    public Task OpenGradeSheetCommand_NavigatesToTheGradeSheet_AfterTheSubjectWasAssignedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtStudentStepAsync();

        Assert.True(h.ViewModel.OpenGradeSheetCommand.CanExecute(null));
        h.ViewModel.OpenGradeSheetCommand.Execute(null);

        Assert.Equal([typeof(GradeSheetPage)], h.Recording.Navigated);
    });

    [Fact]
    public Task OpenClassCommand_NavigatesToTheClassPage_AfterTheClassWasCreatedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtSubjectStepAsync();

        h.ViewModel.OpenClassCommand.Execute(null);

        Assert.Equal([typeof(ClassPage)], h.Recording.Navigated);
    });

    [Fact]
    public Task CreateSubjectCommand_DoesNotAssign_WhenTheClassStepWasSkippedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();
        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);
        h.ViewModel.SubjectName = "Subject A";
        h.ViewModel.SubjectShortCode = "SA";

        await h.ViewModel.CreateSubjectCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Student, h.ViewModel.CurrentStep);
        Assert.False(h.ViewModel.CanOpenGradeSheet);
        await using var context = new AppDbContext(h.Env.Options);
        Assert.Single(await context.Subjects.ToListAsync());
        Assert.Empty(await context.SubjectInstances.ToListAsync());
    });

    [Fact]
    public Task CreateSubjectCommand_OnlyRetriesTheAssignment_AfterTheAssignmentFailedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtSubjectStepAsync();
        h.ViewModel.SubjectName = "Subject A";
        h.ViewModel.SubjectShortCode = "SA";
        h.BreakAssignment();

        await h.ViewModel.CreateSubjectCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Subject, h.ViewModel.CurrentStep);
        Assert.True(h.ViewModel.IsSubjectCreated);
        Assert.False(h.ViewModel.CanEditSubject);
        Assert.True(h.ViewModel.CreateSubjectCommand.CanExecute(null));
        Assert.Single(h.Env.FakeSnackbar.Titles);

        h.FixAssignment();
        await h.ViewModel.CreateSubjectCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Student, h.ViewModel.CurrentStep);
        Assert.True(h.ViewModel.CanOpenGradeSheet);
        Assert.False(h.ViewModel.IsSubjectCreated);
        await using var context = new AppDbContext(h.Env.Options);
        Assert.Single(await context.Subjects.ToListAsync());
        Assert.Single(await context.SubjectInstances.ToListAsync());
    });

    [Fact]
    public Task CreateStudentCommand_CreatesTheStudentEnrolledInTheClassAndAdvancesToDoneAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtStudentStepAsync();
        h.ViewModel.StudentFirstName = "First";
        h.ViewModel.StudentLastName = "Last";

        await h.ViewModel.CreateStudentCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Done, h.ViewModel.CurrentStep);
        Assert.Equal("First Last", h.ViewModel.CreatedStudentName);
        await using var context = new AppDbContext(h.Env.Options);
        var enrollment = await context.Enrollments.Include(e => e.Student).SingleAsync();
        Assert.Equal("First", enrollment.Student.FirstName);
        Assert.Equal((await context.ClassInstances.SingleAsync()).Id, enrollment.ClassInstanceId);
    });

    [Fact]
    public Task CreateStudentCommand_CannotExecute_WhenTheClassStepWasSkippedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();
        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);
        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);

        h.ViewModel.StudentFirstName = "First";
        h.ViewModel.StudentLastName = "Last";

        Assert.Equal(OnboardingStep.Student, h.ViewModel.CurrentStep);
        Assert.False(h.ViewModel.CreateStudentCommand.CanExecute(null));
    });

    [Fact]
    public Task EnteringTheDoneStep_MarksTheOnboardingCompletedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtStudentStepAsync();

        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Done, h.ViewModel.CurrentStep);
        Assert.Equal(OnboardingState.Completed, h.Store.Current.OnboardingState);
    });

    [Fact]
    public Task EnteringTheDoneStep_ShowsAnErrorButStaysDone_WhenTheStateCannotBeSavedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtStudentStepAsync();
        h.Store.UpdateFailure = new IOException("disk full");

        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);

        Assert.Equal(OnboardingStep.Done, h.ViewModel.CurrentStep);
        Assert.Single(h.Env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task OnNavigatedFromAsync_MarksDismissed_BeforeTheDoneStepAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();

        await h.ViewModel.OnNavigatedFromAsync();

        Assert.Equal(OnboardingState.Dismissed, h.Store.Current.OnboardingState);
    });

    [Fact]
    public Task OnNavigatedFromAsync_KeepsCompleted_AfterTheDoneStepAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtStudentStepAsync();
        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);
        var writes = h.Store.UpdateCalls;

        await h.ViewModel.OnNavigatedFromAsync();

        Assert.Equal(OnboardingState.Completed, h.Store.Current.OnboardingState);
        Assert.Equal(writes, h.Store.UpdateCalls);
    });

    [Fact]
    public Task CloseCommand_AsksFirstAndStays_WhenInputWasTypedAndTheUserKeepsEditingAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness(ContentDialogResult.None);
        await h.OpenAtClassStepAsync();
        h.ViewModel.ClassName = "Class A";

        await h.ViewModel.CloseCommand.ExecuteAsync(null);

        Assert.Equal(1, h.Dialogs.Shown);
        Assert.Equal(0, h.Counter.BackCalls);
    });

    [Fact]
    public Task CloseCommand_GoesBack_WhenInputWasTypedAndTheUserDiscardsAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness(ContentDialogResult.Primary);
        await h.OpenAtClassStepAsync();
        h.ViewModel.ClassName = "Class A";

        await h.ViewModel.CloseCommand.ExecuteAsync(null);

        Assert.Equal(1, h.Dialogs.Shown);
        Assert.Equal(1, h.Counter.BackCalls);
    });

    [Fact]
    public Task CloseCommand_GoesBackWithoutAsking_WhenNothingWasTypedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();

        await h.ViewModel.CloseCommand.ExecuteAsync(null);

        Assert.Equal(0, h.Dialogs.Shown);
        Assert.Equal(1, h.Counter.BackCalls);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutAsking_WhenNoInputWasTypedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtClassStepAsync();

        Assert.True(await h.ViewModel.CanLeaveAsync());
        Assert.Equal(0, h.Dialogs.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_Asks_WhenInputWasTypedAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness(ContentDialogResult.None);
        await h.OpenAtClassStepAsync();
        h.ViewModel.ClassName = "Class A";

        Assert.False(await h.ViewModel.CanLeaveAsync());
        Assert.Equal(1, h.Dialogs.Shown);
    });

    [Fact]
    public Task OnNavigatedToAsync_ResetsToWelcomeAndForgetsEarlierResultsAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtStudentStepAsync();

        await h.ViewModel.OnNavigatedToAsync();

        Assert.Equal(OnboardingStep.Welcome, h.ViewModel.CurrentStep);
        Assert.False(h.ViewModel.HasClass);
        Assert.False(h.ViewModel.CanOpenGradeSheet);
        Assert.Equal(string.Empty, h.ViewModel.CreatedClassName);
        Assert.Equal(string.Empty, h.ViewModel.CreatedSubjectName);
        Assert.True(h.ViewModel.HasActiveYear);
    });

    [Fact]
    public Task OnNavigatedToAsync_SetsNoActiveYear_WhenThereIsNoneAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();

        await h.ViewModel.OnNavigatedToAsync();

        Assert.False(h.ViewModel.HasActiveYear);
        Assert.False(h.ViewModel.ContinueCommand.CanExecute(null));
        Assert.False(h.ViewModel.IsBusy);
    });

    [Fact]
    public Task OnNavigatedToAsync_ShowsNoActiveYear_WhenTheReadFailsUnexpectedlyAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness(yearReadFactory: new ThrowingContextFactory());

        await h.ViewModel.OnNavigatedToAsync();

        Assert.False(h.ViewModel.HasActiveYear);
        Assert.Equal(TextResources.Text("Onboarding_SchoolYear_Missing"), h.ViewModel.ActiveYearText);
        Assert.False(h.ViewModel.IsBusy);
    });

    [Theory]
    [InlineData("First", "")]
    [InlineData("", "Last")]
    public Task CanLeaveAsync_Asks_WhenOnlyOneStudentNameWasTypedAsync(string firstName, string lastName) => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness(ContentDialogResult.None);
        await h.OpenAtStudentStepAsync();
        h.ViewModel.StudentFirstName = firstName;
        h.ViewModel.StudentLastName = lastName;

        Assert.False(await h.ViewModel.CanLeaveAsync());
        Assert.Equal(1, h.Dialogs.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutAsking_OnTheWelcomeStepAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.ViewModel.OnNavigatedToAsync();

        Assert.True(await h.ViewModel.CanLeaveAsync());
        Assert.Equal(0, h.Dialogs.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutAsking_OnTheDoneStepAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var h = new Harness();
        await h.OpenAtStudentStepAsync();
        await h.ViewModel.SkipStepCommand.ExecuteAsync(null);

        Assert.True(await h.ViewModel.CanLeaveAsync());
        Assert.Equal(0, h.Dialogs.Shown);
    });
}
