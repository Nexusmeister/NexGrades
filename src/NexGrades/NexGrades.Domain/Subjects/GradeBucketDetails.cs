namespace NexGrades.Domain.Subjects;

/// <summary>One grade bucket of a subject instance as the edit page shows it, with its subcategories.</summary>
/// <param name="Id">The bucket.</param>
/// <param name="Name">The bucket name.</param>
/// <param name="Weight">The stored weight in percent.</param>
/// <param name="IsArchived">True when the bucket is archived.</param>
/// <param name="HasGradeRecords">
/// True when the bucket has at least one grade or assessment, voided ones included. Such a bucket cannot be archived.
/// </param>
/// <param name="Children">
/// The subcategories, the active ones in display order and then the archived ones; <see langword="null"/> means none.
/// </param>
/// <param name="ArchivedWithParent">
/// True when the bucket and the one it is in were archived by the same save, so restoring the parent restores it too.
/// </param>
public sealed record GradeBucketDetails(
    int Id,
    string Name,
    decimal Weight,
    bool IsArchived,
    bool HasGradeRecords,
    IReadOnlyList<GradeBucketDetails>? Children = null,
    bool ArchivedWithParent = false);
