namespace NexGrades.Domain.Grading;

/// <summary>
/// Pure average computation for one student row on the grade sheet. Both <c>GradeSheetService</c> and the
/// view model use it, so a recomputed row after an edit always agrees with a freshly loaded sheet. It wraps
/// <see cref="AverageCalculator"/>, so weights are normalised over the sibling buckets that have an average. A group
/// averages its children, and only the grades of buckets without children count.
/// </summary>
public static class GradeSheetAverages
{
    /// <summary>
    /// Computes the bucket and subject averages of one student. Uses the snapshotted
    /// <see cref="GradeSheetBucket.Weight"/> and skips voided grades.
    /// </summary>
    /// <param name="buckets">The sheet buckets, groups included; their <see cref="GradeSheetBucket.ParentId"/> gives the tree.</param>
    /// <param name="grades">All grades of the student on the sheet; voided ones are ignored.</param>
    /// <exception cref="Exceptions.InvariantViolationException">The parents of the buckets form a cycle.</exception>
    public static GradeSheetStudentAverages Compute(IEnumerable<GradeSheetBucket> buckets, IEnumerable<GradeSheetGrade> grades)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(grades);

        var roots = BucketTree.Build(buckets, b => b.Id, b => b.ParentId, b => b.SortOrder, b => b.Name);
        var values = grades.Where(g => g.VoidedOn is null).ToLookup(g => g.GradeBucketId, g => g.Value);
        return Compute(roots, b => b.Id, b => b.Weight, values);
    }

    /// <summary>
    /// The one recursion over a category tree, shared by the sheet, the student grades and the export. The exact
    /// value passes from level to level; no level works with the <see cref="decimal"/> result of another.
    /// </summary>
    /// <param name="roots">The top-level nodes of the tree of one subject.</param>
    /// <param name="id">The bucket id of a row.</param>
    /// <param name="weight">The snapshotted weight of a row, relative to its siblings.</param>
    /// <param name="countingValues">One student's counting grade values by bucket id.</param>
    internal static GradeSheetStudentAverages Compute<T>(
        IReadOnlyList<BucketTreeNode<T>> roots, Func<T, int> id, Func<T, decimal> weight, ILookup<int, decimal> countingValues)
    {
        var bucketAverages = new Dictionary<int, decimal?>();
        var subjectAverage = AverageOfSiblings(roots);
        return new GradeSheetStudentAverages(bucketAverages, subjectAverage?.ToDecimal());

        Fraction? AverageOfSiblings(IReadOnlyList<BucketTreeNode<T>> siblings) =>
            AverageCalculator.WeightedMean(siblings.Select(node => (weight(node.Item), AverageOf(node))).ToList());

        Fraction? AverageOf(BucketTreeNode<T> node)
        {
            var average = node.IsLeaf
                ? AverageCalculator.Mean(countingValues[id(node.Item)])
                : AverageOfSiblings(node.Children);
            bucketAverages[id(node.Item)] = average?.ToDecimal();
            return average;
        }
    }
}
