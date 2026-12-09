using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexGrades.App.Core;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;

namespace NexGrades.App.Features.Settings;

/// <summary>
/// The "Database" section of the settings page: removes all data and starts over with an empty grade book. The reset
/// is scheduled with a verified backup and applied when the app starts again, so the command ends by restarting the
/// app. Exposed as <c>SettingsViewModel.Database</c>.
/// </summary>
/// <param name="coordinator">Backs the database up and schedules the reset.</param>
/// <param name="dialogs">Asks the user to confirm and acknowledge.</param>
/// <param name="contentDialogService">Tells the user where the backup is.</param>
/// <param name="snackbar">Reports a reset that could not be scheduled.</param>
/// <param name="pageNavigator">Asks the current page whether it may be left before restarting.</param>
/// <param name="restarter">Closes the app and starts it again.</param>
public sealed partial class DatabaseSettingsViewModel(
    DatabaseResetCoordinator coordinator,
    IResetDatabaseDialogService dialogs,
    IContentDialogService contentDialogService,
    ISnackbarService snackbar,
    PageNavigator pageNavigator,
    IAppRestarter restarter) : ObservableObject
{
    /// <summary>Whether this database can be reset from the app; the page shows a notice instead of the button when not.</summary>
    public bool IsAvailable { get; } = coordinator.IsAvailable;

    /// <summary>True while the backup is being made, so the page can show progress and disable the button.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetDatabaseCommand))]
    private bool _isResetting;

    /// <summary>
    /// After the user confirmed and acknowledged, and the current page agreed to be left, backs the database up,
    /// tells the user where the backup is and restarts the app, which then starts with an empty database. If the
    /// backup fails nothing is reset and a snackbar says so.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanResetDatabase))]
    private async Task ResetDatabaseAsync()
    {
        if (!await dialogs.ConfirmAsync())
        {
            return;
        }

        if (!await pageNavigator.ConfirmLeaveAsync())
        {
            return;
        }

        IsResetting = true;
        var backupPath = await coordinator.ScheduleResetAsync();
        if (backupPath is null)
        {
            ShowFailure();
            IsResetting = false;
            return;
        }

        // The reset is scheduled and cannot be undone, so the app restarts however the notice ends.
        try
        {
            _ = await contentDialogService.ShowSimpleDialogAsync(
                new SimpleContentDialogCreateOptions
                {
                    Title = TextResources.Text("Settings_ResetDatabase_Done_Title"),
                    Content = TextResources.Format("Settings_ResetDatabase_Done_Message_Format", backupPath),
                    CloseButtonText = TextResources.Text("Settings_ResetDatabase_Done_Restart"),
                });
        }
        finally
        {
            _ = await pageNavigator.ConfirmExitAsync();
            restarter.RequestRestart();
        }
    }

    private bool CanResetDatabase() => IsAvailable && !IsResetting;

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The outcome is already decided; a failing snackbar must not turn it into an unhandled exception.")]
    private void ShowFailure()
    {
        try
        {
            snackbar.Show(
                TextResources.Text("Common_Error"),
                TextResources.Text("Settings_ResetDatabase_Failed"),
                ControlAppearance.Caution,
                new SymbolIcon(SymbolRegular.ErrorCircle24),
                TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Reporting the database reset failure failed: {ex.GetType().Name}");
        }
    }
}
