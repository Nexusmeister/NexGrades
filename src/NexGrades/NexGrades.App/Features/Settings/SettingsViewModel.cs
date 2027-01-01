using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Features.Onboarding;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Storage;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;

namespace NexGrades.App.Features.Settings;

/// <summary>
/// View model of the settings page. It shows where the database is, opens that folder and the log folder, and holds
/// the update section in <see cref="Updates"/>.
/// </summary>
/// <param name="databaseLocation">Says which database file is in use.</param>
/// <param name="snackbarService">Reports a failed folder open and the outcome of a settings reset.</param>
/// <param name="appDataPaths">Locates the log folder.</param>
/// <param name="folderOpener">Shows the data and log folders in the file browser.</param>
/// <param name="logger">Records a failure to open a folder.</param>
/// <param name="updates">The update section of the page.</param>
/// <param name="appearance">The appearance section of the page.</param>
/// <param name="language">The language section of the page.</param>
/// <param name="database">The database section of the page.</param>
/// <param name="resetService">Returns the preferences to their defaults.</param>
/// <param name="contentDialogService">Asks the user to confirm the reset.</param>
/// <param name="pageNavigator">Opens the onboarding again on request.</param>
public partial class SettingsViewModel(
    DatabaseLocation databaseLocation,
    ISnackbarService snackbarService,
    IAppDataPaths appDataPaths,
    IFolderOpener folderOpener,
    ILogger<SettingsViewModel> logger,
    UpdateSettingsViewModel updates,
    AppearanceSettingsViewModel appearance,
    LanguageSettingsViewModel language,
    DatabaseSettingsViewModel database,
    SettingsResetService resetService,
    IContentDialogService contentDialogService,
    PageNavigator pageNavigator) : ViewModel
{
    /// <summary>The update section: version, update preferences, "Check for updates now" and "Restart now".</summary>
    public UpdateSettingsViewModel Updates { get; } = updates;

    /// <summary>The appearance section: the colour theme.</summary>
    public AppearanceSettingsViewModel Appearance { get; } = appearance;

    /// <summary>The language section: the app language, which applies after a restart.</summary>
    public LanguageSettingsViewModel Language { get; } = language;

    /// <summary>The database section: resetting the database to start over.</summary>
    public DatabaseSettingsViewModel Database { get; } = database;

    /// <summary>
    /// The folder of the database file that is in use, also when a <c>sqlite</c> connection string overrides the
    /// default location; <see langword="null"/> when the database is not a file. Shown on the page and never logged.
    /// </summary>
    public string? DataFolder => Path.GetDirectoryName(databaseLocation.FilePath);

    /// <summary>Whether <see cref="DataFolder"/> names a folder that the page can show and open.</summary>
    public bool HasDataFolder => DataFolder is not null;

    /// <summary>Reloads the stored update and appearance preferences each time the page is shown.</summary>
    /// <param name="parameter">Not used; the settings page takes no parameter.</param>
    protected override async Task OnNavigatedToAsync(object? parameter)
    {
        await base.OnNavigatedToAsync(parameter);
        await Updates.LoadAsync();
        await Appearance.LoadAsync();
        await Language.LoadAsync();
    }

    /// <summary>
    /// Opens the first-start onboarding on request. It does not need an empty grade book, and what it creates is
    /// added to the existing data.
    /// </summary>
    [RelayCommand]
    private void StartOnboarding() => _ = pageNavigator.NavigateWithHierarchy<OnboardingPage>();

    /// <summary>
    /// Opens the folder of the database file in the file browser. The folder is not created: the database is already
    /// in it. Failure is reported in a snackbar, and the log entry carries a constant message only, as for the log
    /// folder.
    /// </summary>
    [RelayCommand]
    public void OpenDataFolder()
    {
        var directory = DataFolder;
        if (directory is not null && Directory.Exists(directory))
        {
            try
            {
                folderOpener.Open(directory);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Reported below.
            }
        }

        LogOpenDataFolderFailed();
        ShowSnackbar(
            TextResources.Text("Common_Error"),
            TextResources.Text("Settings_SaveLocation_OpenFailed"),
            ControlAppearance.Caution,
            SymbolRegular.ErrorCircle24);
    }

    /// <summary>
    /// Opens the log folder in the file browser, creating it first when logging has not yet. Failure is reported in
    /// a snackbar. The log entry carries a constant message only and not the exception, because the exception text can
    /// contain the path, which carries the Windows user name.
    /// </summary>
    [RelayCommand]
    public void OpenLogFolder()
    {
        try
        {
            var directory = appDataPaths.LogDirectory;
            _ = Directory.CreateDirectory(directory);
            folderOpener.Open(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogOpenLogFolderFailed();
            snackbarService.Show(
                TextResources.Text("Common_Error"),
                TextResources.Text("Settings_Logs_OpenFailed"),
                ControlAppearance.Caution,
                new SymbolIcon(SymbolRegular.ErrorCircle24),
                TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// After a confirmation, returns the theme, language and update preferences to their defaults and shows them on
    /// the page. The database, backups and log files are not touched. A failed write changes nothing and is reported
    /// in a snackbar.
    /// </summary>
    [RelayCommand]
    [SuppressMessage("Usage", "VSTHRD003:Avoid awaiting foreign Tasks", Justification = "The saves are the section view models' own and never fault; waiting for them keeps a late save from overwriting the reset.")]
    private async Task ResetSettingsAsync()
    {
        var confirmation = await contentDialogService.ShowSimpleDialogAsync(
            new SimpleContentDialogCreateOptions
            {
                Title = TextResources.Text("Settings_Reset_Dialog_Title"),
                Content = TextResources.Text("Settings_Reset_Dialog_Message"),
                PrimaryButtonText = TextResources.Text("Settings_Reset_Dialog_Confirm"),
                CloseButtonText = TextResources.Text("Common_Cancel"),
            });
        if (confirmation != ContentDialogResult.Primary)
        {
            return;
        }

        // A save started by a choice just before the dialog must not land after the reset.
        await Appearance.PendingSave;
        await Language.PendingSave;

        if (!await resetService.ResetAsync())
        {
            ShowSnackbar(
                TextResources.Text("Common_Error"),
                TextResources.Text("Settings_Reset_SaveFailed"),
                ControlAppearance.Caution,
                SymbolRegular.ErrorCircle24);
            return;
        }

        await Updates.LoadAsync();
        await Appearance.LoadAsync();
        await Language.LoadAsync();

        ShowSnackbar(
            TextResources.Text("Settings_Reset_Button"),
            TextResources.Text("Settings_Reset_Done"),
            ControlAppearance.Success,
            SymbolRegular.CheckmarkCircle24);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The outcome is already decided; a failing snackbar must not turn it into an unhandled exception.")]
    private void ShowSnackbar(string title, string message, ControlAppearance appearance, SymbolRegular icon)
    {
        try
        {
            snackbarService.Show(title, message, appearance, new SymbolIcon(icon), TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            // Nothing is left to report to.
            Debug.WriteLine($"Showing a settings message failed: {ex.GetType().Name}");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The data folder could not be opened.")]
    private partial void LogOpenDataFolderFailed();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The log folder could not be opened.")]
    private partial void LogOpenLogFolderFailed();
}
