namespace NexGrades.Data.Entities;

/// <summary>
/// The subject's default bucket layout. Each active template is copied into a <see cref="GradeBucket"/> snapshot
/// whenever a <see cref="SubjectInstance"/> is created; editing a template afterwards affects only subject instances
/// created afterwards. A template is never deleted: it is archived instead (<see cref="ArchivedOn"/>).
/// </summary>
public class BucketTemplate
{
    /// <summary>Primary key.</summary>
    public int Id { get; set; }

    /// <summary>The subject that owns this template.</summary>
    public int SubjectId { get; set; }

    /// <summary>Navigation property for <see cref="SubjectId"/>.</summary>
    public Subject Subject { get; set; } = null!;

    /// <summary>E.g. "Schriftlich".</summary>
    public required string Name { get; set; }

    /// <summary>
    /// Weight copied into each new <see cref="GradeBucket"/> snapshot. Changing it does not affect existing snapshots.
    /// While the template is active it is a whole percent from 1 to 100, and the active templates of a subject add up
    /// to 100; the Domain's <c>BucketTemplateLayout</c> enforces that when templates are saved.
    /// </summary>
    public decimal Weight { get; set; }

    /// <summary>Display order of the bucket within its subject.</summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// When the template was archived, or <see langword="null"/> while it is active. An archived template is not
    /// copied into new subject instances and can be restored; this is how a template is "removed", because nothing
    /// is ever deleted.
    /// </summary>
    public DateTime? ArchivedOn { get; set; }
}
