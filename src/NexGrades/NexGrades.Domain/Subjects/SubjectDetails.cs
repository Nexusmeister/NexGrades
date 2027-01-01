namespace NexGrades.Domain.Subjects;

/// <summary>A subject as the edit form shows it: the catalogue entry and its bucket template layouts.</summary>
/// <param name="Id">The subject.</param>
/// <param name="Name">The subject's name.</param>
/// <param name="ShortCode">The subject's short code.</param>
/// <param name="Templates">
/// The default layout: its top-level bucket templates in display order, archived ones included, each with its
/// subcategories. For a subject that has no such templates yet this is the one from
/// <see cref="BucketTemplateLayout.CreateDefault"/>, which is not stored until the subject is saved.
/// </param>
/// <param name="LevelLayouts">
/// The layouts of the grade levels in ascending order, removed ones included; empty when the subject has none.
/// </param>
public sealed record SubjectDetails(
    int Id,
    string Name,
    string ShortCode,
    IReadOnlyList<BucketTemplateDetails> Templates,
    IReadOnlyList<LevelLayoutDetails> LevelLayouts);
