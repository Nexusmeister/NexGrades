namespace NexGrades.Domain.Subjects;

/// <summary>
/// The whole bucket template layout of one grade level as the edit form sends it. It replaces the default layout for
/// classes of that level; nothing is merged.
/// </summary>
/// <param name="GradeLevel">The grade level, from <see cref="Classes.GradeLevels.Min"/> to <see cref="Classes.GradeLevels.Max"/>.</param>
/// <param name="Templates">
/// The top-level templates in display order, archived ones included, each with its subcategories. When all of them are
/// archived, the save removes the layout, and the default layout applies again.
/// </param>
public sealed record LevelLayoutDraft(int GradeLevel, IReadOnlyList<BucketTemplateDraft> Templates);
