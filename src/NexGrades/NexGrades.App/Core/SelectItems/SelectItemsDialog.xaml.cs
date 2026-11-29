using Wpf.Ui.Controls;

namespace NexGrades.App.Core.SelectItems;

/// <summary>
/// Asks the teacher to check one or more entries of a list. The primary button stays visible, because the WPF-UI
/// template hides a disabled primary button. The choice is checked on click instead, and while nothing is checked the
/// dialog stays open and says why.
/// </summary>
public partial class SelectItemsDialog : ContentDialog
{
    private readonly SelectItemsDialogViewModel _viewModel;

    /// <summary>Creates the dialog on top of the given dialog host.</summary>
    /// <param name="dialogHost">The shell's dialog host.</param>
    /// <param name="viewModel">The entries and the choice the dialog edits.</param>
    public SelectItemsDialog(ContentDialogHost? dialogHost, SelectItemsDialogViewModel viewModel)
        : base(dialogHost)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnButtonClick(ContentDialogButton button)
    {
        // Keep the dialog open and show the reason while nothing is checked.
        if (button == ContentDialogButton.Primary && !_viewModel.Revalidate())
        {
            return;
        }

        base.OnButtonClick(button);
    }
}
