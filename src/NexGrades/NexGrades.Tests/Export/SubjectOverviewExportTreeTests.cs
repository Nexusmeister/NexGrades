using NexGrades.Domain.Export;
using NexGrades.Domain.Grading;

namespace NexGrades.Tests.Export;

/// <summary>
/// The columns and rows of the class overview for a category tree. They are built from rows in memory, because the
/// database cannot hold a parent yet (decision record 0005, slice S2 adds the column).
/// </summary>
public class SubjectOverviewExportTreeTests
{
    private static readonly SubjectGradeData.EnrollmentRow Student =
        new(1, "Test", "Alpha", new DateTime(2025, 8, 1), null);

    private static SubjectGradeData.BucketRow Bucket(int id, string name, decimal weight, int? parentId = null) =>
        new(id, name, weight, id, parentId);

    private static SubjectGradeData.GradeRow Grade(int id, int bucketId, decimal value) =>
        new(id, 1, bucketId, null, value, new DateOnly(2025, 9, 15), null, null, null, null);

    private static readonly SubjectGradeData.BucketRow[] Nested =
    [
        Bucket(1, "Oral", 30m), Bucket(2, "Poem", 40m, 1), Bucket(3, "Lessons", 60m, 1), Bucket(4, "Written", 70m),
    ];

    private static (IReadOnlyList<SubjectOverviewColumn> Columns, SubjectOverviewRow Row) Build(
        IReadOnlyList<SubjectGradeData.BucketRow> buckets, params SubjectGradeData.GradeRow[] grades)
    {
        var tree = SubjectGradeData.BuildTree(buckets);
        var bucketColumns = SubjectOverviewExportService.BuildBucketColumns(tree, grades.Select(g => g.GradeBucketId).ToHashSet());
        var row = SubjectOverviewExportService.BuildRow(Student, tree, bucketColumns, [.. grades], finalGradeOverride: null);
        return (SubjectOverviewExportService.BuildColumns(bucketColumns), row);
    }

    private static string Show(SubjectOverviewCell cell) =>
        cell.Text ?? cell.Number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-";

    [Fact]
    public void Build_PutsTheAverageOfAGroup_AfterItsSubcategories_AndNamesColumnsByPath()
    {
        var (columns, row) = Build(Nested, Grade(1, 2, 2.0m), Grade(2, 3, 3.0m), Grade(3, 4, 1.0m));

        Assert.Equal(
            [
                (SubjectOverviewColumnKind.Student, null),
                (SubjectOverviewColumnKind.BucketGrades, "Oral > Poem"),
                (SubjectOverviewColumnKind.BucketAverage, "Oral > Poem"),
                (SubjectOverviewColumnKind.BucketGrades, "Oral > Lessons"),
                (SubjectOverviewColumnKind.BucketAverage, "Oral > Lessons"),
                (SubjectOverviewColumnKind.BucketAverage, "Oral"),
                (SubjectOverviewColumnKind.BucketGrades, "Written"),
                (SubjectOverviewColumnKind.BucketAverage, "Written"),
                (SubjectOverviewColumnKind.SubjectAverage, null),
                (SubjectOverviewColumnKind.FinalGrade, null),
                (SubjectOverviewColumnKind.FinalGradeOverridden, null),
            ],
            columns.Select(c => (c.Kind, c.BucketName)));
        Assert.Equal(
            ["Alpha, Test", "2", "2", "3", "3", "2.6", "1", "1", "1.48", "1", "-"],
            row.Cells.Select(Show));
    }

    [Fact]
    public void Build_ListsTheGradesOfAGroupBeforeItsSubcategories_WithoutCountingThem()
    {
        var (columns, row) = Build(Nested, Grade(1, 1, 6.0m), Grade(2, 2, 2.0m));

        Assert.Equal((SubjectOverviewColumnKind.BucketGrades, "Oral"), (columns[1].Kind, columns[1].BucketName));
        Assert.Equal("6", row.Cells[1].Text);
        Assert.Equal(2.0m, row.Cells[6].Number);
        Assert.Equal(2.0m, row.Cells[^3].Number);
    }
}
