using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Export;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Export;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Classes;

public class ClassViewModelExportTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 12, 0, 0);

    private sealed class FixedSaveDialog(string? path) : IFileSaveDialogService
    {
        public string? SelectSaveFile(string suggestedFileName) => path;
    }

    private static ClassViewModel Create(
        LockTestEnvironment env, IDbContextFactory<AppDbContext> factory, string? path, ILogger<ClassViewModel> logger) => new(
        FormLeaveGuardTests.CountingNavigation.Create(out _),
        env.Snackbar,
        factory,
        new ClassService(factory),
        new SubjectOverviewExporter(new SubjectOverviewExportService(factory), new SubjectOverviewExcelWriter()),
        new FixedSaveDialog(path),
        null!,
        FakeContentDialogService.Create(ContentDialogResult.None).Service,
        new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
        new SubjectAssignmentService(factory, env.Clock),
        null!,
        new EnrollmentService(factory),
        logger);

    private static async Task<int> SeedSubjectInstanceAsync(LockTestEnvironment env)
    {
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "Test 5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        await SubjectClassSeed.AddInstanceAsync(env, classIds[0], subjectId);
        await using var context = new AppDbContext(env.Options);
        return await context.SubjectInstances.Select(si => si.Id).SingleAsync();
    }

    [Fact]
    public Task ExportSubjectOverviewCommand_LogsAnErrorAndSaysSo_WhenTheReadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var logger = new CapturingLogger<ClassViewModel>();
        var viewModel = Create(env, new FlakyContextFactory(env.Factory, 0), null, logger);

        await viewModel.ExportSubjectOverviewCommand.ExecuteAsync(new SubjectInstanceRow(1, "Maths", false));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("Exporting the class overview of a subject failed.", entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Equal([TextResources.Text("Classes_ClassPage_Export_CreateFailed")], env.FakeSnackbar.Messages);
        Assert.False(viewModel.IsExporting);
    });

    [Fact]
    public Task ExportSubjectOverviewCommand_LogsOnlyInformation_WhenTheExportIsRejected() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var logger = new CapturingLogger<ClassViewModel>();
        var viewModel = Create(env, env.Factory, null, logger);

        // A subject that does not exist is rejected by the Domain.
        await viewModel.ExportSubjectOverviewCommand.ExecuteAsync(new SubjectInstanceRow(999, "Maths", false));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("The export of a class overview was rejected.", entry.Message);
        Assert.IsType<InvariantViolationException>(entry.Exception);
        Assert.Equal([TextResources.Text("Classes_ClassPage_Export_CreateFailed")], env.FakeSnackbar.Messages);
    });

    [Fact]
    public Task ExportSubjectOverviewCommand_LogsNoPath_WhenTheFileCannotBeSaved() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var subjectInstanceId = await SeedSubjectInstanceAsync(env);
        var logger = new CapturingLogger<ClassViewModel>();

        // A folder cannot be written as a file.
        var viewModel = Create(env, env.Factory, Path.GetTempPath(), logger);

        await viewModel.ExportSubjectOverviewCommand.ExecuteAsync(new SubjectInstanceRow(subjectInstanceId, "Maths", false));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.StartsWith("Saving the class overview export failed with ", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
        Assert.Equal([TextResources.Text("Classes_ClassPage_Export_SaveFailed")], env.FakeSnackbar.Messages);
    });
}
