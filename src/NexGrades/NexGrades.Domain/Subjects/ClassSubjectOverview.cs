namespace NexGrades.Domain.Subjects;

/// <summary>
/// The subjects of one class instance as the class page shows them: the assigned ones, and the catalogue subjects that
/// can still be assigned. Read through <see cref="SubjectAssignmentService.GetClassSubjectsAsync"/>.
/// </summary>
/// <param name="ClassInstanceId">The class instance.</param>
/// <param name="CanChangeSubjects">
/// Whether subjects can be assigned and unassigned at all: only while the class instance is Active and its school year
/// is Active. The closed-year lock is not part of this; the caller checks writability separately.
/// </param>
/// <param name="Assigned">The assigned subject instances, ordered by subject name in the current culture, then id.</param>
/// <param name="Assignable">
/// The catalogue subjects that have no assigned instance in this class, never assigned or unassigned, ordered by name
/// in the current culture, then id.
/// </param>
public sealed record ClassSubjectOverview(
    int ClassInstanceId,
    bool CanChangeSubjects,
    IReadOnlyList<ClassSubject> Assigned,
    IReadOnlyList<AssignableSubject> Assignable);
