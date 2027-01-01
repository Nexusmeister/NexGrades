using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Localization;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Classes;

[Collection(NavigationParametersState.Name)]
public class ClassViewModelLoadTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class OpenableClassViewModel(
        LockTestEnvironment env, IDbContextFactory<AppDbContext> factory, ILogger<ClassViewModel> logger)
        : ClassViewModel(
            FormLeaveGuardTests.CountingNavigation.Create(out _), env.Snackbar, factory, new ClassService(factory), null!, null!, null!,
            FakeContentDialogService.Create(ContentDialogResult.None).Service,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            new SubjectAssignmentService(factory, env.Clock), null!, new EnrollmentService(factory), logger)
    {
        public Task OpenAsync(int? classInstanceId) => OnNavigatedToAsync((object?)classInstanceId);
    }

    // The page reads with one context and the subjects with a second one; 1 lets the first succeed only.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public Task OnNavigatedToAsync_SaysSoAndAllowsNoSave_WhenTheLoadFails(int allowedContexts) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "Test 5A");
        var database = new FlakyContextFactory(env.Factory, allowedContexts);
        var logger = new CapturingLogger<ClassViewModel>();
        var viewModel = new OpenableClassViewModel(env, database, logger);

        await viewModel.OpenAsync(classIds[0]);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Loading the class page failed.", entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Equal([TextResources.Text("Classes_ClassPage_LoadFailed")], env.FakeSnackbar.Messages);
        Assert.True(viewModel.LoadFailed);
        Assert.False(viewModel.IsEditing);
        viewModel.Name = "Test 6A";
        Assert.False(viewModel.SaveClassCommand.CanExecute(null));

        database.Allow(int.MaxValue);
        await viewModel.OpenAsync(classIds[0]);

        Assert.False(viewModel.LoadFailed);
        Assert.True(viewModel.IsEditing);
        Assert.Equal("Test 5A", viewModel.Name);
    });

    [Fact]
    public Task OnNavigatedToAsync_SaysSo_WhenTheAddFormCannotBeLoaded() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var viewModel = new OpenableClassViewModel(env, new FlakyContextFactory(env.Factory, 0), NullLogger<ClassViewModel>.Instance);

        await viewModel.OpenAsync(null);

        Assert.True(viewModel.LoadFailed);
        Assert.Equal([TextResources.Text("Classes_ClassPage_LoadFailed")], env.FakeSnackbar.Messages);
    });
}
