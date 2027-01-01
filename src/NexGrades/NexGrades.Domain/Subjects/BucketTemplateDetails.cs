namespace NexGrades.Domain.Subjects;

/// <summary>One bucket template of a subject as the edit form shows it, with its subcategories.</summary>
/// <param name="Id">The stored template, or <see langword="null"/> for the default template that is not stored yet.</param>
/// <param name="Name">The category name.</param>
/// <param name="Weight">The stored weight in percent.</param>
/// <param name="IsArchived">True when the template is archived.</param>
/// <param name="Children">The subcategories in display order, archived ones included; <see langword="null"/> means none.</param>
/// <param name="ArchivedWithParent">
/// True when the template and the one it is in were archived by the same save, so restoring the parent restores it too.
/// </param>
public sealed record BucketTemplateDetails(
    int? Id,
    string Name,
    decimal Weight,
    bool IsArchived,
    IReadOnlyList<BucketTemplateDetails>? Children = null,
    bool ArchivedWithParent = false);
