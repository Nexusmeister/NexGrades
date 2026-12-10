namespace NexGrades.Domain.Subjects;

/// <summary>One grade bucket of a subject instance as the edit page shows it.</summary>
/// <param name="Id">The bucket.</param>
/// <param name="Name">The bucket name.</param>
/// <param name="Weight">The stored weight in percent.</param>
/// <param name="IsArchived">True when the bucket is archived.</param>
/// <param name="HasGradeRecords">
/// True when the bucket has at least one grade or assessment, voided ones included. Such a bucket cannot be archived.
/// </param>
public sealed record GradeBucketDetails(int Id, string Name, decimal Weight, bool IsArchived, bool HasGradeRecords);
