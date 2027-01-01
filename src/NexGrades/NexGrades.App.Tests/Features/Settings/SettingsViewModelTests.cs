using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexGrades.App.Core;
using NexGrades.App.Features.Settings;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;
using NexGrades.App.Theming;
using NexGrades.App.Updates;

namespace NexGrades.App.Tests.Features.Settings;

/// <summary>Tests <see cref="SettingsViewModel"/>: the data folder (#399), the log folder and loading the page.</summary>
[Collection(NavigationParametersState.Name)]
public sealed class SettingsViewModelTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private sealed class FakeFolderOpener(Exception? toThrow = null) : IFolderOpener
    {
        public List<string> Opened { get; } = [];

        public void Open(string path)
        {
            if (toThrow is not null)
            {
                throw toThrow;
            }

            Opened.Add(path);
        }
    }

    private (SettingsViewModel ViewModel, FakeFolderOpener Opener, FakeSnackbar Snackbar, AppDataPaths Paths) Create(Exception? openerFailure = null, UpdateSettingsViewModel? updates = null, AppearanceSettingsViewModel? appearance = null, LanguageSettingsViewModel? language = null, DatabaseLocation? location = null)
    {
        var paths = new AppDataPaths(_folder.Path);
        var opener = new FakeFolderOpener(openerFailure);
        var (snackbar, fake) = FakeSnackbar.Create();
        var viewModel = new SettingsViewModel(location ?? new DatabaseLocation($"Data Source={paths.DatabaseFilePath}", IsOverride: false), snackbar, paths, opener, NullLogger<SettingsViewModel>.Instance, updates!, appearance!, language!, null!, null!, null!, null!);
        return (viewModel, opener, fake, paths);
    }

    [Fact]
    public Task OpenDataFolder_ShowsAndOpensTheFolderOfTheDefaultDatabaseAsync() => StaTestRunner.RunAsync(() =>
    {
        var (viewModel, opener, snackbar, paths) = Create();
        var expected = Path.GetDirectoryName(Path.GetFullPath(paths.DatabaseFilePath))!;
        _ = Directory.CreateDirectory(expected);

        viewModel.OpenDataFolderCommand.Execute(null);

        Assert.True(viewModel.HasDataFolder);
        Assert.Equal(expected, viewModel.DataFolder);
        Assert.Equal([expected], opener.Opened);
        Assert.Empty(snackbar.Titles);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpenDataFolder_ShowsAndOpensTheFolderOfAnOverriddenDatabaseAsync() => StaTestRunner.RunAsync(() =>
    {
        var folder = Path.Combine(_folder.Path, "elsewhere");
        _ = Directory.CreateDirectory(folder);
        var location = new DatabaseLocation($"Data Source={Path.Combine(folder, "grades.db")}", IsOverride: true);
        var (viewModel, opener, _, _) = Create(location: location);

        viewModel.OpenDataFolderCommand.Execute(null);

        Assert.Equal(folder, viewModel.DataFolder);
        Assert.Equal([folder], opener.Opened);
        return Task.CompletedTask;
    });

    [Fact]
    public Task DataFolder_IsMissing_WhenTheDatabaseIsNotAFileAsync() => StaTestRunner.RunAsync(() =>
    {
        var (viewModel, _, _, _) = Create(location: new DatabaseLocation("Data Source=:memory:", IsOverride: true));

        Assert.False(viewModel.HasDataFolder);
        Assert.Null(viewModel.DataFolder);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpenDataFolder_ReportsThroughTheSnackbarAndCreatesNothing_WhenTheFolderIsMissingAsync() => StaTestRunner.RunAsync(() =>
    {
        var folder = Path.Combine(_folder.Path, "gone");
        var location = new DatabaseLocation($"Data Source={Path.Combine(folder, "app.db")}", IsOverride: true);
        var (viewModel, opener, snackbar, _) = Create(location: location);

        viewModel.OpenDataFolderCommand.Execute(null);

        Assert.False(Directory.Exists(folder));
        Assert.Empty(opener.Opened);
        Assert.Equal(["Error"], snackbar.Titles);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpenDataFolder_ReportsThroughTheSnackbar_WhenTheOpenerThrowsIOExceptionAsync() => StaTestRunner.RunAsync(() =>
    {
        var location = new DatabaseLocation($"Data Source={Path.Combine(_folder.Path, "app.db")}", IsOverride: true);
        var (viewModel, _, snackbar, _) = Create(new IOException("boom"), location: location);

        var exception = Record.Exception(() => viewModel.OpenDataFolderCommand.Execute(null));

        Assert.Null(exception);
        Assert.Equal(["Error"], snackbar.Titles);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpenLogFolder_CreatesTheMissingFolderAndOpensItAsync() => StaTestRunner.RunAsync(() =>
    {
        var (viewModel, opener, snackbar, paths) = Create();
        Assert.False(Directory.Exists(paths.LogDirectory));

        viewModel.OpenLogFolderCommand.Execute(null);

        Assert.True(Directory.Exists(paths.LogDirectory));
        Assert.Equal([paths.LogDirectory], opener.Opened);
        Assert.Empty(snackbar.Titles);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpenLogFolder_OpensTheExistingFolder_WhenItAlreadyExistsAsync() => StaTestRunner.RunAsync(() =>
    {
        var (viewModel, opener, snackbar, paths) = Create();
        _ = Directory.CreateDirectory(paths.LogDirectory);

        viewModel.OpenLogFolderCommand.Execute(null);

        Assert.Equal([paths.LogDirectory], opener.Opened);
        Assert.Empty(snackbar.Titles);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpenLogFolder_ReportsThroughTheSnackbar_WhenTheOpenerThrowsIOExceptionAsync() => StaTestRunner.RunAsync(() =>
    {
        var (viewModel, opener, snackbar, _) = Create(new IOException("boom"));

        var exception = Record.Exception(() => viewModel.OpenLogFolderCommand.Execute(null));

        Assert.Null(exception);
        Assert.Empty(opener.Opened);
        Assert.Equal(["Error"], snackbar.Titles);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpenLogFolder_ReportsThroughTheSnackbar_WhenTheFolderCannotBeCreatedAsync() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, opener, snackbar, paths) = Create();
        // A file where the "logs" folder should be makes CreateDirectory fail.
        await File.WriteAllTextAsync(paths.LogDirectory, "x");

        var exception = Record.Exception(() => viewModel.OpenLogFolderCommand.Execute(null));

        Assert.Null(exception);
        Assert.Empty(opener.Opened);
        Assert.Equal(["Error"], snackbar.Titles);
    });

    [Fact]
    public Task OnNavigatedToAsync_LoadsTheStoredUpdatePreferences_WhenThePageOpens() => StaTestRunner.RunAsync(async () =>
    {
        var store = new FakeUserSettingsStore { Current = new UserSettings { AutoCheckForUpdates = false, ReceiveBetaUpdates = true } };
        var coordinator = new UpdateCoordinator(new FakeUpdateClient(), store, Options.Create(new UpdateFeedOptions()), NullLogger<UpdateCoordinator>.Instance);
        var navigator = new PageNavigator(FakeNavigationService.Create(), NullLogger<PageNavigator>.Instance, _ => { });
        var notice = new UpdateNoticeViewModel(coordinator, navigator, new FakeAppShutdown(), action => action());
        var (snackbar, _) = FakeSnackbar.Create();
        var updates = new UpdateSettingsViewModel(coordinator, store, notice, snackbar, NullLogger<UpdateSettingsViewModel>.Instance, action => action());
        var appearance = new AppearanceSettingsViewModel(new AppThemeService(store, new WpfThemeApplier(), NullLogger<AppThemeService>.Instance), snackbar);
        var language = new LanguageSettingsViewModel(new AppLanguageService(store, NullLogger<AppLanguageService>.Instance), snackbar, navigator, new FakeAppRestarter());
        var (viewModel, _, _, _) = Create(updates: updates, appearance: appearance, language: language);

        await viewModel.OnNavigatedToAsync();

        Assert.Same(updates, viewModel.Updates);
        Assert.False(updates.AutoCheckForUpdates);
        Assert.True(updates.ReceiveBetaUpdates);
        Assert.Equal(0, store.UpdateCalls);
    });
}
