using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Export;
using NexGrades.App.Features.Students;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Export;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Notes;

namespace NexGrades.App.Tests.Features.Students;

[Collection(NavigationParametersState.Name)]
public class StudentViewModelNotesExportTests
{
    private static readonly DateTime Now = new(2025, 10, 1, 10, 0, 0);

    private sealed class FixedExportDialog : IExportNotesDialogService
    {
        public Task<ExportNotesRequest?> AskAsync(DateOnly defaultFrom, DateOnly defaultTo, CancellationToken cancellationToken = default) =>
            Task.FromResult<ExportNotesRequest?>(new ExportNotesRequest(defaultFrom, defaultTo, IncludeArchived: false));
    }

    private sealed class FixedSaveDialog(string path) : IFileSaveDialogService
    {
        public string? SelectSaveFile(string suggestedFileName) => path;
    }

    private static async Task<int> SeedStudentWithNoteAsync(LockTestEnvironment env)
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
        var note = new Note { Student = student, SchoolYear = year, ClassInstance = classInstance, Text = "Test note", CreatedOn = Now };
        context.AddRange(year, group, classInstance, student, enrollment, note);
        await context.SaveChangesAsync();
        return student.Id;
    }

    [Fact]
    public Task ExportNotesCommand_LogsNoPath_WhenTheFileCannotBeSaved() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var studentId = await SeedStudentWithNoteAsync(env);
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
            new NoteService(env.Factory, env.Clock),
            null!,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            grades,
            new NoteExporter(new NoteExportService(env.Factory, env.Clock), new NoteExcelWriter()),
            new FixedExportDialog(),

            // A folder cannot be written as a file.
            new FixedSaveDialog(Path.GetTempPath()),
            logger);
        NavigationParameters.Set(typeof(StudentViewModel), studentId);
        await viewModel.OnNavigatedToAsync();

        await viewModel.ExportNotesCommand.ExecuteAsync(null);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.StartsWith("Saving the notes export failed with ", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
        Assert.Equal([TextResources.Text("Students_StudentPage_Export_SaveFailed")], env.FakeSnackbar.Messages);
    });
}
