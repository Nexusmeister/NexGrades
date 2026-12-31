namespace NexGrades.Data.Entities;

/// <summary>
/// A copy, taken from <see cref="BucketTemplate"/> when the owning <see cref="SubjectInstance"/> was created,
/// then independently editable. Deliberately carries no FK back to the template it was copied from — that
/// independence is the entire point of the snapshot: editing a template later must never reach backwards into
/// a past year and silently change a computed average. A bucket is edited per class and year through
/// <c>GradeBucketService</c>; those edits never flow back to the template.
/// </summary>
public class GradeBucket
{
    /// <summary>Primary key.</summary>
    public int Id { get; set; }

    /// <summary>The subject instance this bucket belongs to.</summary>
    public int SubjectInstanceId { get; set; }

    /// <summary>Navigation property for <see cref="SubjectInstanceId"/>.</summary>
    public SubjectInstance SubjectInstance { get; set; } = null!;

    /// <summary>
    /// The bucket this one is a subcategory of, or <see langword="null"/> for a top-level bucket. The parent belongs
    /// to the same subject instance. The database has no foreign key for it, so the Domain alone guarantees that; see
    /// <c>docs/decisions/0005-nested-grade-categories-and-grade-levels.md</c>.
    /// </summary>
    public int? ParentId { get; set; }

    /// <summary>Navigation property for <see cref="ParentId"/>.</summary>
    public GradeBucket? Parent { get; set; }

    /// <summary>The direct subcategories of this bucket, archived ones included.</summary>
    public ICollection<GradeBucket> Children { get; set; } = [];

    /// <summary>Bucket label, e.g. "Schriftlich". Copied from the template, then editable on this row only.</summary>
    public required string Name { get; set; }

    /// <summary>
    /// Weight relative to the siblings: the other buckets with the same <see cref="ParentId"/>, which for a top-level
    /// bucket is its weight in the subject average. Averages use this snapshot, never the template's current weight.
    /// </summary>
    public decimal Weight { get; set; }

    /// <summary>Display order of the bucket within its subject instance.</summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// When the bucket was archived, or <see langword="null"/> while it is active. An archived bucket is out of use:
    /// it takes no new grades or assessments and counts for nothing in averages, the grade sheet or close readiness.
    /// Only <c>GradeBucketService</c> sets it, and only while the bucket has no grade and no assessment (voided ones
    /// included). It can be undone; this is how a bucket is "removed", because nothing is ever deleted.
    /// </summary>
    public DateTime? ArchivedOn { get; set; }

    /// <summary>The grades recorded in this bucket.</summary>
    public ICollection<Grade> Grades { get; set; } = [];

    /// <summary>The assessments in this bucket, one grade sheet column each.</summary>
    public ICollection<Assessment> Assessments { get; set; } = [];
}
