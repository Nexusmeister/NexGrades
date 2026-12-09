using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Features.Settings;
using NexGrades.App.Localization;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Settings;

public sealed class DatabaseSettingsViewModelTests : IDisposable
{
    private readonly ResetTestEnvironment _environment = new();
    private readonly FakeUserSettingsStore _store = new();
    private readonly FakeAppRestarter _restarter = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly PageNavigator _navigator = new(FakeNavigationService.Create(), NullLogger<PageNavigator>.Instance, _ => { });

    public void Dispose() => _environment.Dispose();

    private (DatabaseSettingsViewModel ViewModel, FakeSnackbar Snackbar, FakeContentDialogService Done) Create(string? backupDirectory = null)
    {
        var coordinator = _environment.CreateCoordinator(_store, backupDirectory ?? _environment.BackupDirectory);
        var (snackbar, fakeSnackbar) = FakeSnackbar.Create();
        var (done, fakeDone) = FakeContentDialogService.Create(ContentDialogResult.None);
        return (new DatabaseSettingsViewModel(coordinator, _dialogs, done, snackbar, _navigator, _restarter), fakeSnackbar, fakeDone);
    }

    [Fact]
    public Task ResetDatabaseCommand_SchedulesAndRestartsNothing_WhenTheConfirmDialogIsCancelled() => StaTestRunner.RunAsync(async () =>
    {
        _dialogs.Confirmed = false;
        var (viewModel, snackbar, done) = Create();

        await viewModel.ResetDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(1, _dialogs.Calls);
        Assert.False(File.Exists(_environment.MarkerPath));
        Assert.False(Directory.Exists(_environment.BackupDirectory));
        Assert.Equal(0, done.Shown);
        Assert.Equal(0, _restarter.RestartRequests);
        Assert.Empty(snackbar.Titles);
        Assert.False(viewModel.IsResetting);
    });

    [Fact]
    public Task ResetDatabaseCommand_SchedulesAndRestartsNothing_WhenThePageRefusesToBeLeft() => StaTestRunner.RunAsync(async () =>
    {
        var page = new PageNavigatorGuardTests.GuardedViewModel();
        page.Gate.SetResult(false);
        _navigator.SetCurrent(page);
        var (viewModel, snackbar, done) = Create();

        await viewModel.ResetDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(1, page.CanLeaveCalls);
        Assert.False(File.Exists(_environment.MarkerPath));
        Assert.False(Directory.Exists(_environment.BackupDirectory));
        Assert.Equal(0, done.Shown);
        Assert.Equal(0, _restarter.RestartRequests);
        Assert.Empty(snackbar.Titles);
        Assert.False(viewModel.IsResetting);
    });

    [Fact]
    public Task ResetDatabaseCommand_ShowsErrorSnackbarAndDoesNotRestart_WhenSchedulingFails() => StaTestRunner.RunAsync(async () =>
    {
        var blocker = Path.Combine(_environment.Root, "blocked");
        await File.WriteAllTextAsync(blocker, "a file where the folder should be");
        var (viewModel, snackbar, done) = Create(blocker);

        await viewModel.ResetDatabaseCommand.ExecuteAsync(null);

        Assert.Equal([TextResources.Text("Common_Error")], snackbar.Titles);
        Assert.Equal([TextResources.Text("Settings_ResetDatabase_Failed")], snackbar.Messages);
        Assert.Equal(0, done.Shown);
        Assert.Equal(0, _restarter.RestartRequests);
        Assert.False(File.Exists(_environment.MarkerPath));
        Assert.False(viewModel.IsResetting);
        Assert.True(viewModel.ResetDatabaseCommand.CanExecute(null));
    });

    [Fact]
    public Task ResetDatabaseCommand_ShowsTheBackupPathAndRestartsOnce_WhenScheduled() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, snackbar, done) = Create();

        await viewModel.ResetDatabaseCommand.ExecuteAsync(null);

        var backupPath = (await File.ReadAllTextAsync(_environment.MarkerPath)).Trim();
        Assert.True(File.Exists(backupPath));
        var dialog = Assert.Single(done.Dialogs);
        Assert.Equal(TextResources.Text("Settings_ResetDatabase_Done_Title"), dialog.Title);
        Assert.Equal(TextResources.Format("Settings_ResetDatabase_Done_Message_Format", backupPath), dialog.Content);
        Assert.Contains(backupPath, (string)dialog.Content, StringComparison.Ordinal);
        Assert.Equal(1, _restarter.RestartRequests);
        Assert.Empty(snackbar.Titles);
        Assert.True(File.Exists(_environment.DatabasePath));
    });

    [Fact]
    public Task ResetDatabaseCommand_StillRestarts_WhenTheDoneDialogThrows() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, _, done) = Create();
        done.Failure = new InvalidOperationException("dialog host is gone");

        _ = await Record.ExceptionAsync(() => viewModel.ResetDatabaseCommand.ExecuteAsync(null));

        Assert.True(File.Exists(_environment.MarkerPath));
        Assert.Equal(1, _restarter.RestartRequests);
    });

    [Fact]
    public Task IsAvailable_IsFalseAndResetCannotRun_ForAnInMemoryDatabase() => StaTestRunner.RunAsync(() =>
    {
        var coordinator = _environment.CreateCoordinator(_store, _environment.BackupDirectory, "Data Source=:memory:");
        var (snackbar, _) = FakeSnackbar.Create();
        var (done, _) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = new DatabaseSettingsViewModel(coordinator, _dialogs, done, snackbar, _navigator, _restarter);

        Assert.False(viewModel.IsAvailable);
        Assert.False(viewModel.ResetDatabaseCommand.CanExecute(null));
        return Task.CompletedTask;
    });

    private sealed class FakeDialogs : IResetDatabaseDialogService
    {
        public bool Confirmed { get; set; } = true;

        public int Calls { get; private set; }

        public Task<bool> ConfirmAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Confirmed);
        }
    }
}
