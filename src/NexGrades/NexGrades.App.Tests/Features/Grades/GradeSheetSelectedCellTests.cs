using System.Windows;
using System.Windows.Controls;
using NexGrades.App.Features.Grades;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Domain.Grading;

namespace NexGrades.App.Tests.Features.Grades;

/// <summary>
/// Checks that the grade cell reported by <see cref="DataGridColumnsBehavior.SelectedCellProperty"/> survives the grid
/// losing keyboard focus (which makes the DataGrid reset its current cell, as when the user clicks a button of the
/// detail panel), and that moving to another cell still changes it.
/// </summary>
public class GradeSheetSelectedCellTests
{
    [Fact]
    public void SelectedCell_Stays_WhenTheGridResetsItsCurrentCell()
    {
        SharedStaThread.Run(() =>
        {
            var (window, grid, row) = CreateGrid();
            try
            {
                grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[1]);
                Assert.Same(row.Cells[0], DataGridColumnsBehavior.GetSelectedCell(grid));

                // This is what the DataGrid does when keyboard focus moves into the detail panel.
                grid.CurrentCell = default;

                Assert.Same(row.Cells[0], DataGridColumnsBehavior.GetSelectedCell(grid));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void SelectedCell_Clears_WhenTheCurrentCellMovesToANonGradeCell()
    {
        SharedStaThread.Run(() =>
        {
            var (window, grid, row) = CreateGrid();
            try
            {
                grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[1]);
                grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[0]);

                Assert.Null(DataGridColumnsBehavior.GetSelectedCell(grid));
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static (Window Window, DataGrid Grid, GradeSheetRow Row) CreateGrid()
    {
        var row = CreateRow();
        var studentColumn = new GradeSheetColumn { Kind = GradeSheetColumnKind.Student, Header = "Student" };
        var assessment = new GradeSheetColumn
        {
            Kind = GradeSheetColumnKind.Assessment,
            Header = "Test 1",
            SubHeader = "9/3/2025",
            CellIndex = 0,
            AssessmentId = 5,
            BucketId = 10,
        };
        var grid = new DataGrid { AutoGenerateColumns = false, SelectionUnit = DataGridSelectionUnit.Cell, ItemsSource = new[] { row } };
        DataGridColumnsBehavior.SetColumns(grid, [studentColumn, assessment]);

        var window = new Window { Content = grid, Width = 600, Height = 300, ShowInTaskbar = false };
        window.Show();
        grid.UpdateLayout();
        return (window, grid, row);
    }

    private static GradeSheetRow CreateRow()
    {
        var student = new GradeSheetStudent(
            StudentId: 1,
            FirstName: "Ada",
            LastName: "Lovelace",
            JoinedOn: new DateOnly(2025, 8, 1),
            LeftOn: null,
            IsExempt: false,
            Cells: [new GradeSheetCell(5, GradeSheetCellState.Editable, null)],
            UnassignedGrades: [],
            BucketAverages: new Dictionary<int, decimal?>(),
            SubjectAverage: null,
            FinalGradeOverride: null);
        var buckets = new[] { new GradeSheetBucket(10, "Written", 1m, 10, [new GradeSheetAssessment(5, "Test 1", new DateOnly(2025, 9, 3), null)]) };
        return new GradeSheetRow(student, buckets, isWritable: true, textCommitted: _ => { }, finalGradeCommitted: _ => { });
    }
}
