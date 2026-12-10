namespace NexGrades.Domain.Subjects;

/// <summary>
/// One row of a class's grade bucket layout as the edit page sends it. The position in the list becomes the bucket's
/// sort order, so the list is the whole layout in display order, archived buckets included.
/// </summary>
/// <param name="Id">The stored bucket, or <see langword="null"/> for a bucket that is new in this edit.</param>
/// <param name="Name">The bucket name, e.g. "Schriftlich"; trimmed when saved.</param>
/// <param name="Weight">The weight in percent; a whole number from 1 to 100 while the bucket is active.</param>
/// <param name="IsArchived">
/// True when the bucket is archived: it keeps its row but takes no new grades or assessments, and its weight does not
/// count towards the total.
/// </param>
public sealed record GradeBucketDraft(int? Id, string Name, decimal Weight, bool IsArchived);
