namespace NexGrades.Domain.Subjects;

/// <summary>
/// The stored bucket template layout of one grade level as the edit form shows it. A level whose templates are all
/// archived is listed too: its layout was removed, is not in use and can be restored.
/// </summary>
/// <param name="GradeLevel">The grade level.</param>
/// <param name="Templates">The top-level templates in display order, archived ones included, each with its subcategories.</param>
public sealed record LevelLayoutDetails(int GradeLevel, IReadOnlyList<BucketTemplateDetails> Templates);
