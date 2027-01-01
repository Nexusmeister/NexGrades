namespace NexGrades.Domain.Subjects;

/// <summary>
/// One bucket of a class's grade bucket layout as the edit page sends it, with its subcategories. The position in the
/// layout, read from top to bottom with a bucket before its children, becomes the sort order. The top-level list is the
/// whole layout in display order, archived buckets included.
/// </summary>
/// <param name="Id">The stored bucket, or <see langword="null"/> for a bucket that is new in this edit.</param>
/// <param name="Name">The bucket name, e.g. "Schriftlich"; trimmed when saved.</param>
/// <param name="Weight">The weight in percent; a whole number from 1 to 100 while the bucket is active, relative to its siblings.</param>
/// <param name="IsArchived">
/// True when the bucket is archived: it keeps its row but takes no new grades or assessments, and its weight does not
/// count towards the total.
/// </param>
/// <param name="Children">The subcategories in display order, archived ones included; <see langword="null"/> means none.</param>
public sealed record GradeBucketDraft(
    int? Id, string Name, decimal Weight, bool IsArchived, IReadOnlyList<GradeBucketDraft>? Children = null);
