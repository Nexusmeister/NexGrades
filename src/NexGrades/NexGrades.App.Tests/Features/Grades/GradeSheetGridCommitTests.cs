using System.Windows.Input;
using NexGrades.App.Features.Grades;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Grades;

/// <summary>
/// Commits grades through the real <see cref="System.Windows.Controls.DataGrid"/>. A cell saves while the grid commits
/// its row and SQLite answers synchronously, so a save that replaces the rows or columns pulls them away from under the
/// commit and the grid throws (issue #383). These tests keep the sheet in place for every way a cell can save.
/// </summary>
[Collection(NavigationParametersState.Name)]
public class GradeSheetGridCommitTests
{
    /// <summary>The ways a teacher ends a cell edit.</summary>
    public enum CommitBy
    {
        /// <summary>The Enter key, which also moves down one row.</summary>
        Enter,

        /// <summary>Going to a cell of another row, as with a mouse click.</summary>
        AnotherRow,

        /// <summary>The page's commit before it is left.</summary>
        LeavingThePage,
    }

    [Theory]
    [InlineData(true, CommitBy.Enter)]
    [InlineData(true, CommitBy.AnotherRow)]
    [InlineData(true, CommitBy.LeavingThePage)]
    [InlineData(false, CommitBy.Enter)]
    public void EmptyingACell_VoidsTheGradeOnce_AndKeepsTheSheet(bool showVoided, CommitBy commitBy) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided);
        var rows = host.ViewModel.Rows;
        var columns = host.ViewModel.Columns;
        await host.TypeAsync(0, GradeSheetPageHost.First, string.Empty);

        await CommitAsync(host, commitBy);

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.NotNull(grade.VoidedOn);
        Assert.Single(host.Snackbar.Titles);
        Assert.Same(rows, host.ViewModel.Rows);
        Assert.Same(columns, host.ViewModel.Columns);

        var cell = host.Cell(0, GradeSheetPageHost.First);
        Assert.Equal(showVoided, cell.IsVoidedGrade);
        Assert.Equal(showVoided ? "2" : string.Empty, cell.Text);
        Assert.Equal(cell.Text, host.DisplayedText(0, GradeSheetPageHost.First));
        Assert.False(cell.HasError);
        Assert.False(host.ViewModel.HasUnsavedInput);
        Assert.Equal(GradeAverageFormatter.Missing, host.Row(0).SubjectAverageText);

        // Enter and a click go on to the next row; leaving keeps the cell.
        var expectedRow = commitBy == CommitBy.LeavingThePage ? 0 : 1;
        Assert.Same(host.Row(expectedRow), host.Grid.CurrentCell.Item);
        Assert.Same(host.GridColumn(GradeSheetPageHost.First), host.Grid.CurrentCell.Column);
        Assert.Same(host.Cell(expectedRow, GradeSheetPageHost.First), host.ViewModel.SelectedCell);
    });

    [Fact]
    public void EmptyingACell_SavesEveryCellOfTheRowOnce_WhenTwoCellsWereEdited() => SharedStaThread.RunPumped(async () =>
    {
        // Cells of one row are saved together when the grid commits the row, so a save must not disturb the next one.
        using var host = await OpenAsync(showVoided: true);
        await host.TypeAsync(0, GradeSheetPageHost.First, string.Empty);
        await host.TypeAsync(0, GradeSheetPageHost.Second, "3");

        await host.PressEnterAsync();

        var grades = await host.LoadGradesAsync();
        Assert.Equal(2, grades.Count);
        Assert.NotNull(Assert.Single(grades, g => g.Assessment!.Title == GradeSheetPageHost.First).VoidedOn);
        var second = Assert.Single(grades, g => g.Assessment!.Title == GradeSheetPageHost.Second);
        Assert.Null(second.VoidedOn);
        Assert.Equal(3.0m, second.Value);
        Assert.True(host.Cell(0, GradeSheetPageHost.First).IsVoidedGrade);
        Assert.Equal("3", host.DisplayedText(0, GradeSheetPageHost.Second));
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VoidedGrade_CanBeRestoredAndChanged_AfterTheCellWasEmptied(bool showVoided) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided);
        await host.TypeAsync(0, GradeSheetPageHost.First, string.Empty);
        await CommitAsync(host, CommitBy.LeavingThePage);
        if (showVoided)
        {
            Assert.True(host.ViewModel.RestoreGradeCommand.CanExecute(null));
            await host.ViewModel.RestoreGradeCommand.ExecuteAsync(null);
            Assert.Null(Assert.Single(await host.LoadGradesAsync()).VoidedOn);
        }

        await host.TypeAsync(0, GradeSheetPageHost.First, "4");
        await host.PressEnterAsync();

        var active = Assert.Single(await host.LoadGradesAsync(), g => g.VoidedOn is null);
        Assert.Equal(4.0m, active.Value);
        Assert.Equal("4", host.DisplayedText(0, GradeSheetPageHost.First));
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnteringGrades_SavesEachOnce_AndKeepsInvalidText(bool showVoided) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided);
        var rows = host.ViewModel.Rows;

        await host.TypeAsync(1, GradeSheetPageHost.First, "3");
        await host.PressEnterAsync();
        await host.TypeAsync(1, GradeSheetPageHost.First, "4");
        await host.PressEnterAsync();
        await host.TypeAsync(1, GradeSheetPageHost.Second, "x");
        await host.PressEnterAsync();

        Assert.Same(rows, host.ViewModel.Rows);
        var grades = await host.LoadGradesAsync();
        Assert.Equal(2, grades.Count);
        Assert.Equal(4.0m, grades[1].Value);
        var invalid = host.Cell(1, GradeSheetPageHost.Second);
        Assert.True(invalid.HasError);
        Assert.Equal("x", invalid.Text);
        Assert.True(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData("")]
    [InlineData("3")]
    public void CommittingACell_KeepsTheTextAndTheSheet_WhenTheYearWasClosedMeanwhile(string typed) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided: true);
        var rows = host.ViewModel.Rows;
        await host.TypeAsync(0, GradeSheetPageHost.First, typed);
        await host.CloseYearAsync();

        await CommitAsync(host, CommitBy.AnotherRow);

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.Null(grade.VoidedOn);
        Assert.Equal(2.0m, grade.Value);
        Assert.Same(rows, host.ViewModel.Rows);
        var cell = host.Cell(0, GradeSheetPageHost.First);
        Assert.Equal(typed, cell.Text);
        Assert.True(cell.HasError);
        Assert.False(host.ViewModel.IsWritable);
    });

    [Fact]
    public void Reloading_SavesTheGradeStillInTheEditorFirst() => SharedStaThread.RunPumped(async () =>
    {
        // A screen reader can switch the toggle without moving the keyboard focus out of the open editor.
        using var host = await OpenAsync(showVoided: false);
        await host.TypeAsync(0, GradeSheetPageHost.First, "3");

        host.ViewModel.ShowVoidedGrades = true;
        await GradeSheetPageHost.PumpAsync();

        Assert.Equal(3.0m, Assert.Single(await host.LoadGradesAsync()).Value);
        Assert.Equal("3", host.DisplayedText(0, GradeSheetPageHost.First));
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Fact]
    public void ShowVoidedGrades_LeavesAnEmptiedCellEditable_WhenTheUserDeclinesTheReload() => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided: false);
        await host.TypeAsync(1, GradeSheetPageHost.Second, "x");
        await host.PressEnterAsync();
        await host.TypeAsync(0, GradeSheetPageHost.First, string.Empty);

        host.ViewModel.ShowVoidedGrades = true;
        await GradeSheetPageHost.PumpAsync();

        Assert.False(host.ViewModel.ShowVoidedGrades);
        Assert.NotNull(Assert.Single(await host.LoadGradesAsync()).VoidedOn);
        var emptied = host.Cell(0, GradeSheetPageHost.First);
        Assert.False(emptied.IsVoidedGrade);
        Assert.Equal(string.Empty, emptied.Text);
        Assert.True(emptied.IsEditable);
        Assert.Equal("x", host.Cell(1, GradeSheetPageHost.Second).Text);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FinalGrade_IsSavedClearedAndChecked_WithoutReplacingTheSheet(bool showVoided) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided);
        var rows = host.ViewModel.Rows;

        await host.TypeAsync(0, GradeSheetPageHost.FinalGrade, "3");
        await host.PressEnterAsync();
        Assert.Equal(3.0m, Assert.Single(await host.LoadFinalGradesAsync()).OverrideValue);
        Assert.Equal("3", host.DisplayedText(0, GradeSheetPageHost.FinalGrade));

        await host.TypeAsync(0, GradeSheetPageHost.FinalGrade, string.Empty);
        await host.PressEnterAsync();
        Assert.Null(Assert.Single(await host.LoadFinalGradesAsync()).OverrideValue);
        Assert.False(host.ViewModel.HasUnsavedInput);

        await host.TypeAsync(0, GradeSheetPageHost.FinalGrade, "2-");
        await host.PressEnterAsync();
        Assert.Null(Assert.Single(await host.LoadFinalGradesAsync()).OverrideValue);
        Assert.True(host.Row(0).FinalGrade.HasError);
        Assert.Equal("2-", host.DisplayedText(0, GradeSheetPageHost.FinalGrade));
        Assert.Same(rows, host.ViewModel.Rows);
    });

    [Theory]
    [InlineData("")]
    [InlineData("3")]
    public void Escape_BringsTheSavedGradeBack_AndSavesNothing(string typed) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided: true);
        await host.TypeAsync(0, GradeSheetPageHost.First, typed);

        await host.PressAsync(Key.Escape);
        Assert.True(host.ViewModel.CommitPendingInput!());

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.Null(grade.VoidedOn);
        Assert.Equal(2.0m, grade.Value);
        Assert.Equal("2", host.DisplayedText(0, GradeSheetPageHost.First));
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Fact]
    public void Tab_SavesTheGradeAtOnce_AndEditsTheNextCell() => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync(showVoided: true);
        await host.TypeAsync(0, GradeSheetPageHost.First, string.Empty);

        await host.PressAsync(Key.Tab);

        Assert.NotNull(Assert.Single(await host.LoadGradesAsync()).VoidedOn);
        Assert.True(host.Cell(0, GradeSheetPageHost.First).IsVoidedGrade);
        Assert.Same(host.Row(0), host.Grid.CurrentCell.Item);
        Assert.Same(host.GridColumn(GradeSheetPageHost.Second), host.Grid.CurrentCell.Column);
        Assert.IsType<System.Windows.Controls.TextBox>(
            host.GridColumn(GradeSheetPageHost.Second).GetCellContent(host.Row(0)), exactMatch: false);
    });

    [Theory]
    [InlineData(true, "")]
    [InlineData(true, "3")]
    [InlineData(false, "")]
    [InlineData(false, "3")]
    public void VoidGrade_SavesTheOpenEditorFirst(bool showVoided, string typed) => SharedStaThread.RunPumped(async () =>
    {
        // A screen reader can press Void in the details without moving the focus out of the open editor.
        using var host = await OpenAsync(showVoided);
        await host.TypeAsync(0, GradeSheetPageHost.First, typed);

        await host.ViewModel.VoidGradeCommand.ExecuteAsync(null);
        await GradeSheetPageHost.PumpAsync();
        Assert.True(host.ViewModel.CommitPendingInput!());

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.NotNull(grade.VoidedOn);
        Assert.Equal(typed.Length == 0 ? 2.0m : 3.0m, grade.Value);
        Assert.Equal(showVoided, host.Cell(0, GradeSheetPageHost.First).IsVoidedGrade);
        Assert.DoesNotContain("Error", host.Snackbar.Titles);
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData("Add")]
    [InlineData("Edit")]
    [InlineData("Void")]
    [InlineData("Restore")]
    public void AssessmentCommand_SavesTheOpenEditorFirst(string command) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.Primary).Service);
        var viewModel = host.ViewModel;
        if (command == "Restore")
        {
            viewModel.ShowVoidedGrades = true;
            await viewModel.VoidAssessmentCommand.ExecuteAsync(host.SheetColumn(GradeSheetPageHost.Second));
            await GradeSheetPageHost.PumpAsync();
        }

        viewModel.NewAssessmentTitle = "Quiz";
        viewModel.NewAssessmentDate = new DateTime(2025, 9, 20);
        if (command == "Edit")
        {
            viewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.Second));
            viewModel.EditAssessmentDate = new DateTime(2025, 9, 20);
        }

        await host.TypeAsync(0, GradeSheetPageHost.First, "3");
        var rows = viewModel.Rows;

        await (command switch
        {
            "Add" => viewModel.AddAssessmentCommand.ExecuteAsync(null),
            "Edit" => viewModel.SaveAssessmentEditCommand.ExecuteAsync(null),
            "Void" => viewModel.VoidAssessmentCommand.ExecuteAsync(host.SheetColumn(GradeSheetPageHost.Second)),
            _ => viewModel.RestoreAssessmentCommand.ExecuteAsync(host.SheetColumn(GradeSheetPageHost.Second)),
        });
        await GradeSheetPageHost.PumpAsync();

        Assert.NotSame(rows, viewModel.Rows);
        Assert.Equal(3.0m, Assert.Single(await host.LoadGradesAsync()).Value);
        Assert.Equal("3", host.DisplayedText(0, GradeSheetPageHost.First));
        Assert.DoesNotContain("Error", host.Snackbar.Titles);
    });

    private static async Task<GradeSheetPageHost> OpenAsync(bool showVoided)
    {
        var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        if (showVoided)
        {
            host.ViewModel.ShowVoidedGrades = true;
            await GradeSheetPageHost.PumpAsync();
            Assert.False(host.ViewModel.IsLoading);
        }

        return host;
    }

    private static async Task CommitAsync(GradeSheetPageHost host, CommitBy commitBy)
    {
        switch (commitBy)
        {
            case CommitBy.Enter:
                await host.PressEnterAsync();
                return;
            case CommitBy.AnotherRow:
                host.SelectCell(1, GradeSheetPageHost.First);
                break;
            default:
                Assert.True(host.ViewModel.CommitPendingInput!());
                break;
        }

        await GradeSheetPageHost.PumpAsync();
    }
}
