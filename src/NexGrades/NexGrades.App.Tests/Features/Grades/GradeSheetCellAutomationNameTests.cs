using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NexGrades.App.Features.Grades;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Domain.Grading;

namespace NexGrades.App.Tests.Features.Grades;

/// <summary>
/// Checks the screen reader name of a grade sheet cell: student, column and value, with a spoken word for an empty
/// cell, in English and German, and that the generated grid columns apply it to their cells. The suite is pinned to
/// en-US, so the German tests switch the culture themselves and restore it.
/// </summary>
public class GradeSheetCellAutomationNameTests
{
    private static GradeSheetColumn Assessment() =>
        new() { Kind = GradeSheetColumnKind.Assessment, Header = "Test 1", SubHeader = "9/3/2025", CellIndex = 0 };

    private static GradeSheetColumn OtherGrades() =>
        new() { Kind = GradeSheetColumnKind.OtherGrades, Header = "Written", BucketIndex = 0 };

    private static void InGerman(Action body)
    {
        var ui = CultureInfo.CurrentUICulture;
        var format = CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            body();
        }
        finally
        {
            CultureInfo.CurrentUICulture = ui;
            CultureInfo.CurrentCulture = format;
        }
    }

    [Fact]
    public void CellAutomationName_NamesStudentTitleDateAndValue_ForAnAssessmentColumnInEnglish()
    {
        Assert.Equal("Lovelace, Ada, Test 1, 9/3/2025, 2", Assessment().CellAutomationName("Lovelace, Ada", "2"));
    }

    [Fact]
    public void CellAutomationName_NamesStudentTitleDateAndValue_ForAnAssessmentColumnInGerman() => InGerman(() =>
    {
        var column = new GradeSheetColumn { Kind = GradeSheetColumnKind.Assessment, Header = "Klassenarbeit 1", SubHeader = "03.09.2025" };

        Assert.Equal("Lovelace, Ada, Klassenarbeit 1, vom 03.09.2025: 2", column.CellAutomationName("Lovelace, Ada", "2"));
    });

    [Fact]
    public void CellAutomationName_NamesStudentHeaderAndValue_ForABucketColumnInEnglish()
    {
        Assert.Equal("Lovelace, Ada, Written, 2, 3", OtherGrades().CellAutomationName("Lovelace, Ada", "2, 3"));
    }

    [Fact]
    public void CellAutomationName_NamesStudentHeaderAndValue_ForABucketColumnInGerman() => InGerman(() =>
    {
        var column = new GradeSheetColumn { Kind = GradeSheetColumnKind.BucketAverage, Header = "Schriftlich Ø" };

        Assert.Equal("Lovelace, Ada, Schriftlich Ø: 2,50", column.CellAutomationName("Lovelace, Ada", "2,50"));
    });

    [Fact]
    public void CellAutomationName_SaysVoided_ForAVoidedGradeInEnglish()
    {
        Assert.Equal("Lovelace, Ada, Test 1, 9/3/2025, 2, voided", Assessment().CellAutomationName("Lovelace, Ada", "2", isVoided: true));
    }

    [Fact]
    public void CellAutomationName_SaysGestrichen_ForAVoidedGradeInGerman() => InGerman(() =>
    {
        var column = new GradeSheetColumn { Kind = GradeSheetColumnKind.Assessment, Header = "Klassenarbeit 1", SubHeader = "03.09.2025", CellIndex = 0 };
        Assert.Equal("Lovelace, Ada, Klassenarbeit 1, vom 03.09.2025: 2, gestrichen", column.CellAutomationName("Lovelace, Ada", "2", isVoided: true));
    });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CellAutomationName_SaysEmpty_ForNoCellTextInEnglish(string? text)
    {
        Assert.Equal("Lovelace, Ada, Written, empty", OtherGrades().CellAutomationName("Lovelace, Ada", text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CellAutomationName_SaysLeer_ForNoCellTextInGerman(string? text) =>
        InGerman(() => Assert.Equal("Lovelace, Ada, Written: leer", OtherGrades().CellAutomationName("Lovelace, Ada", text)));

    [Theory]
    [InlineData("–")]
    [InlineData(" – ")]
    public void CellAutomationName_SaysEmpty_ForThePlaceholderDashInEnglish(string text)
    {
        Assert.Equal("Lovelace, Ada, Written, empty", OtherGrades().CellAutomationName("Lovelace, Ada", text));
    }

    [Theory]
    [InlineData("–")]
    [InlineData(" – ")]
    public void CellAutomationName_SaysLeer_ForThePlaceholderDashInGerman(string text) =>
        InGerman(() => Assert.Equal("Lovelace, Ada, Written: leer", OtherGrades().CellAutomationName("Lovelace, Ada", text)));

    [Fact]
    public void CellAutomationName_KeepsTheColumnAndValue_ForAMissingStudentName()
    {
        Assert.Equal(", Written, 2", OtherGrades().CellAutomationName(null, "2"));
    }

    [Fact]
    public void GeneratedColumns_NameTheirCells_WithStudentColumnAndValue()
    {
        SharedStaThread.Run(() =>
        {
            var row = CreateRow();
            var other = new GradeSheetColumn { Kind = GradeSheetColumnKind.OtherGrades, Header = "Written", BucketIndex = 0 };
            var average = new GradeSheetColumn { Kind = GradeSheetColumnKind.BucketAverage, Header = "Written avg", BucketIndex = 0 };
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
            var finalGrade = new GradeSheetColumn { Kind = GradeSheetColumnKind.FinalGrade, Header = "Final" };
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { row } };
            DataGridColumnsBehavior.SetColumns(grid, [studentColumn, assessment, other, average, finalGrade]);

            var window = new Window { Content = grid, Width = 600, Height = 300, ShowInTaskbar = false };
            try
            {
                window.Show();
                grid.UpdateLayout();

                var cells = FindDescendants<DataGridCell>(grid).ToList();
                var assessmentCell = cells.Single(c => c.Column == grid.Columns[1]);
                var otherCell = cells.Single(c => c.Column == grid.Columns[2]);
                var averageCell = cells.Single(c => c.Column == grid.Columns[3]);
                var finalCell = cells.Single(c => c.Column == grid.Columns[4]);

                Assert.Equal(other.CellAutomationName(row.StudentName, row.Buckets[0].OtherGradesText), AutomationProperties.GetName(otherCell));
                Assert.Equal(average.CellAutomationName(row.StudentName, row.Buckets[0].AverageText), AutomationProperties.GetName(averageCell));
                Assert.StartsWith("Lovelace, Ada, Written avg, ", AutomationProperties.GetName(averageCell), StringComparison.Ordinal);

                Assert.Equal("Lovelace, Ada, Test 1, 9/3/2025, empty", AutomationProperties.GetName(assessmentCell));
                row.Cells[0].Text = "3";
                Assert.Equal("Lovelace, Ada, Test 1, 9/3/2025, 3", AutomationProperties.GetName(assessmentCell));

                Assert.Equal("Lovelace, Ada, Final, empty", AutomationProperties.GetName(finalCell));
                row.FinalGrade.Text = "4";
                Assert.Equal("Lovelace, Ada, Final, 4", AutomationProperties.GetName(finalCell));
            }
            finally
            {
                window.Close();
            }
        });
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
            UnassignedGrades: [new GradeSheetGrade(100, 10, 2m, "2", new DateOnly(2025, 9, 3), null, null, null)],
            BucketAverages: new Dictionary<int, decimal?>(),
            SubjectAverage: null,
            FinalGradeOverride: null);
        var buckets = new[] { new GradeSheetBucket(10, "Written", 1m, 10, [new GradeSheetAssessment(5, "Test 1", new DateOnly(2025, 9, 3), null)]) };
        return new GradeSheetRow(student, buckets, isWritable: true, textCommitted: _ => { }, finalGradeCommitted: _ => { });
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindDescendants<T>(child))
            {
                yield return nested;
            }
        }
    }
}
