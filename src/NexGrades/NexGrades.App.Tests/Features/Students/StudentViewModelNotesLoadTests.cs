using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Students;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Notes;

namespace NexGrades.App.Tests.Features.Students;

[Collection(NavigationParametersState.Name)]
public class StudentViewModelNotesLoadTests
{
    private static readonly DateTime Now = new(2025, 10, 1, 10, 0, 0);

    private static async Task<int> SeedStudentAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var student = new Student { FirstName = "Test", LastName = "Alpha" };
        var enrollment = new Enrollment { Student = student, ClassInstance = classInstance, JoinedOn = year.StartDate };
        context.AddRange(year, group, classInstance, student, enrollment);
        await context.SaveChangesAsync();
        return student.Id;
    }

    [Fact]
    public Task ShowArchivedNotes_LogsAWarningAndShowsAnError_WhenTheNotesLoadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var studentId = await SeedStudentAsync(env);
        var database = new FlakyContextFactory(env.Factory, int.MaxValue);
        var logger = new CapturingLogger<StudentViewModel>();
        var grades = new StudentGradesViewModel(
            env.Snackbar,
            new GradeSheetService(env.Factory, env.Clock),
            new GradeService(env.Factory, env.Clock),
            env.Clock,
            NullLogger<StudentGradesViewModel>.Instance);
        var viewModel = new StudentViewModel(
            FakeNavigationService.Create(),
            env.Snackbar,
            env.Factory,
            null!,
            new NoteService(database, env.Clock),
            null!,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            grades,
            null!,
            null!,
            null!,
            logger);
        NavigationParameters.Set(typeof(StudentViewModel), studentId);
        await viewModel.OnNavigatedToAsync();
        Assert.Empty(logger.Entries);

        // The toggle reloads without being awaited; the failing factory completes the reload synchronously.
        database.Allow(0);
        viewModel.ShowArchivedNotes = true;

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Loading the notes of a student failed.", entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });
}
