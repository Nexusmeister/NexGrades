namespace NexGrades.Domain.Services;

/// <summary>A subject assigned to a class instance, as listed in <see cref="ClassSubjectOverview.Assigned"/>.</summary>
/// <param name="SubjectInstanceId">The subject instance that teaches the subject to the class.</param>
/// <param name="SubjectId">The catalogue subject.</param>
/// <param name="SubjectName">The subject's name.</param>
/// <param name="CanUnassign">
/// Whether <see cref="SubjectAssignmentService.UnassignSubjectAsync"/> would accept it now: subjects can be changed in
/// the class (<see cref="ClassSubjectOverview.CanChangeSubjects"/>) and the instance has no grades, assessments (voided
/// ones included) or final grade rows.
/// </param>
public sealed record ClassSubject(int SubjectInstanceId, int SubjectId, string SubjectName, bool CanUnassign);
