namespace NexGrades.Domain.Grading;

/// <summary>A grade bucket on the grade sheet with its assessment columns.</summary>
/// <param name="Id">The bucket id.</param>
/// <param name="Name">The bucket name.</param>
/// <param name="Weight">The snapshotted bucket weight, never the live template weight.</param>
/// <param name="SortOrder">The bucket position among its siblings.</param>
/// <param name="Assessments">The bucket assessments, ordered by date and then id.</param>
/// <param name="ParentId">The id of the bucket this one is in, or null for a top-level bucket.</param>
/// <param name="Depth">The level of the bucket; 1 for a top-level one.</param>
/// <param name="IsLeaf">Whether the bucket has no active subcategory; only the grades of such a bucket count.</param>
public sealed record GradeSheetBucket(
    int Id,
    string Name,
    decimal Weight,
    int SortOrder,
    IReadOnlyList<GradeSheetAssessment> Assessments,
    int? ParentId = null,
    int Depth = 1,
    bool IsLeaf = true)
{
    /// <summary>
    /// The names from the top level down to this bucket (see <see cref="BucketTree.PathSeparator"/>), for places
    /// that show a bucket without its surroundings. The name of a top-level bucket is its path.
    /// </summary>
    public string Path { get; init; } = Name;
}
