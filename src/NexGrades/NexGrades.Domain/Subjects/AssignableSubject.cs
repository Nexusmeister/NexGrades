namespace NexGrades.Domain.Subjects;

/// <summary>
/// A catalogue subject that can be assigned to a class instance, as listed in <see cref="ClassSubjectOverview.Assignable"/>.
/// </summary>
/// <param name="SubjectId">The catalogue subject.</param>
/// <param name="Name">The subject's name.</param>
/// <param name="ShortCode">The subject's short code.</param>
/// <param name="HasLevelLayout">True when the subject has a layout for a grade level, so the class's level matters.</param>
/// <param name="GetsDefaultForUnknownLevel">
/// True when assigning the subject to this class copies the default layout only because the class's grade level is
/// unknown: the subject has a layout for a grade level, and the class keeps no categories of it from before.
/// </param>
public sealed record AssignableSubject(int SubjectId, string Name, string ShortCode, bool HasLevelLayout = false, bool GetsDefaultForUnknownLevel = false);
