namespace NexGrades.Domain.Grading;

/// <summary>One grade bucket of a subject in the per-student grade list, with the student's grades in it.</summary>
/// <param name="BucketId">The bucket id.</param>
/// <param name="Name">The bucket name.</param>
/// <param name="Weight">The snapshotted bucket weight, never the live template weight.</param>
/// <param name="Assessments">The bucket's active assessments, ordered by date and then id.</param>
/// <param name="Average">The student's bucket average, or null when there is none (no counting grade, or exempt).</param>
/// <param name="Grades">The student's grades in the bucket, ordered by date and then id.</param>
/// <param name="ParentId">The id of the bucket this one is in, or null for a top-level bucket.</param>
/// <param name="Depth">The level of the bucket; 1 for a top-level one.</param>
/// <param name="IsLeaf">Whether the bucket has no active subcategory; only the grades of such a bucket count.</param>
public sealed record StudentBucketGrades(
    int BucketId,
    string Name,
    decimal Weight,
    IReadOnlyList<GradeSheetAssessment> Assessments,
    decimal? Average,
    IReadOnlyList<StudentGradeEntry> Grades,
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
