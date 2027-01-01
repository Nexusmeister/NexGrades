namespace NexGrades.Data.Entities;

/// <summary>
/// One row of a subject's bucket layouts: the default layout, or the one of a grade level (<see cref="GradeLevel"/>).
/// The active templates of the layout that fits the class are copied into <see cref="GradeBucket"/> snapshots whenever a
/// <see cref="SubjectInstance"/> is created; editing a template afterwards affects only subject instances created
/// afterwards. A template is never deleted: it is archived instead (<see cref="ArchivedOn"/>).
/// </summary>
public class BucketTemplate
{
    /// <summary>Primary key.</summary>
    public int Id { get; set; }

    /// <summary>The subject that owns this template.</summary>
    public int SubjectId { get; set; }

    /// <summary>Navigation property for <see cref="SubjectId"/>.</summary>
    public Subject Subject { get; set; } = null!;

    /// <summary>
    /// The grade level whose layout this template belongs to, or <see langword="null"/> for the default layout. The
    /// templates of one level are a complete layout that replaces the default one; nothing is merged. Every template of
    /// a tree has the same level, and it never changes after creation. The Domain guarantees both.
    /// </summary>
    public int? GradeLevel { get; set; }

    /// <summary>
    /// The template this one is a subcategory of, or <see langword="null"/> for a top-level template. The parent
    /// belongs to the same subject. The database has no foreign key for it, so the Domain alone guarantees that; see
    /// <c>docs/decisions/0005-nested-grade-categories-and-grade-levels.md</c>.
    /// </summary>
    public int? ParentId { get; set; }

    /// <summary>Navigation property for <see cref="ParentId"/>.</summary>
    public BucketTemplate? Parent { get; set; }

    /// <summary>The direct subcategories of this template, archived ones included.</summary>
    public ICollection<BucketTemplate> Children { get; set; } = [];

    /// <summary>E.g. "Schriftlich".</summary>
    public required string Name { get; set; }

    /// <summary>
    /// Weight copied into each new <see cref="GradeBucket"/> snapshot, relative to the templates with the same
    /// <see cref="ParentId"/>. Changing it does not affect existing snapshots. While the template is active it is a
    /// whole percent from 1 to 100, and the active templates of one parent, or of the top level of a layout, add up to
    /// 100; the Domain's <c>BucketTemplateLayout</c> enforces that on every level.
    /// </summary>
    public decimal Weight { get; set; }

    /// <summary>Display order of the bucket within its layout.</summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// When the template was archived, or <see langword="null"/> while it is active. An archived template is not
    /// copied into new subject instances and can be restored; this is how a template is "removed", because nothing
    /// is ever deleted.
    /// </summary>
    public DateTime? ArchivedOn { get; set; }
}
