using NexGrades.App.Localization;
using NexGrades.Domain.Grading;

namespace NexGrades.App.Features.Grades;

/// <summary>
/// Turns a <see cref="GradeSheet"/> into the column list of the grid. Pure, so it is unit tested without WPF.
/// The order is: student, then per bucket its assessments, an "other grades" column only when some student has a
/// grade in the bucket that belongs to no assessment, and the bucket average. A group of buckets has its own
/// assessments and other grades first, if any, then its subcategories, then its average. The subject average, the proposed final grade and the editable final grade come last.
/// </summary>
public static class GradeSheetColumnBuilder
{
    /// <summary>Builds the columns for <paramref name="sheet"/>.</summary>
    /// <param name="sheet">The loaded sheet.</param>
    /// <returns>The columns in display order.</returns>
    public static IReadOnlyList<GradeSheetColumn> Build(GradeSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var columns = new List<GradeSheetColumn>
        {
            new() { Kind = GradeSheetColumnKind.Student, Header = TextResources.Text("Grades_Column_Student") },
        };

        AddBucketColumns(sheet, columns);
        columns.Add(new GradeSheetColumn { Kind = GradeSheetColumnKind.SubjectAverage, Header = TextResources.Text("Grades_Column_Average") });
        columns.Add(new GradeSheetColumn { Kind = GradeSheetColumnKind.ProposedFinalGrade, Header = TextResources.Text("Grades_Column_Proposal") });
        columns.Add(new GradeSheetColumn { Kind = GradeSheetColumnKind.FinalGrade, Header = TextResources.Text("Grades_Column_FinalGrade") });
        return columns;
    }

    /// <summary>Adds the columns of all buckets, which the sheet lists a parent before its children.</summary>
    private static void AddBucketColumns(GradeSheet sheet, List<GradeSheetColumn> columns)
    {
        var cellIndex = 0;

        // The groups whose subcategories are still being listed; each gets its average once they are done.
        var openGroups = new Stack<int>();
        for (var bucketIndex = 0; bucketIndex < sheet.Buckets.Count; bucketIndex++)
        {
            var bucket = sheet.Buckets[bucketIndex];
            CloseGroups(bucket.Depth);
            cellIndex = AddOwnColumns(sheet, bucketIndex, cellIndex, columns);

            if (bucket.IsLeaf)
            {
                columns.Add(AverageColumn(bucket, bucketIndex));
            }
            else
            {
                openGroups.Push(bucketIndex);
            }
        }

        CloseGroups(depth: 1);

        void CloseGroups(int depth)
        {
            while (openGroups.TryPeek(out var index) && sheet.Buckets[index].Depth >= depth)
            {
                openGroups.Pop();
                columns.Add(AverageColumn(sheet.Buckets[index], index));
            }
        }
    }

    /// <summary>
    /// Adds the assessment and other-grades columns of one bucket and returns the cell index of the next
    /// assessment, which follows the order of <see cref="GradeSheet.Buckets"/>.
    /// </summary>
    private static int AddOwnColumns(GradeSheet sheet, int bucketIndex, int cellIndex, List<GradeSheetColumn> columns)
    {
        var bucket = sheet.Buckets[bucketIndex];
        var spokenPath = sheet.Buckets.Any(b => b.Depth > 1) ? bucket.Path : string.Empty;
        foreach (var assessment in bucket.Assessments)
        {
            columns.Add(new GradeSheetColumn
            {
                Kind = GradeSheetColumnKind.Assessment,
                Header = assessment.Title,
                SubHeader = assessment.Date.ToString("d", TextResources.FormatCulture),
                BucketName = bucket.Path,
                SpokenBucketPath = spokenPath,
                BucketId = bucket.Id,
                AssessmentId = assessment.Id,
                AssessmentTitle = assessment.Title,
                AssessmentDate = assessment.Date,
                IsVoided = assessment.VoidedOn is not null,
                CellIndex = cellIndex++,
                BucketIndex = bucketIndex,
            });
        }

        if (sheet.Students.Any(s => s.UnassignedGrades.Any(g => g.GradeBucketId == bucket.Id)))
        {
            columns.Add(new GradeSheetColumn
            {
                Kind = GradeSheetColumnKind.OtherGrades,
                Header = TextResources.Format("Grades_Column_OtherGrades_Format", bucket.Path),
                BucketName = bucket.Path,
                BucketId = bucket.Id,
                BucketIndex = bucketIndex,
            });
        }

        return cellIndex;
    }

    private static GradeSheetColumn AverageColumn(GradeSheetBucket bucket, int bucketIndex) =>
        new()
        {
            Kind = GradeSheetColumnKind.BucketAverage,
            Header = TextResources.Format("Grades_Column_CategoryAverage_Format", bucket.Path),
            BucketName = bucket.Path,
            BucketId = bucket.Id,
            BucketIndex = bucketIndex,
        };
}
