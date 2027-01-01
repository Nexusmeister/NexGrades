using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Students;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Students;

public class StudentsOverviewViewModelTests
{
    private static StudentsOverviewViewModel Create(
        LockTestEnvironment env, IDbContextFactory<AppDbContext>? factory = null, ILogger<StudentsOverviewViewModel>? logger = null)
    {
        var navigator = new PageNavigator(FakeNavigationService.Create(), NullLogger<PageNavigator>.Instance, _ => { });
        var (dialogs, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        return new StudentsOverviewViewModel(
            navigator, factory ?? env.Factory, env.Snackbar, new ClassService(factory ?? env.Factory), dialogs,
            logger ?? NullLogger<StudentsOverviewViewModel>.Instance);
    }

    private static (StudentsOverviewViewModel Vm, RecordingNavigationService Navigation, FakeContentDialogService Dialogs) CreateForAdd(
        LockTestEnvironment env, ContentDialogResult answer, IDbContextFactory<AppDbContext>? factory = null)
    {
        var (navigationService, navigation) = RecordingNavigationService.Create();
        var navigator = new PageNavigator(navigationService, NullLogger<PageNavigator>.Instance, _ => { });
        var (dialogs, fakeDialogs) = FakeContentDialogService.Create(answer);
        var vm = new StudentsOverviewViewModel(
            navigator, factory ?? env.Factory, env.Snackbar, new ClassService(factory ?? env.Factory), dialogs, NullLogger<StudentsOverviewViewModel>.Instance);
        return (vm, navigation, fakeDialogs);
    }

    private static async Task SeedClassAsync(LockTestEnvironment env, SchoolYearStatus yearStatus, ClassInstanceStatus classStatus = ClassInstanceStatus.Active)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2026/27",
            StartDate = new DateTime(2026, 8, 1),
            EndDate = new DateTime(2027, 7, 31),
            Status = yearStatus,
            ClosedOn = yearStatus == SchoolYearStatus.Closed ? new DateTime(2027, 7, 31) : null,
        };
        var group = new ClassGroup { CohortLabel = "Cohort Test", FoundedInSchoolYear = year };
        context.AddRange(year, group, new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "Test 5A", Status = classStatus });
        await context.SaveChangesAsync();
    }

    [Fact]
    public void HasLoaded_IsFalse_BeforeAnyLoad()
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));

        var vm = Create(env);

        Assert.False(vm.HasLoaded);
    }

    [Fact]
    public Task HasLoaded_IsTrue_AfterLoadingNoStudents() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        var vm = Create(env);

        await vm.LoadStudentsCommand.ExecuteAsync(null);

        Assert.True(vm.HasLoaded);
        Assert.Empty(vm.Students);
    });

    [Fact]
    public Task HasLoaded_IsTrue_AfterLoadingStudents() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        await using (var context = new AppDbContext(env.Options))
        {
            context.Students.Add(new Student { FirstName = "Test", LastName = "Student" });
            await context.SaveChangesAsync();
        }

        var vm = Create(env);

        await vm.LoadStudentsCommand.ExecuteAsync(null);

        Assert.True(vm.HasLoaded);
        Assert.Single(vm.Students);
    });

    [Fact]
    public Task LoadStudentsCommand_LogsAWarningAndSaysSo_WhenTheLoadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 3, 1));
        var logger = new CapturingLogger<StudentsOverviewViewModel>();
        var database = new FlakyContextFactory(env.Factory, 0);
        var vm = Create(env, database, logger);

        await vm.LoadStudentsCommand.ExecuteAsync(null);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Loading the student list failed.", entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Equal([TextResources.Text("Students_Overview_LoadFailed")], env.FakeSnackbar.Messages);
        Assert.True(vm.LoadFailed);
        Assert.False(vm.HasLoaded);

        database.Allow(int.MaxValue);
        await vm.LoadStudentsCommand.ExecuteAsync(null);

        Assert.False(vm.LoadFailed);
        Assert.True(vm.HasLoaded);
    });

    [Fact]
    public Task AddStudent_NavigatesToStudentPage_AndShowsNoDialog_WhenActiveClassExists() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 9, 1));
        await SeedClassAsync(env, SchoolYearStatus.Active);
        var (vm, navigation, dialogs) = CreateForAdd(env, ContentDialogResult.Primary);

        await vm.AddStudentCommand.ExecuteAsync(null);

        Assert.Equal([typeof(StudentPage)], navigation.Navigated);
        Assert.Equal(0, dialogs.Shown);
    });

    [Fact]
    public Task AddStudent_ShowsDialogAndDoesNotNavigate_WhenNoClassExists() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 9, 1));
        var (vm, navigation, dialogs) = CreateForAdd(env, ContentDialogResult.None);

        await vm.AddStudentCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Shown);
        Assert.Empty(navigation.Navigated);
    });

    [Fact]
    public Task AddStudent_NavigatesToClassPage_WhenUserChoosesCreateClass() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 9, 1));
        var (vm, navigation, dialogs) = CreateForAdd(env, ContentDialogResult.Primary);

        await vm.AddStudentCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Shown);
        Assert.Equal([typeof(ClassPage)], navigation.Navigated);
    });

    [Fact]
    public Task AddStudent_DoesNothing_WhenUserCancelsDialog() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 9, 1));
        var (vm, navigation, dialogs) = CreateForAdd(env, ContentDialogResult.Secondary);

        await vm.AddStudentCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Shown);
        Assert.Empty(navigation.Navigated);
        Assert.Empty(env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task AddStudent_DoesNotCountPlannedYearClass() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 9, 1));
        await SeedClassAsync(env, SchoolYearStatus.Planned);
        var (vm, navigation, dialogs) = CreateForAdd(env, ContentDialogResult.None);

        await vm.AddStudentCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Shown);
        Assert.Empty(navigation.Navigated);
    });

    [Fact]
    public Task AddStudent_ShowsSnackbarAndDoesNotNavigate_WhenReadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2026, 9, 1));
        await SeedClassAsync(env, SchoolYearStatus.Active);
        var (vm, navigation, dialogs) = CreateForAdd(env, ContentDialogResult.Primary, new FlakyContextFactory(env.Factory, 0));

        await vm.AddStudentCommand.ExecuteAsync(null);

        Assert.Empty(navigation.Navigated);
        Assert.Equal(0, dialogs.Shown);
        Assert.Single(env.FakeSnackbar.Titles);
    });
}
