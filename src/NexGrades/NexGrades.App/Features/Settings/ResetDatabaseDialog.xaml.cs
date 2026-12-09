using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Settings;

/// <summary>
/// Asks the user to confirm that the whole database is removed. The primary button is enabled only while
/// <see cref="ResetDatabaseDialogViewModel.IsConfirmed"/> is true.
/// </summary>
public partial class ResetDatabaseDialog : ContentDialog
{
    /// <summary>Creates the dialog on top of the given dialog host.</summary>
    /// <param name="dialogHost">The shell's dialog host.</param>
    /// <param name="viewModel">The state the dialog edits.</param>
    public ResetDatabaseDialog(ContentDialogHost? dialogHost, ResetDatabaseDialogViewModel viewModel)
        : base(dialogHost)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
