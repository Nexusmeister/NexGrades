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
