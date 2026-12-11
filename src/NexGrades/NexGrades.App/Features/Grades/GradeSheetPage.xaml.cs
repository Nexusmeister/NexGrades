using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Abstractions.Controls;

namespace NexGrades.App.Features.Grades;

/// <summary>
/// The grade sheet page of one subject instance.
/// </summary>
public partial class GradeSheetPage : INavigableView<GradeSheetViewModel>
{
    /// <summary>The open details body keeps this least height (the same as the row in the XAML), so the title and the grade actions stay in view.</summary>
    private const double DetailsBodyMinHeight = 140;

    /// <summary>Creates the page, which the navigation service resolves from DI together with its view model.</summary>
    /// <param name="vm">The view model that drives this page.</param>
    public GradeSheetPage(GradeSheetViewModel vm)
    {
        ViewModel = vm;
        DataContext = this;

        InitializeComponent();
        ApplyDetailsRow();

        // A typed grade lives in the cell editor until it is committed; the navigator commits it before it asks
        // whether the page may be left, so it is saved or flagged as unsaved rather than lost.
        vm.CommitPendingInput = CommitPendingCellEdit;
        vm.PropertyChanged += ViewModel_PropertyChanged;
    }

    /// <summary>
    /// Scrolls the details body back to its top when another cell is selected or a grade is voided or restored. The
    /// scroll viewer keeps its offset otherwise, and the buttons of the new card (Void, Restore) could sit above the view.
    /// </summary>
    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GradeSheetViewModel.SelectedCell) or nameof(GradeSheetViewModel.HasDetail))
        {
            DetailsScroll.ScrollToTop();
        }
        else if (e.PropertyName == nameof(GradeSheetViewModel.HasSheet))
        {
            ApplyDetailsRow();
        }
    }

    /// <summary>Commits the grid's cell or row edit in progress; false when the grid rejected the edit.</summary>
    private bool CommitPendingCellEdit() => SheetGrid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);

    /// <summary>
    /// Gives the details body the space below the sheet while the expander is open and none while it is closed, so the
    /// sheet takes the whole height then. Only the expander header lives in its own row; the body scrolls in a star row.
    /// </summary>
    private void DetailsExpander_Toggled(object sender, RoutedEventArgs e)
    {
        ApplyDetailsRow();
    }

    /// <summary>Reserves the star row only while the sheet is shown and the expander is open, so the empty and error states keep no blank space.</summary>
    private void ApplyDetailsRow()
    {
        var open = ViewModel.HasSheet && DetailsExpander.IsExpanded;
        DetailsBodyRow.Height = open ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        DetailsBodyRow.MinHeight = open ? DetailsBodyMinHeight : 0;
    }


    /// <summary>The view model that drives this page.</summary>
    public GradeSheetViewModel ViewModel { get; }
}
