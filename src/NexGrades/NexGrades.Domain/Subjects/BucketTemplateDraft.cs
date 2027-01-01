namespace NexGrades.Domain.Subjects;

/// <summary>
/// One row of a subject's bucket template layout as the edit form sends it. The position in the list becomes the
/// template's sort order, so the list is the whole layout in display order, archived templates included. Templates can
/// be nested: the layout is then read from top to bottom with a template before its children, and the top-level list
/// holds the top level.
/// </summary>
/// <param name="Id">The stored template, or <see langword="null"/> for a template that is new in this edit.</param>
/// <param name="Name">The category name, e.g. "Schriftlich"; trimmed when saved.</param>
/// <param name="Weight">The weight in percent; a whole number from 1 to 100 while the template is active, relative to its siblings.</param>
/// <param name="IsArchived">
/// True when the template is archived: it keeps its row but is not copied into new subject instances, and its weight
/// does not count towards the total.
/// </param>
/// <param name="Children">The subcategories in display order, archived ones included; <see langword="null"/> means none.</param>
public sealed record BucketTemplateDraft(
    int? Id, string Name, decimal Weight, bool IsArchived, IReadOnlyList<BucketTemplateDraft>? Children = null);
