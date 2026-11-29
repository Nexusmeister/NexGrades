namespace NexGrades.Domain.Services;

/// <summary>
/// A catalogue subject that can be assigned to a class instance, as listed in <see cref="ClassSubjectOverview.Assignable"/>.
/// </summary>
/// <param name="SubjectId">The catalogue subject.</param>
/// <param name="Name">The subject's name.</param>
/// <param name="ShortCode">The subject's short code.</param>
public sealed record AssignableSubject(int SubjectId, string Name, string ShortCode);
