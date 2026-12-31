using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;

namespace NexGrades.Domain.Export;

/// <summary>
/// Builds the class overview of one subject instance: a row per student with the grades and average of each
/// bucket (a group of buckets has an average after its subcategories), the weighted subject average and the final
/// grade (the teacher's override, otherwise the proposal). Read-only, so it also works on closed years.
/// </summary>
/// <param name="contextFactory">Creates the short-lived context that each call opens.</param>
/// <remarks>
/// Averages come from <see cref="GradeSheetAverages"/> with the snapshotted <see cref="Data.Entities.GradeBucket.Weight"/>.
/// Exempt students are omitted even if they have grades (exempt wins). Students who left the class appear
/// only if they have grades in this subject or a final-grade override.
/// </remarks>
public sealed class SubjectOverviewExportService(IDbContextFactory<AppDbContext> contextFactory)
{
    private const string GradeSeparator = "; ";

    /// <summary>Builds the overview table for <paramref name="subjectInstanceId"/>.</summary>
    /// <exception cref="InvariantViolationException">The subject instance does not exist or is unassigned.</exception>
    public Task<SubjectOverviewTable> BuildAsync(int subjectInstanceId, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectOverviewExportService.Build", async () =>
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

            var data = await SubjectGradeData.LoadAsync(context, subjectInstanceId, includeVoided: false, cancellationToken);
            var header = data.Header;
            var buckets = SubjectGradeData.BuildTree(data.Buckets);
            var enrollments = data.Enrollments;
            var exemptIds = data.ExemptStudentIds;
            var grades = data.Grades;

            var gradesByStudent = grades.ToLookup(g => g.StudentId);

            var finalGradeOverrides = await context.FinalGrades.AsNoTracking()
                .Where(f => f.SubjectInstanceId == subjectInstanceId && f.OverrideValue != null)
                .Select(f => new { f.StudentId, f.OverrideValue })
                .ToDictionaryAsync(f => f.StudentId, f => f.OverrideValue, cancellationToken);

            var included = enrollments
                .Where(e => !exemptIds.Contains(e.StudentId))
                .Where(e => e.LeftOn is null || gradesByStudent[e.StudentId].Any() || finalGradeOverrides.ContainsKey(e.StudentId))
                .ToList();

            // Only listed students count, so that a grade of an exempt student adds no empty column to a group.
            var listedStudentIds = included.Select(e => e.StudentId).ToHashSet();
            var columns = BuildBucketColumns(
                buckets, grades.Where(g => listedStudentIds.Contains(g.StudentId)).Select(g => g.GradeBucketId).ToHashSet());
            var rows = Sort(included.Where(e => e.LeftOn is null))
                .Concat(Sort(included.Where(e => e.LeftOn is not null)))
                .Select(e => BuildRow(e, buckets, columns, [.. gradesByStudent[e.StudentId]], finalGradeOverrides.GetValueOrDefault(e.StudentId)))
                .ToList();

            return new SubjectOverviewTable(
                header.SubjectName, header.ClassName, header.SchoolYearLabel, BuildColumns(columns), rows);
        });

    /// <summary>
    /// The bucket columns from left to right: a bucket without subcategories has its grades and then its average;
    /// a group has its average after the columns of its subcategories, as the subject average follows the buckets.
    /// Only a group that has grades of its own (from an older version of the app) also lists them, before its
    /// subcategories. Columns and cells are both built from this list, so they cannot drift apart.
    /// </summary>
    /// <param name="roots">The bucket tree of the subject.</param>
    /// <param name="bucketIdsWithGrades">The buckets that hold a counting grade of a listed student.</param>
    internal static List<BucketColumn> BuildBucketColumns(
        IReadOnlyList<BucketTreeNode<SubjectGradeData.BucketRow>> roots, IReadOnlySet<int> bucketIdsWithGrades)
    {
        var columns = new List<BucketColumn>();
        AddAll(roots);
        return columns;

        void AddAll(IReadOnlyList<BucketTreeNode<SubjectGradeData.BucketRow>> siblings)
        {
            foreach (var node in siblings)
            {
                if (node.IsLeaf || bucketIdsWithGrades.Contains(node.Item.Id))
                {
                    columns.Add(new(SubjectOverviewColumnKind.BucketGrades, node.Item.Id, node.Path));
                }

                AddAll(node.Children);
                columns.Add(new(SubjectOverviewColumnKind.BucketAverage, node.Item.Id, node.Path));
            }
        }
    }

    /// <summary>The columns of the whole table around the bucket columns.</summary>
    internal static List<SubjectOverviewColumn> BuildColumns(IReadOnlyList<BucketColumn> bucketColumns) =>
    [
        new(SubjectOverviewColumnKind.Student, null),
        .. bucketColumns.Select(c => new SubjectOverviewColumn(c.Kind, c.BucketName)),
        new(SubjectOverviewColumnKind.SubjectAverage, null),
        new(SubjectOverviewColumnKind.FinalGrade, null),
        new(SubjectOverviewColumnKind.FinalGradeOverridden, null),
    ];

    private static IEnumerable<SubjectGradeData.EnrollmentRow> Sort(IEnumerable<SubjectGradeData.EnrollmentRow> enrollments) =>
        enrollments
            .OrderBy(e => e.LastName, StringComparer.CurrentCulture)
            .ThenBy(e => e.FirstName, StringComparer.CurrentCulture)
            .ThenBy(e => e.StudentId);

    /// <summary>One student's row, with a cell for each column of <see cref="BuildColumns"/>.</summary>
    internal static SubjectOverviewRow BuildRow(
        SubjectGradeData.EnrollmentRow student,
        IReadOnlyList<BucketTreeNode<SubjectGradeData.BucketRow>> roots,
        IReadOnlyList<BucketColumn> bucketColumns,
        List<SubjectGradeData.GradeRow> studentGrades,
        decimal? finalGradeOverride)
    {
        var cells = new List<SubjectOverviewCell>
        {
            SubjectOverviewCell.FromText($"{student.LastName}, {student.FirstName}"),
        };
        var gradesByBucket = studentGrades
            .OrderBy(g => g.RecordedOn).ThenBy(g => g.Id)
            .ToLookup(g => g.GradeBucketId);
        var averages = GradeSheetAverages.Compute(
            roots, b => b.Id, b => b.Weight, studentGrades.ToLookup(g => g.GradeBucketId, g => g.Value));

        foreach (var column in bucketColumns)
        {
            if (column.Kind == SubjectOverviewColumnKind.BucketAverage)
            {
                cells.Add(SubjectOverviewCell.FromNumber(averages.BucketAverages[column.BucketId]));
                continue;
            }

            var tokens = gradesByBucket[column.BucketId].Select(g => ToToken(g.Value)).ToList();
            cells.Add(tokens.Count == 0
                ? SubjectOverviewCell.Empty
                : SubjectOverviewCell.FromText(string.Join(GradeSeparator, tokens)));
        }

        cells.Add(SubjectOverviewCell.FromNumber(averages.SubjectAverage));

        // The proposal is derived here, never stored; no override and no average leaves the cell empty, not 0.
        cells.Add(SubjectOverviewCell.FromNumber(finalGradeOverride ?? GradingScale.ProposeFinalGrade(averages.SubjectAverage)));
        cells.Add(SubjectOverviewCell.Empty);

        DateOnly? leftOn = student.LeftOn is { } left ? DateOnly.FromDateTime(left) : null;
        return new SubjectOverviewRow(cells, leftOn, finalGradeOverride is not null);
    }

    // Legacy data may hold values outside the scale; show them rather than failing the export.
    private static string ToToken(decimal value) =>
        GradingScale.TryGetTokenForValue(value, out var token) && token is not null
            ? token
            : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>One bucket column: the grades or the average of one bucket, headed by its path.</summary>
    internal sealed record BucketColumn(SubjectOverviewColumnKind Kind, int BucketId, string BucketName);
}
