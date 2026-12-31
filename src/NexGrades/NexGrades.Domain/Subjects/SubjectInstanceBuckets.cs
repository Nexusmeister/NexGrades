namespace NexGrades.Domain.Subjects;

/// <summary>A subject taught to a class and its grade buckets, as the bucket edit page shows them.</summary>
/// <param name="SubjectInstanceId">The subject instance.</param>
/// <param name="SubjectName">The subject's name.</param>
/// <param name="ClassInstanceId">The class the subject is taught to.</param>
/// <param name="ClassName">The class's name.</param>
/// <param name="SchoolYearId">The school year of the class; the year lock applies to it.</param>
/// <param name="SchoolYearLabel">The school year's label.</param>
/// <param name="Buckets">The top-level buckets in display order: the active ones first, then the archived ones.</param>
public sealed record SubjectInstanceBuckets(
    int SubjectInstanceId,
    string SubjectName,
    int ClassInstanceId,
    string ClassName,
    int SchoolYearId,
    string SchoolYearLabel,
    IReadOnlyList<GradeBucketDetails> Buckets);
