using System.Globalization;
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
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Settings;

[Collection(NavigationParametersState.Name)]
public sealed class SettingsViewModelResetTests : IDisposable
{
    private static readonly CultureInfo _windows = CultureInfo.GetCultureInfo("en-US");

    private readonly TempFolder _folder = new();
    private readonly FakeUserSettingsStore _store = new()
    {
        Current = new UserSettings
        {
            AutoCheckForUpdates = false,
            ReceiveBetaUpdates = true,
            Theme = ThemePreference.Dark,
            Language = LanguagePreference.German,
            LastRunVersion = "1.2.3",
        },
    };

    private readonly FakeThemeApplier _applier = new();

    public void Dispose() => _folder.Dispose();

    private async Task<(SettingsViewModel ViewModel, FakeSnackbar Snackbar, FakeContentDialogService Dialog, AppThemeService Theme, AppLanguageService Language)> CreateAsync(ContentDialogResult answer)
    {
        var coordinator = new UpdateCoordinator(new FakeUpdateClient(), _store, Options.Create(new UpdateFeedOptions()), NullLogger<UpdateCoordinator>.Instance);
        var navigator = new PageNavigator(FakeNavigationService.Create(), NullLogger<PageNavigator>.Instance, _ => { });
        var notice = new UpdateNoticeViewModel(coordinator, navigator, new FakeAppShutdown(), action => action());
        var (snackbar, fakeSnackbar) = FakeSnackbar.Create();
        var updates = new UpdateSettingsViewModel(coordinator, _store, notice, snackbar, NullLogger<UpdateSettingsViewModel>.Instance, action => action());
        var theme = new AppThemeService(_store, _applier, NullLogger<AppThemeService>.Instance);
        await theme.InitializeAsync();
        var languageService = new AppLanguageService(_store, NullLogger<AppLanguageService>.Instance);
        await languageService.InitializeAsync(_windows, _windows);
        var appearance = new AppearanceSettingsViewModel(theme, snackbar);
        var language = new LanguageSettingsViewModel(languageService, snackbar, navigator, new FakeAppRestarter());
        var reset = new SettingsResetService(_store, theme, languageService, NullLogger<SettingsResetService>.Instance);
        var (dialogs, fakeDialog) = FakeContentDialogService.Create(answer);
        var viewModel = new SettingsViewModel(null!, snackbar, new AppDataPaths(_folder.Path), null!, NullLogger<SettingsViewModel>.Instance, updates, appearance, language, null!, reset, dialogs, null!);
        await viewModel.OnNavigatedToAsync();
        return (viewModel, fakeSnackbar, fakeDialog, theme, languageService);
    }

    [Fact]
    public Task ResetSettingsCommand_ChangesNothing_WhenTheDialogIsDeclined() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, snackbar, dialog, theme, _) = await CreateAsync(ContentDialogResult.None);
        var before = _store.Current;
        var updatesBefore = _store.UpdateCalls;
        _applier.Applied.Clear();

        await viewModel.ResetSettingsCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.Shown);
        Assert.Equal(before, _store.Current);
        Assert.Equal(updatesBefore, _store.UpdateCalls);
        Assert.Empty(_applier.Applied);
        Assert.Equal(ThemePreference.Dark, theme.Current);
        Assert.Equal(ThemePreference.Dark, viewModel.Appearance.SelectedTheme);
        Assert.Empty(snackbar.Titles);
    });

    [Fact]
    public Task ResetSettingsCommand_ResetsTheStoreAndShowsDefaults_WhenConfirmed() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, snackbar, _, _, _) = await CreateAsync(ContentDialogResult.Primary);
        Assert.False(viewModel.Updates.AutoCheckForUpdates);
        Assert.True(viewModel.Updates.ReceiveBetaUpdates);
        Assert.Equal(ThemePreference.Dark, viewModel.Appearance.SelectedTheme);
        Assert.Equal(LanguagePreference.German, viewModel.Language.SelectedLanguage);

        await viewModel.ResetSettingsCommand.ExecuteAsync(null);

        Assert.True(_store.Current.AutoCheckForUpdates);
        Assert.False(_store.Current.ReceiveBetaUpdates);
        Assert.Equal(ThemePreference.System, _store.Current.Theme);
        Assert.Equal(LanguagePreference.System, _store.Current.Language);
        Assert.Equal("1.2.3", _store.Current.LastRunVersion);
        Assert.True(viewModel.Updates.AutoCheckForUpdates);
        Assert.False(viewModel.Updates.ReceiveBetaUpdates);
        Assert.Equal(ThemePreference.System, viewModel.Appearance.SelectedTheme);
        Assert.Equal(LanguagePreference.System, viewModel.Language.SelectedLanguage);
        Assert.Equal(["Reset settings"], snackbar.Titles);
        Assert.Equal(["Settings were reset."], snackbar.Messages);
    });

    [Fact]
    public Task ResetSettingsCommand_AppliesTheSystemThemeAtOnce_WhenConfirmed() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, _, _, theme, _) = await CreateAsync(ContentDialogResult.Primary);
        _applier.Applied.Clear();

        await viewModel.ResetSettingsCommand.ExecuteAsync(null);

        Assert.Equal([ThemePreference.System], _applier.Applied);
        Assert.Equal(ThemePreference.System, theme.Current);
    });

    [Fact]
    public Task ResetSettingsCommand_ShowsRestartPending_WhenTheSavedLanguageWasChanged() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, _, _, _, language) = await CreateAsync(ContentDialogResult.Primary);
        Assert.False(viewModel.Language.IsRestartPending);

        await viewModel.ResetSettingsCommand.ExecuteAsync(null);

        Assert.True(language.IsRestartPending);
        Assert.True(viewModel.Language.IsRestartPending);
    });

    [Fact]
    public Task ResetSettingsCommand_ShowsCautionSnackbarAndKeepsValues_WhenTheSaveFails() => StaTestRunner.RunAsync(async () =>
    {
        var (viewModel, snackbar, _, theme, _) = await CreateAsync(ContentDialogResult.Primary);
        var before = _store.Current;
        _applier.Applied.Clear();
        _store.UpdateFailure = new IOException("disk full");

        await viewModel.ResetSettingsCommand.ExecuteAsync(null);

        Assert.Equal(before, _store.Current);
        Assert.Empty(_applier.Applied);
        Assert.Equal(ThemePreference.Dark, theme.Current);
        Assert.False(viewModel.Updates.AutoCheckForUpdates);
        Assert.True(viewModel.Updates.ReceiveBetaUpdates);
        Assert.Equal(ThemePreference.Dark, viewModel.Appearance.SelectedTheme);
        Assert.Equal(LanguagePreference.German, viewModel.Language.SelectedLanguage);
        Assert.Equal(["Error"], snackbar.Titles);
        Assert.Equal(["The settings could not be reset. Nothing was changed."], snackbar.Messages);
    });
}
